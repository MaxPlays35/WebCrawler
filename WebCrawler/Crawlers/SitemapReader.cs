using AngleSharp.Dom;

namespace WebCrawler.Crawlers;

internal static class SitemapReader
{
    public static IEnumerable<JobData> Read(IDocument document, string sitemapUrl, string source)
    {
        foreach (var entry in document.QuerySelectorAll("url"))
        {
            var url = entry.QuerySelector("loc")?.TextContent;
            if (string.IsNullOrWhiteSpace(url))
                continue;

            yield return new JobData
            {
                Url = url,
                Source = source,
                SitemapUrl = sitemapUrl,
                LastModified = DateTimeOffset.TryParse(entry.QuerySelector("lastmod")?.TextContent, out var modified)
                    ? modified
                    : null
            };
        }
    }
}
