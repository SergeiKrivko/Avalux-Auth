using AvaluxAuth.Models;

namespace AvaluxAuth.Api.Schemas;

public class UserInfoResponseSchema
{
    public required Guid Id { get; init; }

    /// <summary>
    /// R-03: the user has no account of a real provider, i.e. is still a browser-bound
    /// guest. Callers gate operations that require a registered account (payment) on it.
    /// </summary>
    public bool IsAnonymous { get; init; }

    public required AccountInfoSchema[] Accounts { get; init; }
}

public class AccountInfoSchema : UserInfo
{
    public required string Provider { get; init; }
}