using Microsoft.EntityFrameworkCore;
using SampleVault.Application.Abstractions;
using SampleVault.Domain.Entities;

namespace SampleVault.Infrastructure.Persistence;

public sealed class WatchedFolderRepository(SampleVaultDbContext dbContext) : IWatchedFolderRepository
{
    public async Task<IReadOnlyList<WatchedFolder>> GetAllAsync(CancellationToken cancellationToken = default) =>
        await dbContext.WatchedFolders
            .AsNoTracking()
            .OrderBy(f => f.Name)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<WatchedFolder>> GetEnabledAsync(CancellationToken cancellationToken = default) =>
        await dbContext.WatchedFolders
            .AsNoTracking()
            .Where(f => f.IsEnabled)
            .OrderBy(f => f.Name)
            .ToListAsync(cancellationToken);

    public Task<WatchedFolder?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.WatchedFolders
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == id, cancellationToken);

    public Task<WatchedFolder?> GetByPathAsync(string normalizedPath, CancellationToken cancellationToken = default) =>
        dbContext.WatchedFolders
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.Path == normalizedPath, cancellationToken);

    public async Task AddAsync(WatchedFolder folder, CancellationToken cancellationToken = default)
    {
        dbContext.WatchedFolders.Add(folder);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(WatchedFolder folder, CancellationToken cancellationToken = default)
    {
        dbContext.WatchedFolders.Update(folder);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var deleted = await dbContext.WatchedFolders
            .Where(f => f.Id == id)
            .ExecuteDeleteAsync(cancellationToken);

        return deleted > 0;
    }
}
