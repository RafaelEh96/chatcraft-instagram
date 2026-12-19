using ChatCraft.Infrastructure.Context;
using ChatCraft.Infrastructure.Meta;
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
        var connection = configuration.GetConnectionString("ChatCraft")
            ?? configuration["CHATCRAFT_DB"]
            ?? "Host=localhost;Port=5432;Database=chatcraft;Username=chatcraft;Password=chatcraft_local_only";
        services.AddChatCraftContext(connection);
        var meta = configuration.GetSection(MetaApiOptions.SectionName).Get<MetaApiOptions>() ?? new();
        services.AddSingleton(meta);
        services.AddHttpClient<IMetaInstagramClient, MetaInstagramClient>(client =>
        {
            if (!string.IsNullOrWhiteSpace(meta.GraphApiVersion)) client.BaseAddress = meta.GraphBaseUri;
        });
        services.AddSingleton<ICredentialProtector, DataProtectionCredentialProtector>();
        services.AddSingleton<TrackingTokenService>();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<OperationsRepository>();
        services.AddScoped<OperationsService>();
        services.AddScoped<IInstagramConnectionRepository, InstagramConnectionRepository>();
        services.AddScoped<OAuthStateService>();
        services.AddScoped<InstagramConnectionService>();
        services.AddScoped<IInboxRepository, InboxRepository>();
        services.AddScoped<WebhookIngestionService>();
        services.AddScoped<ITrackingRepository, TrackingRepository>();
        services.AddScoped<TrackingService>();
        return services.AddDeliveryProcessing(configuration);
    }

    public static async Task MigrateChatCraftAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OperationsService>().MigrateAsync(ct);
    }
}
