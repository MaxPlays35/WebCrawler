using AngleSharp;
using AngleSharp.Io;
using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MongoDB.Bson;
using MongoDB.Driver;
using Npgsql;
using WebCrawler.Crawlers;
using WebCrawler.Data;
using WebCrawler.Services;
using Xunit;

namespace WebCrawler.Tests;

public sealed class QueueTests : IAsyncLifetime
{
    private readonly string _name = $"crawler_test_{Guid.NewGuid():N}";
    private IHost _host = null!;
    private CrawlerPostgresContext _db = null!;
    private PageQueue _queue = null!;
    private MongoClient? _mongo;

    private static JobData Job(string path) => new()
    {
        Url = $"https://news.example/{path}",
        SitemapUrl = "https://news.example/sitemap.xml",
        Source = "BFM"
    };

    public Task InitializeAsync()
    {
        var pg = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("CRAWLER_TEST_POSTGRES"))
        {
            Database = _name
        };
        var mongo = Environment.GetEnvironmentVariable("CRAWLER_TEST_MONGO");
        if (!string.IsNullOrEmpty(mongo))
            _mongo = new MongoClient(mongo);

        _host = new HostBuilder().ConfigureServices(services =>
        {
            services.AddCrawlerQueue(pg.ConnectionString, 2);
            if (_mongo != null)
                services.AddDbContextFactory<CrawlerMongoContext>(o => o.UseMongoDB(_mongo, _name));
            services.AddTransient<IBrowsingContext>(_ =>
                BrowsingContext.New(Configuration.Default.With(new ArticleRequester()).WithDefaultLoader()));
        }).Build();

        _queue = _host.Services.GetRequiredService<PageQueue>();
        _db = _host.Services.GetRequiredService<IDbContextFactory<CrawlerPostgresContext>>().CreateDbContext();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _db.Database.EnsureDeletedAsync();
        await _db.DisposeAsync();
        _host.Dispose();
        if (_mongo != null)
        {
            await _mongo.DropDatabaseAsync(_name);
            _mongo.Dispose();
        }
    }

    [DatabaseFact]
    public async Task UpgradeArchivesDuplicatesAndKeepsLatestSuccessfulCrawl()
    {
        await _db.Database.GetService<IMigrator>().MigrateAsync("20261001172232_Initial");
        await _db.Database.ExecuteSqlRawAsync("""
            INSERT INTO "Pages" VALUES
                (gen_random_uuid(),'a','BFM','s',true,NULL),
                (gen_random_uuid(),'a','BFM','s',false,'2025-01-02 00:00:00+00'),
                (gen_random_uuid(),'a','BFM','s',false,'2025-01-01 00:00:00+00'),
                (gen_random_uuid(),'b','BFM','s',true,NULL)
            """);
        await _db.Database.MigrateAsync();
        Assert.Equal(2, await _db.Pages.CountAsync());
        Assert.Equal(2, await _db.Database.SqlQueryRaw<int>(
            """SELECT count(*)::int AS "Value" FROM "PageDuplicates" """).SingleAsync());
        Assert.Equal(2, (await _db.Pages.SingleAsync(p => p.Url == "a")).CrawledAt!.Value.Day);
        Assert.NotNull((await _db.Pages.SingleAsync(p => p.Url == "b")).RecoverAt);
    }

    [DatabaseFact]
    public async Task ConcurrentDiscoveryWritesOnePageAndOutboxMessagePerNormalizedUrl()
    {
        await _db.Database.MigrateAsync();
        var jobs = Enumerable.Range(1, 150).Select(i => Job($"{i}"))
            .Append(Job("1#fragment")).Append(Job("invalid") with { Url = "not a URL" }).ToArray();
        var counts = await Task.WhenAll(Enumerable.Range(0, 4)
            .Select(i => _queue.EnqueueAsync(i % 2 == 0 ? jobs : jobs.Reverse(), default)));
        Assert.Equal(150, counts.Sum());
        Assert.Equal(150, await _db.Pages.CountAsync(p => p.InQueue && p.RecoverAt == null));
        Assert.Equal(150, await _db.Set<OutboxMessage>().CountAsync());
    }

    [DatabaseFact]
    public async Task OutboxFailureRollsBackNewPages()
    {
        await _db.Database.MigrateAsync();
        await _db.Database.ExecuteSqlRawAsync("""ALTER TABLE "OutboxMessage" ADD CHECK (false)""");
        await Assert.ThrowsAsync<DbUpdateException>(() => _queue.EnqueueAsync([Job("a")], default));
        Assert.Empty(await _db.Pages.ToListAsync());
    }

    [DatabaseFact(mongo: true)]
    public async Task MongoArchivesOlderHtmlAndRejectsFutureDuplicates()
    {
        var database = _mongo!.GetDatabase(_name);
        var pages = database.GetCollection<BsonDocument>("ParsedPages");
        await pages.InsertManyAsync([
            new BsonDocument { { "Url", "a" }, { "CrawledAt", 1 }, { "RawHtml", "old" } },
            new BsonDocument { { "Url", "a" }, { "CrawledAt", 2 }, { "RawHtml", "new" } }
        ]);
        await MongoIndexes.EnsureAsync(database);
        await MongoIndexes.EnsureAsync(database);
        Assert.Equal("new", (await pages.Find(FilterDefinition<BsonDocument>.Empty).SingleAsync())["RawHtml"].AsString);
        var archive = database.GetCollection<BsonDocument>("ParsedPageDuplicates");
        Assert.Equal("old", (await archive.Find(FilterDefinition<BsonDocument>.Empty).SingleAsync())["RawHtml"].AsString);
        var ex = await Assert.ThrowsAsync<MongoWriteException>(() => pages.InsertOneAsync(new BsonDocument("Url", "a")));
        Assert.Equal(11000, ex.WriteError.Code);
    }

    [DatabaseFact(mongo: true)]
    public async Task TransportDeliversCommittedJobAndWorkerCompletesIt()
    {
        await _db.Database.MigrateAsync();
        await MongoIndexes.EnsureAsync(_mongo!.GetDatabase(_name));
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var token = limit.Token;
        await _host.StartAsync(token);
        try
        {
            await _queue.EnqueueAsync([Job("a")], token);
            while (await _db.Pages.AnyAsync(p => p.InQueue, token))
                await Task.Delay(100, token);
            var page = await _db.Pages.SingleAsync(token);
            Assert.NotNull(page.CrawledAt);
            Assert.Null(page.RecoverAt);
            var factory = _host.Services.GetRequiredService<IDbContextFactory<CrawlerMongoContext>>();
            await using var db = factory.CreateDbContext();
            var parsed = await db.ParsedPages.SingleAsync(token);
            Assert.Equal(page.Id, parsed.Id);
            Assert.Equal("Example", parsed.Content);
        }
        finally
        {
            await _host.StopAsync(TimeSpan.FromSeconds(10));
        }
    }

    private sealed class ArticleRequester : BaseRequester
    {
        public override bool SupportsProtocol(string protocol) => protocol == "https";

        protected override Task<IResponse?> PerformRequestAsync(Request request, CancellationToken token) =>
            Task.FromResult<IResponse?>(VirtualResponse.Create(response => response
                .Address(request.Address)
                .Content("<div class='current-article'><p>Example</p></div>")));
    }
}

public sealed class DatabaseFactAttribute : FactAttribute
{
    public DatabaseFactAttribute(bool mongo = false)
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CRAWLER_TEST_POSTGRES")) ||
            mongo && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CRAWLER_TEST_MONGO")))
            Skip = "Set CRAWLER_TEST_POSTGRES and, for MongoDB tests, CRAWLER_TEST_MONGO to isolated test servers.";
    }
}
