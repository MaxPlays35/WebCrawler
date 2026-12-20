namespace WebCrawler.Crawlers;

public record JobData
{
    // Null for messages already in the transport before the outbox migration.
    public Guid? JobId { get; init; }
    public required string Url { get; init; }
    public required string SitemapUrl { get; init; }
    public required string Source { get; init; }
    public DateTimeOffset? LastModified { get; init; }
}
