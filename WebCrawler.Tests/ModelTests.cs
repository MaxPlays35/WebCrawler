using Microsoft.EntityFrameworkCore;
using WebCrawler.Crawlers;
using WebCrawler.Data;
using WebCrawler.Data.Entities;
using Xunit;

namespace WebCrawler.Tests;

public class ModelTests
{
    [Fact]
    public void UrlIdentityIsConsistentAcrossBothDatabaseModels()
    {
        using var postgres = new CrawlerPostgresContext(new DbContextOptionsBuilder<CrawlerPostgresContext>()
            .UseNpgsql("Host=localhost;Database=offline").Options);
        using var mongo = new CrawlerMongoContext(new DbContextOptionsBuilder<CrawlerMongoContext>()
            .UseMongoDB("mongodb://localhost", "offline").Options);
        Assert.False(postgres.Database.HasPendingModelChanges());
        Assert.Contains(postgres.Model.FindEntityType(typeof(Page))!.GetIndexes(),
            index => index.IsUnique && index.Properties.Single().Name == nameof(Page.Url));
        Assert.Contains(mongo.Model.FindEntityType(typeof(ParsedPage))!.GetIndexes(),
            index => index.IsUnique && index.Properties.Single().Name == nameof(ParsedPage.Url));
    }

    [Fact]
    public void NormalizationPreservesQueriesAndDropsFragments()
    {
        Assert.Equal("https://news.example/story?id=12",
            UrlNormalizer.Normalize(" HTTPS://NEWS.example:443/story?id=12#comments "));
        Assert.False(UrlNormalizer.TryNormalize("invalid", out _));
    }
}
