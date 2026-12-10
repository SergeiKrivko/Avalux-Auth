namespace Avalux.Auth.ApiClient.Models;

/// <summary>
/// Ответ сервисного API на быструю проверку анонимного пользователя.
/// </summary>
public class AnonymousStatus
{
    public bool IsAnonymous { get; init; }
}
