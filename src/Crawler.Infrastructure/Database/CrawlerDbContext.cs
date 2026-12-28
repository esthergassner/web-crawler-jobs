using Crawler.Domain;
using Microsoft.EntityFrameworkCore;

namespace Crawler.Infrastructure.Database;

public class CrawlerDbContext(DbContextOptions<CrawlerDbContext> options) : DbContext(options)
{
    public DbSet<CrawlJob> Jobs => Set<CrawlJob>();
    public DbSet<CrawledPage> Pages => Set<CrawledPage>();
    public DbSet<PageEdge> Edges => Set<PageEdge>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CrawlJob>(job =>
        {
            job.Property(j => j.Id).ValueGeneratedNever();
            job.Property(j => j.Url).HasMaxLength(UrlRules.MaxLength);
            job.Property(j => j.Status).HasConversion<string>().HasMaxLength(20);

            // History lists the newest jobs first. Id settles ties so pages of results never overlap.
            job.HasIndex(j => new { j.CreatedAt, j.Id }).IsDescending();
        });

        modelBuilder.Entity<OutboxMessage>(message =>
        {
            message.HasKey(m => m.MessageId);
            message.Property(m => m.MessageId).ValueGeneratedNever();
            message.HasOne<CrawlJob>().WithMany().HasForeignKey(m => m.JobId);
        });

        modelBuilder.Entity<CrawledPage>(page =>
        {
            page.Property(p => p.Url).HasMaxLength(UrlRules.MaxLength);
            page.Property(p => p.RedirectedToUrl).HasMaxLength(UrlRules.MaxLength);
            page.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);

            // Stops a repeated message from saving a page twice. Also used to load a job's pages.
            page.HasIndex(p => new { p.JobId, p.Url }).IsUnique();

            page.HasOne<CrawlJob>().WithMany().HasForeignKey(p => p.JobId);
            page.HasOne<CrawledPage>().WithMany().HasForeignKey(p => p.ParentPageId);
        });

        modelBuilder.Entity<PageEdge>(edge =>
        {
            // The key itself stops the same link from being saved twice for a page.
            edge.HasKey(e => new { e.PageId, e.TargetUrl });
            edge.Property(e => e.TargetUrl).HasMaxLength(UrlRules.MaxLength);
            edge.HasOne<CrawledPage>().WithMany(p => p.Edges).HasForeignKey(e => e.PageId);
        });
    }
}
