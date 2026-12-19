using ChatCraft.Infrastructure.Context;
using ChatCraft.Infrastructure.Meta;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ChatCraft.Infrastructure;

public static class RuntimeRegistration
{
    public static IServiceCollection AddChatCraftRuntime(this IServiceCollection services, IConfiguration configuration)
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

        var dataProtection = services.AddDataProtection().SetApplicationName("ChatCraft");
        var keyPath = configuration["DataProtection:KeyPath"];
        if (!string.IsNullOrWhiteSpace(keyPath))
            dataProtection.PersistKeysToFileSystem(Directory.CreateDirectory(keyPath));

        services.AddSingleton<ICredentialProtector, DataProtectionCredentialProtector>();
        services.AddSingleton<TrackingTokenService>();
        services.AddSingleton(TimeProvider.System);
        return services;
    }
}
