using Avalux.Auth.UserClient.Models;

namespace Avalux.Auth.UserClient;

/// <summary>
/// Хранит ожидающий авторизации запрос (PKCE verifier, <c>state</c> и <c>redirect_uri</c>)
/// между вызовом <c>GetAuthorizationUrl</c>/<c>GetLinkUrl</c> и <c>GetTokenAsync</c>.
/// </summary>
/// <remarks>
/// По умолчанию <see cref="AuthClient" /> использует <see cref="InMemoryPendingAuthorizationStore" />:
/// этого достаточно десктопным приложениям, которые обменивают код в том же процессе.
/// В браузере (Blazor WebAssembly, Blazor Server) переход на страницу провайдера — это полная
/// перезагрузка приложения, поэтому экземпляр <see cref="AuthClient" /> создаётся заново и
/// verifier из памяти теряется. Для таких приложений используйте
/// <see cref="BrowserPendingAuthorizationStore" /> (sessionStorage/localStorage).
/// </remarks>
public interface IPendingAuthorizationStore
{
    /// <summary>
    /// True, если хранилище умеет сохранять синхронно, и можно вызывать синхронный
    /// <c>GetAuthorizationUrl</c>. Для асинхронных хранилищ используйте
    /// <c>GetAuthorizationUrlAsync</c>.
    /// </summary>
    public bool IsSynchronous => false;

    /// <summary>Сохраняет (или заменяет) ожидающий запрос для приложения <see cref="PendingAuthorization.ClientId" />.</summary>
    public Task SaveAsync(PendingAuthorization pending, CancellationToken ct = default);

    /// <summary>Возвращает ожидающий запрос приложения или <c>null</c>, если его нет либо он устарел.</summary>
    public Task<PendingAuthorization?> LoadAsync(string clientId, CancellationToken ct = default);

    /// <summary>Удаляет ожидающий запрос приложения.</summary>
    public Task ClearAsync(string clientId, CancellationToken ct = default);
}
