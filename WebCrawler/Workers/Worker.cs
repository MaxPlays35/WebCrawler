using System.Security.Cryptography;
using System.Text;
using AngleSharp;
using AngleSharp.Dom;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WebCrawler.Configs;
using WebCrawler.Crawlers;
using WebCrawler.Data;
using WebCrawler.Data.Entities;

namespace WebCrawler.Workers;

public class Worker : IConsumer<JobData>
{
    private readonly IOptions<BFMConfig> _bmfOptions;
    private readonly IBrowsingContext _browsingContext;
    private readonly ILogger<Worker> _logger;
    private readonly CrawlerMongoContext _mongoContext;
    private readonly CrawlerPostgresContext _postgresContext;
    private readonly IOptions<VedomostiConfig> _vedomostiOptions;
    private readonly IOptions<KommersantConfig> _kommersantOptions;
    private readonly IOptionsMonitor<MaritimeNewsConfig> _maritimeOptions;

    public Worker(CrawlerPostgresContext postgresContext, CrawlerMongoContext mongoContext,
        IBrowsingContext browsingContext, ILogger<Worker> logger, IOptions<BFMConfig> bmfOptions,
        IOptions<VedomostiConfig> vedomostiOptions, IOptions<KommersantConfig> kommersantOptions,
        IOptionsMonitor<MaritimeNewsConfig> maritimeOptions)
    {
        _postgresContext = postgresContext;
        _mongoContext = mongoContext;
        _browsingContext = browsingContext;
        _logger = logger;
        _bmfOptions = bmfOptions;
        _vedomostiOptions = vedomostiOptions;
        _kommersantOptions = kommersantOptions;
        _maritimeOptions = maritimeOptions;
    }

    public async Task Consume(ConsumeContext<JobData> context)
    {
        var token = context.CancellationToken;
        var job = context.Message;
        var url = job.Url;
        var source = job.Source;

        // Start the recovery clock on delivery, not while waiting in a long queue.
        // This commits independently so a failed handler or killed pod leaves a deadline.
        var active = await _postgresContext.Pages
            .Where(p => p.Url == url && p.InQueue && p.JobId == job.JobId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(p => p.RecoverAt, p => DateTime.UtcNow.AddMinutes(15)), token);
        if (active == 0)
        {
            _logger.LogInformation("Skipping inactive job {JobId} for {Url}", job.JobId, url);
            return;
        }

        using var page = await _browsingContext.OpenAsync(url, token);

        var header = string.Empty;
        var about = string.Empty;
        var content = string.Empty;

        if (source == "BFM")
        {
            header = page.QuerySelector("#og_title")?.GetAttribute("content") ?? "";
            about = page.QuerySelector("#og_description")?.GetAttribute("content") ?? "";
            var article = page.QuerySelector(".current-article")
                ?? throw new InvalidOperationException("BFM article body was not found.");
            var body = ((IElement)article.Clone())
                .RemoveElements()
                .RemoveElements(BfmArticleParser.ExcludedSelectors);
            var ps = body
                .QuerySelectorAll("p")
                .Select(p => p.TextContent).ToList();

            content = string.Join(" ", ps);
        }
        else if (source == "Vedomosti")
        {
            var temp = page.QuerySelector(".article__body")
                ?? throw new InvalidOperationException("Vedomosti article body was not found.");

            header = temp.QuerySelector(".article-headline__title")?.TextContent ?? "";

            var article = temp.QuerySelector(".article-boxes-list.article__boxes")
                ?? throw new InvalidOperationException("Vedomosti article content was not found.");
            var body = ((IElement)article.Clone()).RemoveElements();
            var ps = body
                .QuerySelectorAll(".box-paragraph")
                .Select(p => p.TextContent).ToList();

            content = string.Join(" ", ps);
        }
        else if (source == KommersantConfig.Source)
        {
            (header, about, content) = KommersantArticleParser.Parse(page);
        }
        else if (source is MaritimeNewsConfig.Korabel or MaritimeNewsConfig.PortNews)
        {
            (header, about, content) = MaritimeArticleParser.Parse(page);
        }

        // A redelivery or recovery may have won while the HTTP request was in flight.
        // Serialize only the writes, keeping network fetches outside the SQL transaction.
        await using var postgresTransaction = await _postgresContext.Database.BeginTransactionAsync(token);
        var item = await _postgresContext.Pages
            .FromSql($"""SELECT * FROM "Pages" WHERE "Url" = {url} FOR UPDATE""")
            .SingleAsync(token);
        if (!item.InQueue || item.JobId != job.JobId)
            return;

        var entity = await _mongoContext.ParsedPages.SingleOrDefaultAsync(x => x.Url == url, token);
        var hash = Convert.ToHexString(SHA512.HashData(Encoding.UTF8.GetBytes(header + about + content)));
        if (entity == null)
        {
            entity = new ParsedPage { Id = item.Id, Url = url, Source = source };
            _mongoContext.ParsedPages.Add(entity);
        }

        if (hash != entity.ContentHash)
        {
            entity.Header = header;
            entity.About = about;
            entity.Content = content;
            entity.ContentHash = hash;
            entity.RawHtml = page.ToHtml();
            entity.CrawledAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            await _mongoContext.SaveChangesAsync(token);
        }

        item.InQueue = false;
        item.RecoverAt = null;
        item.CrawledAt = DateTime.UtcNow;
        await _postgresContext.SaveChangesAsync(token);
        await postgresTransaction.CommitAsync(token);

        var delay = TimeSpan.FromMilliseconds(source switch
        {
            "BFM" => _bmfOptions.Value.CrawlingDelayMs,
            KommersantConfig.Source => _kommersantOptions.Value.CrawlingDelayMs,
            MaritimeNewsConfig.Korabel or MaritimeNewsConfig.PortNews => _maritimeOptions.Get(source).CrawlingDelayMs,
            _ => _vedomostiOptions.Value.CrawlingDelayMs
        });

        await Task.Delay(delay, token);
    }
}
