using ChatCraft.Infrastructure;
using ChatCraft.Repository;
using ChatCraft.Repository.Accounts;
using ChatCraft.Repository.Tracking;
using ChatCraft.Repository.Webhooks;
using ChatCraft.Service;
using ChatCraft.Service.Accounts;
using ChatCraft.Service.Tracking;
using ChatCraft.Service.Webhooks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ChatCraft.Application;

public static class ChatCraftRegistration
{
    public static IServiceCollection AddChatCraftApplication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddChatCraftRuntime(configuration);
        services.AddScoped<OperationsRepository>();
        services.AddScoped<OperationsService>();
        services.AddScoped<IInstagramConnectionRepository, InstagramConnectionRepository>();
        services.AddScoped<OAuthStateService>();
        services.AddScoped<InstagramConnectionService>();
        services.AddScoped<IInboxRepository, InboxRepository>();
        services.AddScoped<WebhookIngestionService>();
        services.AddScoped<ITrackingRepository, TrackingRepository>();
        services.AddScoped<TrackingService>();
        return services;
    }

    public static async Task MigrateChatCraftAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OperationsService>().MigrateAsync(ct);
    }
}
