using MassTransit;
using Microsoft.EntityFrameworkCore;
using WebCrawler.Crawlers;
using WebCrawler.Data;

namespace WebCrawler.Workers;

// Dependency resolution or the first SQL statement can fail before Worker sets its deadline.
public sealed class JobFaultConsumer(CrawlerPostgresContext db) : IConsumer<Fault<JobData>>
{
    public async Task Consume(ConsumeContext<Fault<JobData>> context)
    {
        var job = context.Message.Message;
        await db.Pages
            .Where(p => p.Url == job.Url && p.InQueue && p.JobId == job.JobId && p.RecoverAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.RecoverAt, p => DateTime.UtcNow),
                context.CancellationToken);
    }
}
