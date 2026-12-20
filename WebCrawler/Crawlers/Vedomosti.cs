using AngleSharp;
using Microsoft.Extensions.Options;
using WebCrawler.Configs;
using WebCrawler.Services;

namespace WebCrawler.Crawlers;

public class Vedomosti(ILogger<Vedomosti> logger, PageQueue queue, IOptions<VedomostiConfig> options,
    IBrowsingContext browsingContext) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            for (var i = 1; i <= 5; i++)
            {
                var sitemap = $"https://www.vedomosti.ru/sitemap_news{i}.xml";
                using var articles = await browsingContext.OpenAsync(sitemap, stoppingToken);
                var count = await queue.EnqueueAsync(SitemapReader.Read(articles, sitemap, "Vedomosti"), stoppingToken);
                logger.LogInformation("Queued {Count} new URLs from {Sitemap}", count, sitemap);
                await Task.Delay(TimeSpan.FromMilliseconds(options.Value.BatchDelayMs), stoppingToken);
            }
            await Task.Delay(TimeSpan.FromMilliseconds(options.Value.RefetchDelayMs), stoppingToken);
        }
    }
}
