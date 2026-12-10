using System.Security.Cryptography;
using System.Text;

namespace AvaluxAuth.Api;

public static class Config
{
    public const string AdminRole = "Admin";
    public const string ServiceAccountRole = "ServiceAccount";

    public const string AdminPolicy = "Admin";
    public const string PublicPolicy = "Public";
    public const string UserPolicy = "User";
    public const string AdminOrServiceAccountPolicy = "AdminOrServiceAccount";
    public const string ServiceAccountPolicy = "ServiceAccount";

    // Rate limiting (H-06). Policy names are referenced by [EnableRateLimiting].
    public const string AuthRateLimitPolicy = "AuthEndpoints";
    public const string AdminLoginRateLimitPolicy = "AdminLogin";

    // M-01: anonymous avatar uploads. Uploads require a live authorization state
    // and are additionally capped per state and per client IP.
    public const string AvatarUploadRateLimitPolicy = "AvatarUpload";
    public const int MaxAvatarUploadsPerState = 5;

    // Application icons. Uploads are admin-only and replace the single object
    // keyed by the application id; the size cap and the per-IP window bound an
    // accidental or malicious upload loop from the admin panel.
    public const string IconUploadRateLimitPolicy = "IconUpload";
    public const long MaxIconUploadBytes = 5 * 1024 * 1024;

    // R-01: password recovery. Both endpoints are anonymous, so they get their
    // own per-IP windows on top of the per-account delivery cooldown in Redis.
    public const string PasswordRecoverRateLimitPolicy = "PasswordRecover";
    public const string PasswordResetCompleteRateLimitPolicy = "PasswordResetComplete";
    public const int MaxRecoveryIdentifierLength = 254;

    // 32 random bytes, hex encoded. The controller rejects anything else before
    // Redis is queried.
    public const int ResetTokenLength = 64;

    // R-02: optional e-mail confirmation. The link is anonymous and redeems a
    // single-use ticket, so it gets its own per-IP window.
    public const string EmailConfirmRateLimitPolicy = "EmailConfirm";
    public const int ConfirmationTokenLength = 64;

    // R-03: browser-bound anonymous users. Every request without a usable cookie
    // inserts a user, so guest creation is capped per client IP. The cookie name is
    // derived from the public client id (the application id is not known until the
    // request has been validated) and is therefore per application: one browser can
    // hold independent guest identities for several clients.
    public const string AnonymousSessionRateLimitPolicy = "AnonymousSession";
    public const string AnonymousCookieNamePrefix = "avalux_anon_";
    public const string AnonymousCookiePath = "/api/v1/auth/anonymous";
    public const int DefaultAnonymousLifetimeDays = 180;
    public const int MaxAnonymousLifetimeDays = 365;

    // Scopes of the failed-login counters in Redis.
    public const string PasswordSignInScope = "password-signin";
    public const string PasswordSignUpScope = "password-signup";
    public const string AdminLoginScope = "admin-login";

    // A single authorization state allows at most this many failed attempts.
    public const int MaxFailedAttemptsPerState = 10;

    /// <summary>
    /// Cookie that binds an anonymous user to a browser, scoped to one application.
    /// </summary>
    public static string AnonymousCookieName(string clientId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(clientId));
        return $"{AnonymousCookieNamePrefix}{Convert.ToHexStringLower(hash)[..16]}";
    }
}
