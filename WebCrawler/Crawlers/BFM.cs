using Microsoft.Extensions.Options;
using WebCrawler.Configs;
using WebCrawler.Services;

namespace WebCrawler.Crawlers;

public class Bfm(ILogger<Bfm> logger, PageQueue queue, IOptions<BFMConfig> options,
    SitemapReader reader) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            // Close the index response before processing the maps and waiting between them.
            var sitemaps = await reader.ReadIndexAsync("https://www.bfm.ru/sitemap.xml")
                .Skip(2)
                .ToArrayAsync(stoppingToken);

            foreach (var sitemap in sitemaps)
            {
                var jobs = reader.ReadAsync(sitemap, "BFM")
                    .Where(job => !job.Url.Contains("gallery"));
                var count = await queue.EnqueueAsync(jobs, stoppingToken);
                logger.LogInformation("Queued {Count} new URLs from {Sitemap}", count, sitemap);
                await Task.Delay(TimeSpan.FromMilliseconds(options.Value.BatchDelayMs), stoppingToken);
            }
            await Task.Delay(TimeSpan.FromMilliseconds(options.Value.RefetchDelayMs), stoppingToken);
        }
    }
}
