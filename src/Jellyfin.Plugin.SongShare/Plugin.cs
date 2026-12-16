using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.SongShare;

public class PluginConfiguration : BasePluginConfiguration
{
    public const int MaxMinutes = 7 * 24 * 60;

    /// <summary>How long a new link works, in minutes. Read through <see cref="Lifetime"/>, which clamps it.</summary>
    public int LinkMinutes { get; set; } = 60;

    /// <summary>Off: share links answer only private and tailnet addresses.</summary>
    public bool AllowPublicAddresses { get; set; }

    public TimeSpan Lifetime() => TimeSpan.FromMinutes(Math.Clamp(LinkMinutes, 1, MaxMinutes));
}

public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public Plugin(IApplicationPaths paths, IXmlSerializer xml)
        : base(paths, xml) => Instance = this;

    public static Plugin? Instance { get; private set; }

    public override string Name => "Song Share";

    public override Guid Id => new("d52552bf-1e1b-4e4c-9588-47bbfd555895");

    public override string Description => "Share one song with an expiring link that never contains your access token.";

    public IEnumerable<PluginPageInfo> GetPages() =>
        [new PluginPageInfo { Name = "SongShare", EmbeddedResourcePath = "SongShare.config.html" }];
}
