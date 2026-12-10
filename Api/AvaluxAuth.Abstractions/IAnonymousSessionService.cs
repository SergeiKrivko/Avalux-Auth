using AvaluxAuth.Models;

namespace AvaluxAuth.Abstractions;

/// <summary>
/// Browser-bound anonymous users (R-03). The binding is the cookie value: it names the
/// guest user a browser was given, and is only trusted while that user is still a guest.
/// </summary>
public interface IAnonymousSessionService
{
    /// <summary>
    /// Resolves the anonymous user bound to the browser, or creates a new guest when the
    /// browser has no usable binding. The returned cookie value must be stored on the
    /// browser by the caller.
    /// </summary>
    /// <param name="applicationId">Application the guest belongs to.</param>
    /// <param name="anonymousProviderId">
    /// Row id of the anonymous provider in that application (the caller has already checked
    /// that it is connected).
    /// </param>
    /// <param name="browserCookie">Current value of the browser binding cookie, if any.</param>
    /// <param name="ct">CancellationToken</param>
    public Task<AnonymousAuthorization> GetOrCreateAsync(Guid applicationId, Guid anonymousProviderId,
        string? browserCookie, CancellationToken ct = default);
}

/// <summary>
/// The anonymous provider was not added to the application (or was disconnected), so
/// anonymous users are forbidden for that client. This is a policy answer, not a
/// malformed request: the caller renders a "guest mode is unavailable" page.
/// </summary>
public sealed class AnonymousUsersNotEnabledException(string message) : Exception(message);
