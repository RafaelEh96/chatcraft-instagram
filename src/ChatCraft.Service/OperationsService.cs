using ChatCraft.Repository;
using Microsoft.Extensions.Logging;

namespace ChatCraft.Service;

public sealed partial class OperationsService(OperationsRepository repository, ILogger<OperationsService> logger)
{
    public Task MigrateAsync(CancellationToken ct) => repository.MigrateAsync(ct);

    public async Task<bool> IsReadyAsync(CancellationToken ct)
    {
        try { return await repository.IsReadyAsync(ct); }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            ReadinessFailed(logger, ex);
            return false;
        }
    }

    public async Task<(int Queued, int Uncertain, int OperationalAccounts)> CountAsync(CancellationToken ct)
    {
        var counts = await repository.CountAsync(ct);
        return (counts.Queued, counts.Uncertain, counts.OperationalAccounts);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Falha na verificação de disponibilidade do banco.")]
    private static partial void ReadinessFailed(ILogger logger, Exception error);
}
