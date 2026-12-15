using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace SampleVault.Infrastructure.Persistence;

public sealed class SampleVaultDbContextFactory : IDesignTimeDbContextFactory<SampleVaultDbContext>
{
    public SampleVaultDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("SAMPLEVAULT_CONNECTION_STRING")
            ?? "Host=localhost;Port=5432;Database=samplevault;Username=samplevault;Password=samplevault";

        var optionsBuilder = new DbContextOptionsBuilder<SampleVaultDbContext>();
        optionsBuilder.UseNpgsql(connectionString, npgsql =>
            npgsql.MigrationsAssembly(typeof(SampleVaultDbContext).Assembly.FullName));

        return new SampleVaultDbContext(optionsBuilder.Options);
    }
}
