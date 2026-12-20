using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace WebCrawler.Data.Entities.Configurations;

public class PageConfiguration : IEntityTypeConfiguration<Page>
{
    public void Configure(EntityTypeBuilder<Page> builder)
    {
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => x.Url).IsUnique();
        builder.HasIndex(x => x.RecoverAt).HasFilter("\"InQueue\" AND \"RecoverAt\" IS NOT NULL");
        builder.Property(x => x.RecoveryCount).HasDefaultValue(0);
        
        builder.Property(x => x.Url).IsRequired();
        builder.Property(x => x.SitemapUrl).IsRequired();
    }
}
