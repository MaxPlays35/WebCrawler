using Microsoft.Extensions.Logging.Abstractions;
using WebCrawler.Crawlers;
using Xunit;

namespace WebCrawler.Tests;

public sealed class MaritimeNewsSourceTests
{
    private static readonly DateOnly Since = new(2025, 7, 1);

    [Fact]
    public async Task KorabelReadsNewestNumberedMapFirstAndKeepsRecentNews()
    {
        const string prefix = "https://www.korabel.ru/sitemap_news";
        const string url = "https://www.korabel.ru/news/comments/novoe_sudno-1.html";
        using var http = new HttpClient(new MapHandler(prefix + ".xml", $"""
            <sitemapindex>
              <sitemap><loc>{prefix}9.xml</loc></sitemap>
              <sitemap><loc>{prefix}10.xml</loc></sitemap>
              <sitemap><loc>{prefix}10.xml</loc></sitemap>
              <sitemap><loc>https://www.korabel.ru/sitemap_jobs11.xml</loc></sitemap>
              <sitemap><loc>https://other.example/sitemap_news12.xml</loc></sitemap>
            </sitemapindex>
            """, prefix + "10.xml", $"""
            <urlset>
              <url><loc>{url}</loc><lastmod>2025-07-01T00:05:06+03:00</lastmod></url>
              <url><loc>{url}?print=1</loc><lastmod>2025-07-02</lastmod></url>
              <url><loc>https://www.korabel.ru/news/list/sea.html</loc><lastmod>2025-07-02</lastmod></url>
              <url><loc>https://www.korabel.ru/news/comments/old.html</loc><lastmod>2004-01-05</lastmod></url>
            </urlset>
            """));
        var reader = new SitemapReader(http, NullLogger<SitemapReader>.Instance);
        var source = MaritimeNewsSource.Korabel;

        var maps = await source.ReadSitemapsAsync(reader, default);
        Assert.Equal([prefix + "10.xml", prefix + "9.xml"], maps);
        var job = Assert.Single(await source.ReadArticlesAsync(reader, maps[0], Since).ToArrayAsync());
        Assert.Equal(url, job.Url);
        Assert.Equal("Korabel", job.Source);
        Assert.Equal(maps[0], job.SitemapUrl);
        Assert.Equal(new DateTimeOffset(2025, 7, 1, 0, 5, 6, TimeSpan.FromHours(3)), job.LastModified);
    }

    [Fact]
    public async Task PortNewsReadsFirstMapFirstAndSkipsDirectoriesTagsAndOtherHosts()
    {
        const string prefix = "https://portnews.ru/sitemap-";
        using var http = new HttpClient(new MapHandler("https://portnews.ru/sitemap.xml", $"""
            <sitemapindex>
              <sitemap><loc>{prefix}2.xml</loc></sitemap>
              <sitemap><loc>{prefix}1.xml</loc></sitemap>
              <sitemap><loc>{prefix}0.xml?x=1</loc></sitemap>
              <sitemap><loc>https://other.example/sitemap-3.xml</loc></sitemap>
            </sitemapindex>
            """, prefix + "1.xml", """
            <urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
              <url><loc>https://portnews.ru/news/</loc><lastmod>2026-12-24</lastmod></url>
              <url><loc>https://portnews.ru/news/tags/11/</loc><lastmod>2026-12-24</lastmod></url>
              <url><loc>https://portnews.ru/companies/11/</loc><lastmod>2026-12-24</lastmod></url>
              <url><loc>https://other.example/news/11/</loc><lastmod>2026-12-24</lastmod></url>
              <url><loc>https://portnews.ru/news/11/</loc><lastmod>2017-03-31</lastmod></url>
              <url><loc>https://portnews.ru/news/401325/</loc><lastmod>2025-07-01</lastmod></url>
            </urlset>
            """));
        var reader = new SitemapReader(http, NullLogger<SitemapReader>.Instance);
        var source = MaritimeNewsSource.PortNews;

        var maps = await source.ReadSitemapsAsync(reader, default);
        Assert.Equal([prefix + "1.xml", prefix + "2.xml"], maps);
        var job = Assert.Single(await source.ReadArticlesAsync(reader, maps[0], Since).ToArrayAsync());
        Assert.Equal("https://portnews.ru/news/401325/", job.Url);
        Assert.Equal("PortNews", job.Source);
        Assert.Equal(maps[0], job.SitemapUrl);
        Assert.Equal(new DateTime(2025, 7, 1), job.LastModified?.Date);
    }

    private sealed class MapHandler(string index, string indexXml, string map, string mapXml) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var url = request.RequestUri!.AbsoluteUri;
            Assert.True(url == index || url == map);
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent(url == index ? indexXml : mapXml) });
        }
    }
}
