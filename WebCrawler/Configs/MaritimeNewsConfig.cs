namespace WebCrawler.Configs;

public sealed record MaritimeNewsConfig : BaseConfig
{
    public const string Korabel = "Korabel";
    public const string PortNews = "PortNews";
    public int ArchiveMonths { get; init; }
}
