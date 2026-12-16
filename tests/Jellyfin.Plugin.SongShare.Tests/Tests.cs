using System.Net;
using System.Text;
using Jellyfin.Plugin.SongShare;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Jellyfin.Plugin.SongShare.Tests;

public sealed class Clock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;
}

public sealed class ShareStoreTests : IDisposable
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);
    private readonly string _dir = Directory.CreateTempSubdirectory().FullName;
    private readonly Clock _clock = new();
    private readonly Guid _song = Guid.NewGuid();
    private readonly Guid _user = Guid.NewGuid();

    private string FilePath => Path.Combine(_dir, "sub", "shares.json");

    private ShareStore Store() => new(FilePath, _clock);

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void A_code_opens_only_its_song_until_it_expires()
    {
        var store = Store();
        var code = store.Create(_song, _user, Hour)!.Value.Code;
        Assert.Equal(43, code.Length);
        Assert.Equal(_song, store.Find(code)!.ItemId);
        _clock.Now += Hour - TimeSpan.FromSeconds(1);
        Assert.NotNull(store.Find(code));
        _clock.Now += TimeSpan.FromSeconds(1);
        Assert.Null(store.Find(code));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("../../../../../../../../../../../etc/passwd")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("ÄAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public void Wrong_codes_open_nothing(string? code)
    {
        var store = Store();
        store.Create(_song, _user, Hour);
        Assert.Null(store.Find(code));
    }

    [Fact]
    public void The_stored_hash_is_not_a_code_and_the_file_never_holds_one()
    {
        var store = Store();
        var (code, share) = store.Create(_song, _user, Hour)!.Value;
        Assert.DoesNotContain(code, File.ReadAllText(FilePath));
        Assert.Null(store.Find(share.CodeHash));
        Assert.Null(store.Find(share.CodeHash[..43]));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(FilePath));
    }

    [Fact]
    public void Links_survive_a_restart_but_not_past_their_time()
    {
        var code = Store().Create(_song, _user, Hour)!.Value.Code;
        Assert.NotNull(Store().Find(code));
        _clock.Now += Hour;
        Assert.Null(Store().Find(code));
    }

    [Fact]
    public void A_damaged_file_means_no_links()
    {
        var code = Store().Create(_song, _user, Hour)!.Value.Code;
        File.WriteAllText(FilePath, "{oops");
        Assert.Null(Store().Find(code));
    }

    [Fact]
    public void Revoking_one_user_leaves_the_others_and_survives_a_restart()
    {
        var store = Store();
        var mine = store.Create(_song, _user, Hour)!.Value.Code;
        var theirs = store.Create(_song, Guid.NewGuid(), Hour)!.Value.Code;
        Assert.Equal(1, store.Revoke(_user));
        Assert.Null(store.Find(mine));
        Assert.Null(Store().Find(mine));
        Assert.NotNull(store.Find(theirs));
        Assert.Equal(1, store.Revoke(null));
        Assert.Equal(0, store.Count());
    }

    [Fact]
    public void When_the_disk_refuses_a_cancelled_link_stays_dead_and_a_new_one_takes_no_place()
    {
        var store = Store();
        var code = store.Create(_song, _user, Hour)!.Value.Code;
        Directory.CreateDirectory(Path.Combine(FilePath + ".tmp", "in-the-way")); // no temp file can be written
        Assert.ThrowsAny<Exception>(() => store.Create(_song, _user, Hour));
        Assert.Equal(1, store.Count());
        Assert.Equal(1, store.Revoke(null));
        Assert.Null(store.Find(code));
        Assert.Null(Store().Find(code));
    }

    [Fact]
    public void Each_user_has_a_cap_that_frees_up_as_links_expire()
    {
        var store = Store();
        for (var i = 0; i < ShareStore.MaxPerUser; i++)
        {
            Assert.NotNull(store.Create(_song, _user, Hour));
        }

        Assert.Null(store.Create(_song, _user, Hour));
        Assert.NotNull(store.Create(_song, Guid.NewGuid(), Hour));
        _clock.Now += Hour;
        Assert.NotNull(store.Create(_song, _user, Hour));
    }
}

public sealed class PrivateNetworkTests
{
    [Theory]
    [InlineData("192.168.1.5", true)]
    [InlineData("10.0.0.18", true)]
    [InlineData("172.19.0.1", true)]
    [InlineData("100.64.0.7", true)]
    [InlineData("100.127.255.255", true)]
    [InlineData("::ffff:10.0.0.1", true)]
    [InlineData("fd7a:115c:a1e0::1", true)]
    [InlineData("::1", true)]
    [InlineData("100.128.0.1", false)]
    [InlineData("172.32.0.1", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("::ffff:8.8.8.8", false)]
    [InlineData("2606:4700::1", false)]
    public void Knows_private_from_public(string ip, bool expected) =>
        Assert.Equal(expected, PrivateNetwork.IsPrivate(IPAddress.Parse(ip)));

    [Theory]
    [InlineData("X-Forwarded-For", "100.64.0.7", true)]
    [InlineData("X-Forwarded-For", "192.168.1.2, 172.19.0.1", true)]
    [InlineData("X-Forwarded-For", "192.168.1.2:5123", true)]
    [InlineData("X-Forwarded-For", "8.8.8.8, 172.19.0.1", false)]
    [InlineData("X-Forwarded-For", "10.0.0.1, 8.8.8.8", false)]
    [InlineData("X-Forwarded-For", "unknown", false)]
    [InlineData("CF-Connecting-IP", "8.8.8.8", false)]
    [InlineData("X-Real-IP", "8.8.8.8", false)]
    [InlineData("Tailscale-Funnel-Request", "?1", false)]
    public void Any_public_hop_is_refused(string header, string value, bool expected)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("172.19.0.1");
        context.Request.Headers[header] = value;
        Assert.Equal(expected, PrivateNetwork.Allows(context.Request));
    }

    [Fact]
    public void A_public_or_unknown_peer_is_refused()
    {
        var context = new DefaultHttpContext();
        Assert.False(PrivateNetwork.Allows(context.Request));
        context.Connection.RemoteIpAddress = IPAddress.Parse("8.8.8.8");
        context.Request.Headers["X-Forwarded-For"] = "10.0.0.1";
        Assert.False(PrivateNetwork.Allows(context.Request));
    }
}

public sealed class SharePageTests
{
    [Fact]
    public void Hostile_tags_stay_text()
    {
        const string Evil = "\"><script>alert(1)</script>";
        var html = SharePage.Render(Evil, Evil, Evil, "/x", true, TimeSpan.FromHours(1), "n");
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;", html);
    }

    [Theory]
    [InlineData("Clair de Lune", "Clair-de-Lune")]
    [InlineData("Déjà Vu (Live)", "Deja-Vu-Live")]
    [InlineData("../../x?y#z", "x-y-z")]
    [InlineData("東京", "song")]
    [InlineData("", "song")]
    [InlineData("bad \uFFFE tag", "song")]
    public void Slugs_are_plain(string title, string slug) => Assert.Equal(slug, SharePage.Slug(title));
}

public sealed class LeftTests
{
    [Theory]
    [InlineData(0, "1 minute")]
    [InlineData(59.2, "60 minutes")]
    [InlineData(150, "2 hours")]
    [InlineData(10080, "7 days")]
    public void Time_left_reads_well(double minutes, string text) => Assert.Equal(text, SharePage.Left(TimeSpan.FromMinutes(minutes)));
}

public sealed class IndexScriptTests
{
    private static async Task<(HttpContext Context, string Body)> Run(string path, string type, string body, int status = 200)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = path;
        context.Request.Headers.IfNoneMatch = "\"old\"";
        context.Response.Body = new MemoryStream();
        await new IndexScriptMiddleware(async c =>
        {
            c.Response.StatusCode = status;
            c.Response.ContentType = type;
            c.Response.Headers.ETag = "\"v\"";
            await c.Response.Body.WriteAsync(Encoding.UTF8.GetBytes(body));
        }).InvokeAsync(context);
        return (context, Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray()));
    }

    [Theory]
    [InlineData("/web/")]
    [InlineData("/web/index.html")]
    [InlineData("/jellyfin/web/index.html")]
    public async Task The_index_page_gets_the_script_once(string path)
    {
        var (context, body) = await Run(path, "text/html", "<body>é</body>");
        Assert.Equal("<body>é" + IndexScriptMiddleware.Tag + "</body>", body);
        Assert.Equal(Encoding.UTF8.GetByteCount(body), context.Response.ContentLength);
        Assert.False(context.Response.Headers.ContainsKey("ETag"));
        Assert.False(context.Request.Headers.ContainsKey("If-None-Match"));
    }

    [Theory]
    [InlineData("/web/main.js", "text/javascript", 200)]
    [InlineData("/web/other.html", "text/html", 200)]
    [InlineData("/web/index.html", "text/html", 500)]
    public async Task Everything_else_passes_untouched(string path, string type, int status) =>
        Assert.Equal("<body></body>", (await Run(path, type, "<body></body>", status)).Body);
}
