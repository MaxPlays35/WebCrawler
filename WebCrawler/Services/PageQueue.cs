using MassTransit;
using Microsoft.EntityFrameworkCore;
using WebCrawler.Crawlers;
using WebCrawler.Data;

namespace WebCrawler.Services;

public sealed class PageQueue(IServiceScopeFactory scopes, ILogger<PageQueue> logger)
{
    private const int BatchSize = 100;
    private const int MaxRecoveries = 2;
    private static readonly Uri Destination = new("queue:tasks");

    public Task<int> EnqueueAsync(IEnumerable<JobData> jobs, CancellationToken token) =>
        EnqueueAsync(jobs.ToAsyncEnumerable(), token);

    public async Task<int> EnqueueAsync(IAsyncEnumerable<JobData> jobs, CancellationToken token)
    {
        var count = 0;
        await foreach (var batch in jobs.Chunk(BatchSize).WithCancellation(token))
        {
            var pending = new Dictionary<string, JobData>(StringComparer.Ordinal);
            foreach (var job in batch)
            {
                if (!UrlNormalizer.TryNormalize(job.Url, out var url))
                {
                    logger.LogWarning("Skipping an invalid article URL in {Sitemap}", job.SitemapUrl);
                    continue;
                }
                pending.TryAdd(url, job with { Url = url, JobId = Guid.NewGuid() });
            }
            if (pending.Count == 0)
                continue;

            // The scoped send provider and DbContext must share the same MassTransit bus outbox.
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<CrawlerPostgresContext>();
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            var urls = pending.Values.Select(job => job.Url).ToArray();
            var sources = pending.Values.Select(job => job.Source).ToArray();
            var sitemaps = pending.Values.Select(job => job.SitemapUrl).ToArray();
            var jobIds = pending.Values.Select(job => job.JobId!.Value).ToArray();

            // Lock conflicting URLs in the same order on every replica.
            var inserted = await db.Database.SqlQuery<string>($"""
                INSERT INTO "Pages" ("Id", "Url", "Source", "SitemapUrl", "InQueue", "JobId")
                SELECT gen_random_uuid(), url, source, sitemap, TRUE, job_id
                FROM unnest({urls}, {sources}, {sitemaps}, {jobIds}) AS input(url, source, sitemap, job_id)
                ORDER BY url
                ON CONFLICT ("Url") DO NOTHING
                RETURNING "Url"
                """).ToListAsync(token);

            if (inserted.Count > 0)
            {
                var sender = scope.ServiceProvider.GetRequiredService<ISendEndpointProvider>();
                var endpoint = await sender.GetSendEndpoint(Destination);
                foreach (var url in inserted)
                    await endpoint.Send(pending[url], token);

                await db.SaveChangesAsync(token);
            }
            await transaction.CommitAsync(token);
            count += inserted.Count;
        }
        return count;
    }

    public async Task<int> RecoverAsync(CancellationToken token)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CrawlerPostgresContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var expired = await db.Pages.FromSql($"""
            SELECT * FROM "Pages"
            WHERE "InQueue" AND "RecoverAt" <= now()
            ORDER BY "RecoverAt" LIMIT {BatchSize}
            FOR UPDATE SKIP LOCKED
            """).ToListAsync(token);

        if (expired.Count > 0)
        {
            var sender = scope.ServiceProvider.GetRequiredService<ISendEndpointProvider>();
            var endpoint = await sender.GetSendEndpoint(Destination);
            foreach (var page in expired)
            {
                page.RecoverAt = null;
                if (page.RecoveryCount >= MaxRecoveries)
                {
                    page.InQueue = false;
                    logger.LogError("Recovery limit reached for page {PageId}, job {JobId}", page.Id, page.JobId);
                    continue;
                }

                page.RecoveryCount++;
                page.JobId = Guid.NewGuid();
                await endpoint.Send(new JobData
                {
                    JobId = page.JobId,
                    Source = page.Source,
                    Url = page.Url,
                    SitemapUrl = page.SitemapUrl
                }, token);
            }
            await db.SaveChangesAsync(token);
        }
        await transaction.CommitAsync(token);
        return expired.Count;
    }
}
