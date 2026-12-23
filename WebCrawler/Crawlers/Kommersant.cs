using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using WebCrawler.Configs;
using WebCrawler.Services;

namespace WebCrawler.Crawlers;

public class Kommersant(ILogger<Kommersant> logger, PageQueue queue, IOptions<KommersantConfig> options,
    SitemapReader reader) : BackgroundService
{
    private const string Index = "https://www.kommersant.ru/sitemaps/all_docs_sitemap.xml";
    private static readonly Regex MonthlyMap = new(
        @"^https://www\.kommersant\.ru/sitemaps/archive/sitemap-[0-9]{4}-(0[1-9]|1[0-2])\.xml$");
    private static readonly Regex Article = new(@"^https://www\.kommersant\.ru/doc/[0-9]+$");

    public static ValueTask<string[]> ReadSitemapsAsync(SitemapReader reader, int months, CancellationToken token) =>
        reader.ReadIndexAsync(Index)
            .Where(url => MonthlyMap.IsMatch(url))
            .Distinct()
            .OrderDescending(StringComparer.Ordinal)
            .Take(months)
            .ToArrayAsync(token);

    public static IAsyncEnumerable<JobData> ReadArticlesAsync(SitemapReader reader, string sitemap) =>
        reader.ReadAsync(sitemap, KommersantConfig.Source).Where(job => Article.IsMatch(job.Url));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var nextArchiveScan = DateTime.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            // Recheck older months daily for missed entries without replaying the archive every five minutes.
            var scanArchive = DateTime.UtcNow >= nextArchiveScan;
            var months = scanArchive ? options.Value.ArchiveMonths : 1;
            var sitemaps = await ReadSitemapsAsync(reader, months, stoppingToken);
            foreach (var sitemap in sitemaps)
            {
                var count = await queue.EnqueueAsync(ReadArticlesAsync(reader, sitemap), stoppingToken);
                logger.LogInformation("Queued {Count} new URLs from {Sitemap}", count, sitemap);
                await Task.Delay(TimeSpan.FromMilliseconds(options.Value.BatchDelayMs), stoppingToken);
            }
            if (scanArchive && sitemaps.Length == months)
                nextArchiveScan = DateTime.UtcNow.AddDays(1);

            await Task.Delay(TimeSpan.FromMilliseconds(options.Value.RefetchDelayMs), stoppingToken);
        }
    }
}
