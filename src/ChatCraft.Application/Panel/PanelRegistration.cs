using ChatCraft.Infrastructure.Meta;
using ChatCraft.Contracts.Panel;
using ChatCraft.Repository.Panel;
using ChatCraft.Service.Panel;
using Microsoft.Extensions.DependencyInjection;

namespace ChatCraft.Application.Panel;

public static class PanelRegistration
{
    public static IServiceCollection AddPanelApplication(this IServiceCollection services)
    {
        services.AddSingleton(provider =>
        {
            var meta = provider.GetRequiredService<MetaApiOptions>();
            return new PanelFeatures(meta.FollowerLookupValidated, meta.CanConnect);
        });
        services.AddScoped<AutomationPanelBff>();
        services.AddScoped<AutomationService>();
        services.AddScoped<IAutomationRepository, AutomationRepository>();
        services.AddScoped<IInstagramMediaClient, InstagramMediaClient>();
        services.AddHttpClient("chatcraft-graph", (provider, client) =>
        {
            client.BaseAddress = provider.GetRequiredService<MetaApiOptions>().GraphBaseUri;
            client.Timeout = TimeSpan.FromSeconds(20);
        });
        return services;
    }
}
