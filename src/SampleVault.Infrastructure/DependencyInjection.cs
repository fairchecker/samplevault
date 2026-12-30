using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using SampleVault.Application.Abstractions;
using SampleVault.Application.Options;
using SampleVault.Application.Services;
using SampleVault.Infrastructure.Audio;
using SampleVault.Infrastructure.Audio.Dsp;
using SampleVault.Infrastructure.Compression;
using SampleVault.Infrastructure.Persistence;
using SampleVault.Infrastructure.Workers;

namespace SampleVault.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddSampleVaultInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<CompressionOptions>(configuration.GetSection(CompressionOptions.SectionName));
        services.Configure<AudioProcessingOptions>(configuration.GetSection(AudioProcessingOptions.SectionName));
        services.Configure<FolderScannerOptions>(configuration.GetSection(FolderScannerOptions.SectionName));

        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? "Host=localhost;Port=5432;Database=samplevault;Username=samplevault;Password=samplevault";

        var dataSourceBuilder = new NpgsqlDataSourceBuilder(connectionString);
        var dataSource = dataSourceBuilder.Build();
        services.AddSingleton(dataSource);

        services.AddDbContext<SampleVaultDbContext>(options =>
            options.UseNpgsql(dataSource, npgsql =>
            {
                npgsql.MigrationsAssembly(typeof(SampleVaultDbContext).Assembly.FullName);
                npgsql.EnableRetryOnFailure(maxRetryCount: 3);
            }));

        // Compression codecs (LZ4 default + Zstd switchable in config)
        services.AddSingleton<ISampleCompressor, Lz4SampleCompressor>();
        services.AddSingleton<ISampleCompressor, ZstdSampleCompressor>();
        services.AddSingleton<ISampleCompressor, NoOpSampleCompressor>();
        services.AddSingleton<ICompressionService, CompressionService>();

        // Audio decoding & DSP pipeline
        services.AddSingleton<WaveAudioDecoder>();
        services.AddSingleton<FfmpegAudioDecoder>();
        services.AddSingleton<IAudioDecoder, CompositeAudioDecoder>();
        services.AddSingleton<IWaveformGenerator, WaveformGenerator>();
        services.AddSingleton<IBpmDetector, BpmDetector>();
        services.AddSingleton<IKeyDetector, KeyDetector>();
        services.AddSingleton<IAudioAnalysisPipeline, AudioAnalysisPipeline>();

        // Repositories & persistent SKIP LOCKED queue
        services.AddSingleton<IProcessingQueue, PostgresProcessingQueue>();
        services.AddScoped<ISampleRepository, SampleRepository>();
        services.AddScoped<IWatchedFolderRepository, WatchedFolderRepository>();

        // Application services
        services.AddScoped<ISampleIngestionService, SampleIngestionService>();
        services.AddScoped<ISampleDownloadService, SampleDownloadService>();
        services.AddScoped<IFolderScannerService, FolderScannerService>();

        // Parallel background processing & folder scanning workers
        services.AddHostedService<SampleProcessingWorker>();
        services.AddHostedService<FolderScannerWorker>();

        // PostgreSQL readiness health check
        services.AddHealthChecks()
            .AddCheck<PostgresHealthCheck>("postgresql", HealthStatus.Unhealthy, tags: ["ready"]);

        return services;
    }

    private sealed class PostgresHealthCheck(NpgsqlDataSource dataSource) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default)
        {
            try
            {
                await using var conn = await dataSource.OpenConnectionAsync(cancellationToken);
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT 1";
                await cmd.ExecuteScalarAsync(cancellationToken);
                return HealthCheckResult.Healthy("PostgreSQL connection is healthy.");
            }
            catch (Exception ex)
            {
                return HealthCheckResult.Unhealthy("PostgreSQL connection failed.", ex);
            }
        }
    }
}
