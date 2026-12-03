using System.Threading.Channels;

namespace OfficeSupply.Api.Security;

public sealed class AccountRecoveryQueue(IServiceScopeFactory scopes, ILogger<AccountRecoveryQueue> logger)
    : BackgroundService
{
    private readonly Channel<string> requests = Channel.CreateBounded<string>(new BoundedChannelOptions(128)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.DropWrite
    });

    internal void Enqueue(string email) => requests.Writer.TryWrite(email);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var email in requests.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var recovery = scope.ServiceProvider.GetRequiredService<AccountRecovery>();
                await recovery.DeliverAsync(email, stoppingToken);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Account recovery delivery failed ({ErrorType}).", error.GetType().Name);
            }
        }
    }
}
