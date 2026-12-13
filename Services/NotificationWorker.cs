using System.Threading.Channels;

namespace Tiangge.Services;

public sealed class NotificationQueue
{
    private readonly Channel<bool> signal = Channel.CreateBounded<bool>(1);

    public void Wake() => signal.Writer.TryWrite(true);

    public async Task Wait(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            await signal.Reader.ReadAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Poll the durable queue even when a publisher exited before signaling.
        }
    }
}

public sealed class NotificationWorker(NotificationQueue queue, IServiceScopeFactory scopes,
    ILogger<NotificationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        using var reminders = new PeriodicTimer(TimeSpan.FromMinutes(5));
        await Task.WhenAll(Followers(cancellationToken), Reminders(reminders, cancellationToken));
    }

    private async Task Followers(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var market = scope.ServiceProvider.GetRequiredService<Marketplace>();
                while (await market.DeliverFollowerBatch(cancellationToken) is { } count)
                    logger.LogDebug("Processed {Count} follower notifications.", count);
            }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(error, "Could not deliver follower notifications. The pending work will be retried.");
            }
            await queue.Wait(cancellationToken);
        }
    }

    private async Task Reminders(PeriodicTimer timer, CancellationToken cancellationToken)
    {
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var market = scope.ServiceProvider.GetRequiredService<Marketplace>();
                int count;
                do
                {
                    count = await market.SendReminders(cancellationToken);
                    if (count > 0)
                        logger.LogDebug("Processed {Count} schedule reminders.", count);
                } while (count == Marketplace.NotificationBatchSize);
            }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(error, "Could not create upcoming schedule reminders.");
            }
        }
    }
}
