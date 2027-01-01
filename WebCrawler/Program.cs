using System.Net;
using AngleSharp;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using MongoDB.Driver;
using Scalar.AspNetCore;
using WebCrawler.Configs;
using WebCrawler.Crawlers;
using WebCrawler.Data;
using WebCrawler.Endpoints;
using WebCrawler.Services;

var builder = WebApplication.CreateBuilder(args);

// Keep the default provider order so Kubernetes environment variables override JSON.
var configuration = builder.Configuration;
var config = Configuration.Default.WithDefaultLoader();

builder.Services.Configure<BFMConfig>(configuration.GetRequiredSection("BFM"));
builder.Services.Configure<VedomostiConfig>(configuration.GetRequiredSection("Vedomosti"));
builder.Services.Configure<KommersantConfig>(configuration.GetRequiredSection(KommersantConfig.Source));

builder.Services.AddTransient<IBrowsingContext>(_ => BrowsingContext.New(config));
builder.Services.AddHttpClient<SitemapReader>()
    .UseSocketsHttpHandler((handler, _) =>
    {
        handler.AutomaticDecompression = DecompressionMethods.All;
        handler.PooledConnectionLifetime = TimeSpan.FromMinutes(5);
    });

builder.Services.AddLogging();
builder.Services.AddCrawlerQueue(
    configuration.GetConnectionString("postgres")
        ?? throw new InvalidOperationException("Missing postgres connection string."),
    configuration.GetValue<int>("WorkerCount", 5));
var mongoClient = new MongoClient(configuration.GetConnectionString("mongo")
                                  ?? throw new InvalidOperationException("Missing mongo connection string."));
builder.Services.AddSingleton<IMongoClient>(mongoClient);
builder.Services.AddDbContextFactory<CrawlerMongoContext>(options =>
    options.UseMongoDB(mongoClient, "crawler"));

builder.Services.AddSingleton<DocumentStatisticsService>();

builder.Services.AddHealthChecks();
builder.Services.AddHostedService<QueueRecoveryService>();
builder.Services.AddHostedService<Bfm>();
builder.Services.AddHostedService<Vedomosti>();
builder.Services.AddHostedService<Kommersant>();
foreach (var source in new[] { MaritimeNewsSource.Korabel, MaritimeNewsSource.PortNews })
{
    builder.Services.Configure<MaritimeNewsConfig>(source.Name, configuration.GetRequiredSection(source.Name));
    builder.Services.AddSingleton<IHostedService>(services =>
        ActivatorUtilities.CreateInstance<MaritimeNewsCrawler>(services, source));
}
builder.Services.AddOpenApi();

await using var app = builder.Build();

if (args.Contains("--migrate"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<CrawlerPostgresContext>();
    await db.Database.MigrateAsync();
    await MongoIndexes.EnsureAsync(mongoClient.GetDatabase("crawler"));
    return;
}

app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready");
app.MapStatisticsEndpoints();
app.MapPageEndpoints();

app.MapOpenApi();
app.MapScalarApiReference();

await app.RunAsync();
