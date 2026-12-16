using System.Buffers.Text;
using System.Security.Cryptography;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Jellyfin.Plugin.SongShare;

public sealed record CreatedShare(string Path, string Title, int Minutes);

/// <summary>
/// Signed-in users create links; the three anonymous routes answer only to a live code and only for that
/// code's song. Every anonymous failure is the same empty 404, so nothing can be learned from it.
/// </summary>
[ApiController]
[Route("SongShare")]
public sealed class SongShareController(ShareStore store, ILibraryManager library, IUserManager users) : ControllerBase, IActionFilter
{
    // What browsers play as it is. Anything else is refused when the link is made.
    private static readonly Dictionary<string, (string Mime, string[] Codecs)> AudioTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".mp3"] = ("audio/mpeg", ["mp3"]),
        [".flac"] = ("audio/flac", ["flac"]),
        [".m4a"] = ("audio/mp4", ["aac"]),
        [".ogg"] = ("audio/ogg", ["vorbis", "opus", "flac"]),
        [".oga"] = ("audio/ogg", ["vorbis", "opus", "flac"]),
        [".opus"] = ("audio/ogg", ["opus"]),
        [".wav"] = ("audio/wav", ["pcm_s16le", "pcm_s24le"]),
    };

    private static readonly Dictionary<string, string> ImageTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".png"] = "image/png", [".webp"] = "image/webp", [".gif"] = "image/gif",
    };

    private static PluginConfiguration Config => Plugin.Instance!.Configuration;

    [NonAction]
    public void OnActionExecuting(ActionExecutingContext context)
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        if (!Config.AllowPublicAddresses && !PrivateNetwork.Allows(Request))
        {
            context.Result = Gone();
        }
    }

    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context)
    {
    }

    /// <summary>Makes a link to one song the caller may download.</summary>
    [HttpPost("Shares/{itemId:guid}")]
    [Authorize(Policy = Policies.Download)]
    public ActionResult<CreatedShare> Create(Guid itemId)
    {
        if (Caller() is not { } user)
        {
            return Forbid(); // API keys have no user to tie the link to
        }

        if (SharedSong(itemId, user) is not { } song)
        {
            return NotFound();
        }

        if (AudioMime(song) is null)
        {
            return Problem("Browsers cannot play this file format.", statusCode: StatusCodes.Status415UnsupportedMediaType);
        }

        var lifetime = Config.Lifetime();
        if (store.Create(song.Id, user.Id, lifetime) is not { } created)
        {
            return Problem("Too many active links. Wait for some to expire.", statusCode: StatusCodes.Status429TooManyRequests);
        }

        return new CreatedShare(
            $"SongShare/s/{created.Code}/{SharePage.Slug(song.Name ?? string.Empty)}",
            song.Name ?? string.Empty,
            (int)lifetime.TotalMinutes);
    }

    /// <summary>Kills all of the caller's links.</summary>
    [HttpDelete("Shares")]
    [Authorize]
    public ActionResult<int> RevokeMine() => Caller() is { } user ? store.Revoke(user.Id) : Forbid();

    [HttpGet("Admin/Count")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult<int> Count() => store.Count();

    [HttpDelete("Admin/Shares")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult<int> RevokeAll() => store.Revoke(null);

    [HttpGet("client.js")]
    [AllowAnonymous]
    public IActionResult Client() =>
        File(typeof(Plugin).Assembly.GetManifestResourceStream("SongShare.client.js")!, "text/javascript; charset=utf-8");

    [HttpGet("s/{code}/{slug?}")]
    [AllowAnonymous]
    public IActionResult Page(string? code, string? slug = null)
    {
        if (Open(code) is not { } found)
        {
            return Gone();
        }

        var (share, song) = found;
        var nonce = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));
        Response.Headers.ContentSecurityPolicy = SharePage.ContentSecurityPolicy(nonce) + "; frame-ancestors 'none'"; // this rule is not allowed in a page
        return Content(
            SharePage.Render(
                song.Name ?? string.Empty,
                string.Join(", ", song.Artists),
                song.Album ?? string.Empty,
                $"{Request.PathBase}/SongShare/m/{code}",
                Cover(song) is not null,
                share.ExpiresUtc - DateTime.UtcNow,
                nonce),
            "text/html; charset=utf-8");
    }

    [HttpGet("m/{code}/audio")]
    [HttpHead("m/{code}/audio")]
    [AllowAnonymous]
    public IActionResult Audio(string? code) =>
        Open(code) is { Song: var song } && AudioMime(song) is { } mime ? SendFile(song.Path, mime) : Gone();

    [HttpGet("m/{code}/cover")]
    [AllowAnonymous]
    public IActionResult CoverImage(string? code) =>
        Open(code) is { Song: var song } && Cover(song) is { } path ? SendFile(path, ImageTypes[Path.GetExtension(path)]) : Gone();

    // ApiController would turn NotFound() into a JSON body with a trace id; this stays empty.
    private static EmptyNotFound Gone() => new();

    private static string? AudioMime(Audio song) =>
        AudioTypes.TryGetValue(Path.GetExtension(song.Path), out var type)
        && song.GetMediaStreams().FirstOrDefault(s => s.Type == MediaStreamType.Audio)?.Codec is { } codec
        && type.Codecs.Contains(codec, StringComparer.OrdinalIgnoreCase)
            ? type.Mime
            : null;

    private static string? Cover(Audio song)
    {
        var image = song.GetImageInfo(ImageType.Primary, 0) ?? song.AlbumEntity?.GetImageInfo(ImageType.Primary, 0);
        return image is { IsLocalFile: true } && ImageTypes.ContainsKey(Path.GetExtension(image.Path)) && System.IO.File.Exists(image.Path)
            ? image.Path
            : null;
    }

    private IActionResult SendFile(string path, string mime)
    {
        // PhysicalFile reports a symlink's own size, so follow it first, as Jellyfin's download route does.
        try
        {
            var file = new FileInfo(path);
            var target = file.ResolveLinkTarget(returnFinalTarget: true) ?? file;
            return target.Exists ? PhysicalFile(target.FullName, mime, enableRangeProcessing: true) : Gone();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Gone(); // missing file or looping link; left alone, Jellyfin would log the code with the error
        }
    }

    private User? Caller() =>
        Guid.TryParse(User.FindFirst("Jellyfin-UserId")?.Value, out var id) && id != Guid.Empty ? users.GetUserById(id) : null;

    /// <summary>The song, if this user exists, is enabled, and may see and download it right now.</summary>
    private Audio? SharedSong(Guid itemId, User? user) =>
        user is not null
        && !user.HasPermission(PermissionKind.IsDisabled)
        && user.HasPermission(PermissionKind.EnableContentDownloading)
        && library.GetItemById<Audio>(itemId, user) is { IsFileProtocol: true } song
            ? song
            : null;

    // Checked on every request, so a link dies with its maker's account, permission or access to the song.
    private (Share Share, Audio Song)? Open(string? code) =>
        store.Find(code) is { } share && SharedSong(share.ItemId, users.GetUserById(share.UserId)) is { } song ? (share, song) : null;

    private sealed class EmptyNotFound : ActionResult
    {
        public override void ExecuteResult(ActionContext context) =>
            context.HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
    }
}
