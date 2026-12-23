using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using WebCrawler.Crawlers;
using Xunit;

namespace WebCrawler.Tests;

public sealed class KommersantTests
{
    private const string Archive = "https://www.kommersant.ru/sitemaps/archive/";

    [Fact]
    public async Task TakesLatestDistinctMonthlyMapsNewestFirst()
    {
        using var http = new HttpClient(new MapHandler("https://www.kommersant.ru/sitemaps/all_docs_sitemap.xml", $"""
            <sitemapindex xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
              <sitemap><loc>{Archive}sitemap-1990-01.xml</loc></sitemap>
              <sitemap><loc>{Archive}sitemap-2026-01.xml</loc></sitemap>
              <sitemap><loc>{Archive}sitemap-2026-01.xml</loc></sitemap>
              <sitemap><loc>{Archive}sitemap-2025-12.xml</loc></sitemap>
              <sitemap><loc>{Archive}sitemap-2026-13.xml</loc></sitemap>
              <sitemap><loc>https://other.example/sitemaps/archive/sitemap-2026-02.xml</loc></sitemap>
            </sitemapindex>
            """));
        var reader = new SitemapReader(http, NullLogger<SitemapReader>.Instance);

        var maps = await Kommersant.ReadSitemapsAsync(reader, 2, default);

        Assert.Equal([Archive + "sitemap-2026-01.xml", Archive + "sitemap-2025-12.xml"], maps);
    }

    [Fact]
    public async Task KeepsOnlyArticleUrlsAndPreservesJobMetadata()
    {
        const string map = Archive + "sitemap-2026-01.xml";
        using var http = new HttpClient(new MapHandler(map, """
            <urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
              <url><loc>https://www.kommersant.ru/doc/42</loc><lastmod>2026-01-03T12:34+03:00</lastmod></url>
              <url><loc>https://www.kommersant.ru/doc/preview/43</loc></url>
              <url><loc>https://www.kommersant.ru/doc/42?from=feed</loc></url>
              <url><loc>https://other.example/doc/44</loc></url>
            </urlset>
            """));
        var reader = new SitemapReader(http, NullLogger<SitemapReader>.Instance);

        var job = Assert.Single(await Kommersant.ReadArticlesAsync(reader, map).ToArrayAsync());

        Assert.Equal("https://www.kommersant.ru/doc/42", job.Url);
        Assert.Equal("Kommersant", job.Source);
        Assert.Equal(map, job.SitemapUrl);
        Assert.Equal(new DateTimeOffset(2026, 1, 3, 12, 34, 0, TimeSpan.FromHours(3)), job.LastModified);
    }

    private sealed class MapHandler(string url, string xml) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(url, request.RequestUri?.AbsoluteUri);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(xml) });
        }
    }
}
