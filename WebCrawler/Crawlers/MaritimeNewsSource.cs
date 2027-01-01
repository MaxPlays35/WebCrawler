using System.Globalization;
using System.Text.RegularExpressions;
using WebCrawler.Configs;

namespace WebCrawler.Crawlers;

public sealed class MaritimeNewsSource(string name, string index, Regex sitemap, Regex article, bool newestLast)
{
    public static readonly MaritimeNewsSource Korabel = new(MaritimeNewsConfig.Korabel,
        "https://www.korabel.ru/sitemap_news.xml",
        new(@"^https://www\.korabel\.ru/sitemap_news[1-9][0-9]*\.xml$"),
        new(@"^https://www\.korabel\.ru/news/comments/[^/?#\\\s]+\.html$"), newestLast: true);

    public static readonly MaritimeNewsSource PortNews = new(MaritimeNewsConfig.PortNews,
        "https://portnews.ru/sitemap.xml",
        new(@"^https://portnews\.ru/sitemap-[1-9][0-9]*\.xml$"),
        new(@"^https://portnews\.ru/news/[0-9]+/$"), newestLast: false);

    private static readonly StringComparer MapOrder =
        StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.NumericOrdering);

    public string Name => name;

    public async Task<string[]> ReadSitemapsAsync(SitemapReader reader, CancellationToken token)
    {
        var maps = await reader.ReadIndexAsync(index)
            .Where(url => sitemap.IsMatch(url))
            .Distinct()
            .ToArrayAsync(token);
        Array.Sort(maps, MapOrder);
        if (newestLast)
            Array.Reverse(maps);
        return maps;
    }

    // PortNews supplies a calendar date, Korabel a timestamp with a Moscow offset.
    // Compare the published date without shifting midnight to another time zone.
    public IAsyncEnumerable<JobData> ReadArticlesAsync(SitemapReader reader, string map, DateOnly since) =>
        reader.ReadAsync(map, Name).Where(job => job.LastModified is { } modified
            && DateOnly.FromDateTime(modified.Date) >= since && article.IsMatch(job.Url));
}
