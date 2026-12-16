using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;

namespace Jellyfin.Plugin.SongShare;

/// <summary>One share. Holds the SHA-256 of the code, never the code itself.</summary>
public sealed record Share(string CodeHash, Guid ItemId, Guid UserId, DateTime ExpiresUtc);

/// <summary>Active shares, in memory and in one JSON file readable only by the server's user.</summary>
public sealed class ShareStore
{
    public const int MaxPerUser = 50;
    private const int CodeBytes = 32;
    private const int CodeLength = 43; // 32 bytes as unpadded base64url

    private readonly Lock _lock = new();
    private readonly string _path;
    private readonly TimeProvider _time;
    private Dictionary<string, Share> _shares;

    public ShareStore(string path, TimeProvider time)
    {
        _path = path;
        _time = time;
        _shares = Load(path);
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    /// <summary>Creates a share and returns its code, or null when the user has too many active links.</summary>
    public (string Code, Share Share)? Create(Guid itemId, Guid userId, TimeSpan lifetime)
    {
        var code = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(CodeBytes));
        var share = new Share(Hash(code), itemId, userId, Now + lifetime);
        lock (_lock)
        {
            var next = Active();
            if (next.Values.Count(s => s.UserId == userId) >= MaxPerUser)
            {
                return null;
            }

            next.Add(share.CodeHash, share);
            Save(next); // first: a link that could not be saved must not take up a place
            _shares = next;
        }

        return (code, share);
    }

    /// <summary>Returns the live share for a code, or null for anything malformed, unknown or expired.</summary>
    public Share? Find(string? code)
    {
        if (code is null || code.Length != CodeLength || !code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            return null;
        }

        lock (_lock)
        {
            return _shares.TryGetValue(Hash(code), out var share) && share.ExpiresUtc > Now ? share : null;
        }
    }

    public int Count()
    {
        lock (_lock)
        {
            return Active().Count;
        }
    }

    /// <summary>Drops one user's shares, or everyone's when userId is null.</summary>
    public int Revoke(Guid? userId)
    {
        lock (_lock)
        {
            var active = Active();
            var keep = userId is null
                ? []
                : active.Where(p => p.Value.UserId != userId).ToDictionary();
            _shares = keep; // first: a cancelled link must be dead whatever the disk does
            try
            {
                Save(keep);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                File.Delete(_path); // a full disk can still delete; otherwise a restart would bring the links back
            }

            return active.Count - keep.Count;
        }
    }

    private static string Hash(string code) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(code)));

    private static Dictionary<string, Share> Load(string path)
    {
        try
        {
            return (JsonSerializer.Deserialize<List<Share>>(File.ReadAllText(path)) ?? []).ToDictionary(s => s.CodeHash);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or ArgumentException)
        {
            return []; // no file yet, or unreadable: every old link is dead, which is the safe side
        }
    }

    private Dictionary<string, Share> Active() => _shares.Where(p => p.Value.ExpiresUtc > Now).ToDictionary();

    private void Save(Dictionary<string, Share> next)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.Delete(temp);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using (var file = new FileStream(temp, options))
        {
            JsonSerializer.Serialize(file, next.Values.ToList());
        }

        File.Move(temp, _path, overwrite: true);
    }
}
