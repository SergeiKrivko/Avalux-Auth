namespace AvaluxAuth.Models;

/// <summary>
/// Identifiers of the built-in authentication providers (<c>IAuthProvider.Id</c>/<c>Key</c>).
/// </summary>
/// <remarks>
/// The values live in Models because they are shared by every layer: the provider
/// implementations, the services and the repositories that must recognise an account
/// without loading the provider catalog.
/// </remarks>
public static class AuthProviders
{
    /// <summary>
    /// Browser-bound guest accounts. The provider is added to an application like any
    /// other one: no provider row means anonymous users are forbidden for that client.
    /// </summary>
    public const int Anonymous = 6;

    public const string AnonymousKey = "anonymous";
}
