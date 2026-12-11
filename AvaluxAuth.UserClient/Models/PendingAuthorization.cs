using System.Text.Json.Serialization;

namespace Avalux.Auth.UserClient.Models;

/// <summary>
/// Запрос авторизации, который ожидает возврата пользователя от провайдера.
/// Содержит PKCE verifier, поэтому его нельзя писать в URL, логи или отправлять на сервер.
/// </summary>
public sealed class PendingAuthorization
{
    /// <summary>
    /// Сколько запрос может ждать редиректа. Код авторизации на сервере живёт 10 минут,
    /// а verifier должен пережить только переход на страницу провайдера и обратно.
    /// </summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);

    /// <summary>Идентификатор приложения, для которого начата авторизация.</summary>
    public string ClientId { get; init; } = "";

    /// <summary>Строковый идентификатор провайдера (например, <c>google</c>).</summary>
    public string Provider { get; init; } = "";

    /// <summary>Значение параметра <c>state</c>, сгенерированное для этого запроса.</summary>
    public string State { get; init; } = "";

    /// <summary>PKCE verifier (RFC 7636); на сервер уходит только его SHA-256.</summary>
    public string CodeVerifier { get; init; } = "";

    /// <summary>Адрес возврата, на который провайдер перенаправит пользователя.</summary>
    public string RedirectUrl { get; init; } = "";

    /// <summary>Признак того, что это привязка нового аккаунта, а не вход.</summary>
    public bool IsLink { get; init; }

    /// <summary>Время создания запроса (UTC).</summary>
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>True, если запрос устарел и его нельзя использовать.</summary>
    [JsonIgnore]
    public bool IsExpired => DateTimeOffset.UtcNow - CreatedAt > Lifetime;
}
