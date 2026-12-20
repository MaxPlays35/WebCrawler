namespace WebCrawler.Services;

public sealed class QueueRecoveryService(PageQueue queue, ILogger<QueueRecoveryService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await queue.RecoverAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Unable to recover expired crawl jobs");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
