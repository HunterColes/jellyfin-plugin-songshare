using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.SongShare;

public sealed class ServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton(p => new ShareStore(
            Path.Combine(p.GetRequiredService<IApplicationPaths>().DataPath, "songshare", "shares.json"),
            TimeProvider.System));
        serviceCollection.AddTransient<IStartupFilter, IndexScriptFilter>();
    }
}
