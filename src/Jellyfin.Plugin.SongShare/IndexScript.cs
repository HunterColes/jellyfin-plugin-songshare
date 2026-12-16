using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace Jellyfin.Plugin.SongShare;

public sealed class IndexScriptFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.UseMiddleware<IndexScriptMiddleware>();
        next(app);
    };
}

/// <summary>Adds one script tag to Jellyfin's index page as it is served. No file on disk changes.</summary>
public sealed class IndexScriptMiddleware(RequestDelegate next)
{
    public const string Tag = "<script defer src=\"../SongShare/client.js\"></script>";

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        if (!HttpMethods.IsGet(context.Request.Method)
            || !(path.EndsWith("/web/", StringComparison.OrdinalIgnoreCase) || path.EndsWith("/web/index.html", StringComparison.OrdinalIgnoreCase)))
        {
            await next(context);
            return;
        }

        // Ask for the whole, uncompressed page: an unchanged 304 would leave the browser an old copy without the tag.
        foreach (var header in new[] { "Accept-Encoding", "If-None-Match", "If-Modified-Since", "Range", "If-Range" })
        {
            context.Request.Headers.Remove(header);
        }

        var original = context.Response.Body;
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await next(context);
        }
        finally
        {
            context.Response.Body = original;
        }

        var body = buffer.ToArray();
        if (context.Response.StatusCode == StatusCodes.Status200OK
            && context.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true
            && !context.Response.Headers.ContainsKey("Content-Encoding"))
        {
            body = Encoding.UTF8.GetBytes(AddTag(Encoding.UTF8.GetString(body)));
            context.Response.ContentLength = body.Length;
            context.Response.Headers.Remove("ETag");
            context.Response.Headers.Remove("Last-Modified");
            context.Response.Headers.Remove("Accept-Ranges");
        }

        if (body.Length > 0)
        {
            await original.WriteAsync(body, context.RequestAborted);
        }
    }

    public static string AddTag(string html)
    {
        var at = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return at < 0 ? html : html.Insert(at, Tag);
    }
}
