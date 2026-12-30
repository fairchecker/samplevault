using Microsoft.EntityFrameworkCore;
using SampleVault.Domain.Entities;

namespace SampleVault.Infrastructure.Persistence;

public sealed class SampleVaultDbContext(DbContextOptions<SampleVaultDbContext> options) : DbContext(options)
{
    public DbSet<Sample> Samples => Set<Sample>();
    public DbSet<SampleBlob> SampleBlobs => Set<SampleBlob>();
    public DbSet<SampleWaveform> SampleWaveforms => Set<SampleWaveform>();
    public DbSet<SampleProcessingJob> ProcessingJobs => Set<SampleProcessingJob>();
    public DbSet<WatchedFolder> WatchedFolders => Set<WatchedFolder>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(SampleVaultDbContext).Assembly);
    }
}
