using ChatCraft.Infrastructure;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ChatCraft.Workers;

public static class WorkerProgram
{
    public static Task Main(string[] args) => CreateBuilder(args).Build().RunAsync();

    public static HostApplicationBuilder CreateBuilder(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
        builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);
        builder.Services.AddChatCraftRuntime(builder.Configuration);
        builder.Services.AddDeliveryProcessing(builder.Configuration);
        return builder;
    }
}
