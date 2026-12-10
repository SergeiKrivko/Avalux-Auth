namespace Avalux.Auth.ApiClient.Models;

public class UserInfo
{
    public required Guid Id { get; init; }

    /// <summary>
    /// R-03: пользователь вошёл без авторизации и его аккаунт привязан к браузеру.
    /// Для быстрой проверки без списка аккаунтов есть <c>IAuthClient.IsAnonymousAsync</c>.
    /// </summary>
    public bool IsAnonymous { get; init; }

    public required AccountInfo[] Accounts { get; init; }
}

public class AccountInfo
{
    public required string Provider { get; init; }
    public required string Id { get; init; }
    public string? Name { get; init; }
    public string? Login { get; init; }
    public string? Email { get; init; }
    public string? AvatarUrl { get; init; }
}