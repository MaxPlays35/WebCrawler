using MassTransit;
using Microsoft.EntityFrameworkCore;
using WebCrawler.Data;
using WebCrawler.Workers;

namespace WebCrawler.Services;

public static class QueueRegistration
{
    public static void AddCrawlerQueue(this IServiceCollection services, string postgres, int workerCount)
    {
        services.AddDbContextFactory<CrawlerPostgresContext>(options => options.UseNpgsql(postgres));
        services.AddSingleton<PageQueue>();
        services.Configure<SqlTransportOptions>(options => options.ConnectionString = postgres);
        services.AddPostgresMigrationHostedService();

        services.AddMassTransit(options =>
        {
            options.AddEntityFrameworkOutbox<CrawlerPostgresContext>(outbox =>
            {
                outbox.UsePostgres();
                outbox.UseBusOutbox();
            });

            options.AddConsumer<Worker>(cfg => cfg.ConcurrentMessageLimit = workerCount)
                .Endpoint(endpoint => endpoint.Name = "tasks");
            options.AddConsumer<JobFaultConsumer>().Endpoint(endpoint => endpoint.Name = "crawl-faults");
            options.AddSqlMessageScheduler();
            options.UsingPostgres((context, cfg) =>
            {
                cfg.UseSqlMessageScheduler();
                cfg.UseMessageRetry(r => r.Exponential(3, TimeSpan.FromSeconds(1),
                    TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(1)));
                cfg.ConfigureEndpoints(context);
            });
        });

        services.Configure<MassTransitHostOptions>(options => options.WaitUntilStarted = true);
    }
}
