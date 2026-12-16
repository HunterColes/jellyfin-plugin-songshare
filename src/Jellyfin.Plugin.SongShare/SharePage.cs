using System.Globalization;
using System.Net;
using System.Text;

namespace Jellyfin.Plugin.SongShare;

/// <summary>
/// The page a share link opens. No script, nothing loaded from anywhere else. Its rules are sent as headers and
/// repeated in the page, because a reverse proxy may replace the headers with its own.
/// </summary>
public static class SharePage
{
    public static string ContentSecurityPolicy(string nonce) =>
        $"default-src 'none'; img-src 'self'; media-src 'self'; style-src 'nonce-{nonce}'; "
        + "base-uri 'none'; form-action 'none'";

    public static string Render(string title, string artist, string album, string mediaBase, bool hasCover, TimeSpan left, string nonce)
    {
        static string E(string text) => WebUtility.HtmlEncode(text);
        var by = string.Join(" · ", new[] { artist, album }.Where(s => s.Length > 0));
        var cover = hasCover ? $"<img src=\"{E(mediaBase)}/cover\" alt=\"\">" : string.Empty;
        return $$"""
            <!DOCTYPE html>
            <html lang="en"><head><meta charset="utf-8">
            <meta name="viewport" content="width=device-width,initial-scale=1">
            <meta http-equiv="Content-Security-Policy" content="{{ContentSecurityPolicy(nonce)}}">
            <meta name="referrer" content="no-referrer">
            <meta name="robots" content="noindex,nofollow">
            <title>{{E(title)}}</title>
            <meta property="og:type" content="music.song">
            <meta property="og:title" content="{{E(title)}}">
            <meta property="og:description" content="{{E(by)}}">
            <style nonce="{{nonce}}">
            :root{color-scheme:dark}
            body{margin:0;min-height:100vh;display:grid;place-items:center;background:#101010;color:#eee;font:16px/1.5 system-ui,sans-serif}
            main{width:min(88vw,380px);text-align:center;padding:24px 0}
            img{width:100%;aspect-ratio:1;object-fit:cover;border-radius:10px;display:block;margin-bottom:24px}
            h1{font-size:1.35rem;line-height:1.3;margin:0 0 4px;overflow-wrap:anywhere}
            p{margin:0;color:#a8a8a8;overflow-wrap:anywhere}
            audio{width:100%;margin:24px 0 16px}
            small{color:#8a8a8a}
            </style></head><body><main>
            {{cover}}
            <h1>{{E(title)}}</h1>
            <p>{{E(by)}}</p>
            <audio controls preload="metadata" src="{{E(mediaBase)}}/audio"></audio>
            <small>This link works for another {{Left(left)}}</small>
            </main></body></html>
            """;
    }

    public static string Left(TimeSpan left)
    {
        var minutes = Math.Max(1, (int)Math.Ceiling(left.TotalMinutes));
        var (count, unit) = minutes switch
        {
            >= 2 * 1440 => (minutes / 1440, "day"),
            >= 2 * 60 => (minutes / 60, "hour"),
            _ => (minutes, "minute"),
        };
        return string.Create(CultureInfo.InvariantCulture, $"{count} {unit}{(count == 1 ? string.Empty : "s")}");
    }

    /// <summary>A readable, ASCII-only tail for the link. The server ignores it.</summary>
    public static string Slug(string title)
    {
        string plain;
        try
        {
            plain = title.Normalize(NormalizationForm.FormD);
        }
        catch (ArgumentException)
        {
            return "song"; // broken Unicode in the tag
        }

        var slug = new StringBuilder();
        foreach (var c in plain)
        {
            if (slug.Length >= 60)
            {
                break;
            }

            if (char.IsAsciiLetterOrDigit(c))
            {
                slug.Append(c);
            }
            else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && slug.Length > 0 && slug[^1] != '-')
            {
                slug.Append('-');
            }
        }

        var text = slug.ToString().Trim('-');
        return text.Length > 0 ? text : "song";
    }
}
