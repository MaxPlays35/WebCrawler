using AngleSharp;
using Microsoft.Extensions.Options;
using WebCrawler.Configs;
using WebCrawler.Services;

namespace WebCrawler.Crawlers;

public class Bfm(ILogger<Bfm> logger, PageQueue queue, IOptions<BFMConfig> options,
    IBrowsingContext browsingContext) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            string[] sitemaps;
            using (var xml = await browsingContext.OpenAsync("https://www.bfm.ru/sitemap.xml", stoppingToken))
            {
                sitemaps = xml.QuerySelectorAll("sitemap")
                    .Select(x => x.QuerySelector("loc")?.TextContent)
                    .OfType<string>()
                    .Skip(2)
                    .ToArray();
            }

            foreach (var sitemap in sitemaps)
            {
                using var articles = await browsingContext.OpenAsync(sitemap, stoppingToken);
                var jobs = SitemapReader.Read(articles, sitemap, "BFM")
                    .Where(job => !job.Url.Contains("gallery"));
                var count = await queue.EnqueueAsync(jobs, stoppingToken);
                logger.LogInformation("Queued {Count} new URLs from {Sitemap}", count, sitemap);
                await Task.Delay(TimeSpan.FromMilliseconds(options.Value.BatchDelayMs), stoppingToken);
            }
            await Task.Delay(TimeSpan.FromMilliseconds(options.Value.RefetchDelayMs), stoppingToken);
        }
    }
}
