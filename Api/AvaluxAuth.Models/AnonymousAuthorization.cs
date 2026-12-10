namespace AvaluxAuth.Models;

/// <summary>
/// Result of an anonymous authorization request: the guest user the code must be issued
/// for and the browser binding cookie the caller has to store.
/// </summary>
/// <param name="UserId">The resolved anonymous user.</param>
/// <param name="BrowserCookie">Data-protected value for the browser binding cookie.</param>
public sealed record AnonymousAuthorization(Guid UserId, string BrowserCookie);
