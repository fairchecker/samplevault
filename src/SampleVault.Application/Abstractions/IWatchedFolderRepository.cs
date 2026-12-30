using SampleVault.Domain.Entities;

namespace SampleVault.Application.Abstractions;

public interface IWatchedFolderRepository
{
    Task<IReadOnlyList<WatchedFolder>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WatchedFolder>> GetEnabledAsync(CancellationToken cancellationToken = default);
    Task<WatchedFolder?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<WatchedFolder?> GetByPathAsync(string normalizedPath, CancellationToken cancellationToken = default);
    Task AddAsync(WatchedFolder folder, CancellationToken cancellationToken = default);
    Task UpdateAsync(WatchedFolder folder, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}
