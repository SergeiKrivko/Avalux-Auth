using AvaluxAuth.Abstractions;
using AvaluxAuth.Models;

namespace AvaluxAuth.Providers;

/// <summary>
/// Browser-bound guest accounts. The provider is a switch, not an OAuth flow: the
/// administrator adds its row to an application to allow anonymous users there, and
/// <c>GET /api/v1/auth/anonymous</c> issues a code for an account of this provider.
/// Like <see cref="PasswordAuthProvider"/>, it has no protocol of its own.
/// </summary>
public class AnonymousAuthProvider : IAuthProvider
{
    public string Name => "Анонимный пользователь";
    public string Key => AuthProviders.AnonymousKey;
    public int Id => AuthProviders.Anonymous;

    // Nothing to configure: enabling the provider *is* the configuration. With an
    // empty field list the admin panel renders the card without a settings form.
    public string[] Fields => [];

    public string GetAuthUrl(ProviderParameters parameters, string redirectUrl, string state)
    {
        throw new NotSupportedException("Not available for anonymous authorization");
    }

    public Task<AccountCredentials> GetTokenAsync(ProviderParameters parameters,
        Dictionary<string, string> queryParameters, string redirectUrl, CancellationToken ct)
    {
        throw new NotSupportedException("Not available for anonymous authorization");
    }

    public Task<AccountCredentials> RefreshTokenAsync(ProviderParameters parameters, string refreshToken,
        CancellationToken ct)
    {
        throw new NotSupportedException("Not available for anonymous authorization");
    }

    public Task<bool> RevokeTokenAsync(ProviderParameters parameters, AccountCredentials credentials,
        CancellationToken ct = default)
    {
        throw new NotSupportedException("Not available for anonymous authorization");
    }

    public Task<UserInfo> GetUserInfoAsync(ProviderParameters parameters, AccountCredentials credentials,
        CancellationToken ct)
    {
        throw new NotSupportedException("Not available for anonymous authorization");
    }
}
