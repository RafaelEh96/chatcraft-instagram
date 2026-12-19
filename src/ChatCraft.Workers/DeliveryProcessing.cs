using ChatCraft.Repository;
using ChatCraft.Service;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ChatCraft.Workers;

public sealed class DeliveryProcessing(DeliveryService service, IOptions<WorkerOptions> options)
{
    public Task<bool> ProcessNextAsync(CancellationToken ct) =>
        service.ProcessNextAsync(TimeSpan.FromSeconds(Math.Clamp(options.Value.LeaseSeconds, 10, 600)), ct);
}

public static class DeliveryProcessingRegistration
{
    public static IServiceCollection AddDeliveryProcessing(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<WorkerOptions>(configuration.GetSection("Worker"));
        services.Configure<TrackingOptions>(configuration.GetSection("Tracking"));
        services.AddScoped<IJobStore, PostgresJobStore>();
        services.AddScoped<IDeliveryRepository, DeliveryRepository>();
        services.AddScoped<DeliveryService>();
        services.AddScoped<DeliveryProcessing>();
        if (configuration.GetValue("Worker:Enabled", true))
            services.AddHostedService<DeliveryQueueWorker>();
        return services;
    }
}
