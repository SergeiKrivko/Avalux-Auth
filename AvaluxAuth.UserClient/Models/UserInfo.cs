namespace Avalux.Auth.UserClient.Models;

public class UserInfo
{
    public required Guid Id { get; init; }

    /// <summary>
    /// Пользователь вошёл как гость и его аккаунт ещё привязан к браузеру: ни одного аккаунта
    /// реального провайдера у него нет. После линковки пароля или OAuth-аккаунта флаг
    /// становится <c>false</c> навсегда.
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