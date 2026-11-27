using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Tessra.Api.Data;

public sealed class TessraDbContext(DbContextOptions<TessraDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Blob> Blobs => Set<Blob>();
    public DbSet<StoredFile> Files => Set<StoredFile>();
    public DbSet<Share> Shares => Set<Share>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Blob>(b =>
        {
            b.HasIndex(x => new { x.ProviderId, x.ObjectKey }).IsUnique();
            b.Property(x => x.State).HasConversion<string>();
        });

        model.Entity<StoredFile>(f =>
        {
            f.ToTable("Files");
            f.HasOne<User>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
            f.HasOne(x => x.Blob).WithMany().HasForeignKey(x => x.BlobId).OnDelete(DeleteBehavior.Restrict);
            f.HasIndex(x => new { x.OwnerId, x.State, x.CreatedAt });
            f.HasIndex(x => x.DeletionTokenHash).IsUnique();
            f.Property(x => x.State).HasConversion<string>();
            f.Property(x => x.Revision).IsConcurrencyToken();
        });

        model.Entity<Share>(s =>
        {
            s.HasOne(x => x.File).WithMany(x => x.Shares).HasForeignKey(x => x.FileId).OnDelete(DeleteBehavior.Restrict);
            s.HasIndex(x => x.TokenHash).IsUnique();
        });

        model.Entity<OutboxEvent>(o => o.HasIndex(x => x.DispatchedAt));
    }

    /// <summary>All timestamps are UTC; SQLite loses DateTimeKind, so restore it on read.</summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder configuration)
    {
        configuration.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configuration.Properties<DateTime?>().HaveConversion<UtcDateTimeConverter>();
    }

    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        v => v.ToUniversalTime(),
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
}
