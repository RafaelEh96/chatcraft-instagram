using ChatCraft.Infrastructure.Meta;
using Microsoft.Extensions.DependencyInjection;

namespace ChatCraft.Web.Panel;

public static class PanelServiceCollectionExtensions
{
    public static IServiceCollection AddChatCraftPanel(this IServiceCollection services)
    {
        services.AddScoped<AutomationPanelBff>();
        services.AddScoped<InstagramMediaCatalog>();
        services.AddSingleton<OperatorSessionRegistry>();
        services.AddHttpClient("chatcraft-graph", (provider, client) =>
        {
            client.BaseAddress = provider.GetRequiredService<MetaApiOptions>().GraphBaseUri;
            client.Timeout = TimeSpan.FromSeconds(20);
        });
        return services;
    }
}
