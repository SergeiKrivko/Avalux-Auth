using System.Collections.Concurrent;
using Avalux.Auth.UserClient.Models;

namespace Avalux.Auth.UserClient;

/// <summary>
/// Хранилище ожидающей авторизации в памяти процесса. Работает, пока жив экземпляр клиента,
/// и подходит для десктопных/консольных приложений и loopback-редиректа.
/// </summary>
public sealed class InMemoryPendingAuthorizationStore : IPendingAuthorizationStore
{
    private readonly ConcurrentDictionary<string, PendingAuthorization> _pending = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public bool IsSynchronous => true;

    /// <inheritdoc />
    public Task SaveAsync(PendingAuthorization pending, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pending);
        _pending[pending.ClientId] = pending;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<PendingAuthorization?> LoadAsync(string clientId, CancellationToken ct = default)
    {
        if (!_pending.TryGetValue(clientId, out var pending))
            return Task.FromResult<PendingAuthorization?>(null);
        if (!pending.IsExpired)
            return Task.FromResult<PendingAuthorization?>(pending);
        _pending.TryRemove(clientId, out _);
        return Task.FromResult<PendingAuthorization?>(null);
    }

    /// <inheritdoc />
    public Task ClearAsync(string clientId, CancellationToken ct = default)
    {
        _pending.TryRemove(clientId, out _);
        return Task.CompletedTask;
    }
}
