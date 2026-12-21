using System.IO.Pipelines;
using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using WebCrawler.Crawlers;
using Xunit;

namespace WebCrawler.Tests;

public sealed class SitemapReaderTests
{
    private const string Map = "https://news.example/sitemap.xml";

    [Fact]
    public async Task YieldsTheFirstBatchBeforeTheResponseEnds()
    {
        var pipe = new Pipe();
        await using var body = pipe.Reader.AsStream();
        using var http = new HttpClient(new MapHandler(body));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var reader = new SitemapReader(http, NullLogger<SitemapReader>.Instance);
        var entries = string.Concat(Enumerable.Range(1, 100)
            .Select(i => $"<url><loc>https://news.example/{i}</loc></url>"));
        await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("<urlset>" + entries));

        await using var batches = reader.ReadAsync(Map, "Vedomosti").Chunk(100)
            .GetAsyncEnumerator(timeout.Token);
        Assert.True(await batches.MoveNextAsync());
        Assert.Equal(100, batches.Current.Length);
        Assert.Equal("https://news.example/100", batches.Current[^1].Url);

        await pipe.Writer.WriteAsync("<url><loc>https://news.example/101</loc></url></urlset>"u8.ToArray());
        await pipe.Writer.CompleteAsync();
        Assert.True(await batches.MoveNextAsync());
        Assert.Equal("https://news.example/101", Assert.Single(batches.Current).Url);
        Assert.False(await batches.MoveNextAsync());
    }

    [Fact]
    public async Task ReadsOnlyDirectFieldsAndPreservesMetadata()
    {
        const string xml = """
            <urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:image="urn:image">
              <url/>
              <url><loc>  </loc></url>
              <url><image:image><image:loc>https://news.example/photo</image:loc></image:image></url>
              <url><loc> https://news.example/1?a=1&amp;b=2 </loc><lastmod>2026-12-11T19:59:09+03:00</lastmod>
                <image:loc>https://news.example/other</image:loc>
              </url><url><lastmod>unknown</lastmod><loc><![CDATA[https://news.example/2]]></loc></url>
            </urlset>
            """;
        using var http = new HttpClient(new MapHandler(new MemoryStream(Encoding.UTF8.GetBytes(xml))));
        var reader = new SitemapReader(http, NullLogger<SitemapReader>.Instance);

        var jobs = await reader.ReadAsync(Map, "BFM").ToArrayAsync();

        Assert.Equal(2, jobs.Length);
        Assert.Equal("https://news.example/1?a=1&b=2", jobs[0].Url);
        Assert.Equal("BFM", jobs[0].Source);
        Assert.Equal(Map, jobs[0].SitemapUrl);
        Assert.Equal(new DateTimeOffset(2026, 12, 11, 19, 59, 9, TimeSpan.FromHours(3)), jobs[0].LastModified);
        Assert.Equal("https://news.example/2", jobs[1].Url);
        Assert.Null(jobs[1].LastModified);
    }

    [Fact]
    public async Task ReadsPrefixedSitemapIndexAndClosesResponse()
    {
        const string xml = """
            <s:sitemapindex xmlns:s="http://www.sitemaps.org/schemas/sitemap/0.9">
              <s:sitemap><s:loc>https://news.example/a.xml</s:loc></s:sitemap>
              <s:sitemap><s:loc>file:///local.xml</s:loc></s:sitemap>
              <s:sitemap><s:loc>https://news.example/b.xml</s:loc></s:sitemap>
            </s:sitemapindex>
            """;
        using var body = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        using var http = new HttpClient(new MapHandler(body));
        var reader = new SitemapReader(http, NullLogger<SitemapReader>.Instance);

        var maps = await reader.ReadIndexAsync(Map).ToArrayAsync();

        Assert.Equal(["https://news.example/a.xml", "https://news.example/b.xml"], maps);
        Assert.False(body.CanRead);
    }

    [Theory]
    [InlineData("<!DOCTYPE urlset [<!ENTITY x 'test'>]><urlset><url><loc>&x;</loc></url></urlset>")]
    [InlineData("<urlset><url><loc>https://news.example/1</loc>")]
    public async Task RejectsUnsafeOrIncompleteEntriesWithoutStoppingTheCrawler(string xml)
    {
        using var body = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        using var http = new HttpClient(new MapHandler(body));
        var reader = new SitemapReader(http, NullLogger<SitemapReader>.Instance);
        Assert.Empty(await reader.ReadAsync(Map, "BFM").ToArrayAsync());
        Assert.False(body.CanRead);
    }

    [Fact]
    public async Task CancellationStopsBufferedReadsAndClosesResponse()
    {
        const string xml = "<urlset><url><loc>https://news.example/1</loc></url><url/></urlset>";
        using var body = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        using var http = new HttpClient(new MapHandler(body));
        using var cancellation = new CancellationTokenSource();
        var reader = new SitemapReader(http, NullLogger<SitemapReader>.Instance);
        await using var jobs = reader.ReadAsync(Map, "BFM").GetAsyncEnumerator(cancellation.Token);

        Assert.True(await jobs.MoveNextAsync());
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => jobs.MoveNextAsync().AsTask());
        Assert.False(body.CanRead);
    }

    private sealed class MapHandler(Stream body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) });
    }
}
