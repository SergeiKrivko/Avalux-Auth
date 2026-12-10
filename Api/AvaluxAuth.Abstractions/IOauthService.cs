using AvaluxAuth.Models;

namespace AvaluxAuth.Abstractions;

public interface IOauthService
{
    public Task<string> CreateLinkCode(Guid userId, CancellationToken ct = default);

    public Task<string> GetAuthUrlAsync(string clientId, string providerKey, string redirectUri,
        string? state, string? nonce, string? linkCode, string? codeChallenge, string? codeChallengeMethod,
        CancellationToken ct = default);

    public Task<ProcessedAuthorizationState> ProcessCodeAsync(Dictionary<string, string> query, string state,
        CancellationToken ct = default);

    /// <summary>
    /// R-03: resolves the browser-bound anonymous user for an authorization request and
    /// returns the guest plus the browser binding cookie to store. The request is validated
    /// exactly like <see cref="GetAuthUrlAsync"/>; the anonymous provider row of the
    /// application decides whether guest accounts are allowed at all.
    /// </summary>
    /// <exception cref="AnonymousUsersNotEnabledException">
    /// Anonymous users are forbidden for this application.
    /// </exception>
    public Task<AnonymousAuthorization> CreateAnonymousAuthorizationAsync(string clientId, string redirectUri,
        string? codeChallenge, string? codeChallengeMethod, string? browserCookie,
        CancellationToken ct = default);

    /// <summary>
    /// Authenticates an OAuth client at the token endpoint. Public clients (no client secret)
    /// always pass; confidential clients must present the exact client secret (H-05).
    /// </summary>
    public Task<bool> AuthenticateClientAsync(string clientId, string? clientSecret,
        CancellationToken ct = default);
}
