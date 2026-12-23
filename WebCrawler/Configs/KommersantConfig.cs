namespace WebCrawler.Configs;

public sealed record KommersantConfig : BaseConfig
{
    public const string Source = "Kommersant";
    public int ArchiveMonths { get; init; }
}
