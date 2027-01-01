using Microsoft.Extensions.Options;
using WebCrawler.Configs;
using WebCrawler.Services;

namespace WebCrawler.Crawlers;

public sealed class MaritimeNewsCrawler(MaritimeNewsSource source, SitemapReader reader, PageQueue queue,
    IOptionsMonitor<MaritimeNewsConfig> options, ILogger<MaritimeNewsCrawler> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var nextArchiveScan = DateTimeOffset.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            var config = options.Get(source.Name);
            var now = DateTimeOffset.UtcNow;
            var scanArchive = now >= nextArchiveScan;
            // These numbered maps span years. Only revisit recent entries between daily scans.
            var since = scanArchive
                ? new DateOnly(now.Year, now.Month, 1).AddMonths(1 - config.ArchiveMonths)
                : DateOnly.FromDateTime(now.UtcDateTime).AddMonths(-1);
            var maps = await source.ReadSitemapsAsync(reader, stoppingToken);
            foreach (var map in maps.Take(scanArchive ? maps.Length : 1))
            {
                var jobs = source.ReadArticlesAsync(reader, map, since);
                var count = await queue.EnqueueAsync(jobs, stoppingToken);
                logger.LogInformation("Queued {Count} new URLs from {Sitemap}", count, map);
                await Task.Delay(TimeSpan.FromMilliseconds(config.BatchDelayMs), stoppingToken);
            }
            if (scanArchive && maps.Length > 0)
                nextArchiveScan = now.AddDays(1);

            await Task.Delay(TimeSpan.FromMilliseconds(config.RefetchDelayMs), stoppingToken);
        }
    }
}
