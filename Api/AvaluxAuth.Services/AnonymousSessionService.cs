using System.Security.Cryptography;
using AvaluxAuth.Abstractions;
using AvaluxAuth.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;

namespace AvaluxAuth.Services;

/// <summary>
/// R-03: browser-bound guest accounts. The identity of a guest lives in the account row
/// (provider <c>anonymous</c>, random <c>ProviderUserId</c>); the browser only holds a
/// data-protected pointer to the user, so no credential sits in the database and the
/// account identity never leaks to clients or to the admin panel.
/// </summary>
/// <remarks>
/// The binding is honoured only while the user still has no account of a real provider.
/// That is what keeps a shared browser safe: once the guest links a password or an OAuth
/// account, the cookie can no longer mint tokens for that (now real) user — the next
/// anonymous visit gets a fresh guest instead. See R-03 in SECURITY-AUDIT.md.
/// </remarks>
public class AnonymousSessionService(
    IUserRepository userRepository,
    IAccountRepository accountRepository,
    IImageService imageService,
    IDataProtectionProvider dataProtectionProvider,
    ILogger<AnonymousSessionService> logger) : IAnonymousSessionService
{
    private const string PayloadVersion = "v1";
    private const string GuestName = "Гость";

    // A dedicated purpose: a payload protected for provider tokens (ISecretProtector) must
    // never be accepted as a browser binding and vice versa.
    private readonly IDataProtector _protector =
        dataProtectionProvider.CreateProtector("AvaluxAuth.AnonymousBrowser");

    public async Task<AnonymousAuthorization> GetOrCreateAsync(Guid applicationId, Guid anonymousProviderId,
        string? browserCookie, CancellationToken ct = default)
    {
        var resumed = await TryResumeAsync(applicationId, anonymousProviderId, browserCookie, ct);
        if (resumed.HasValue)
        {
            // Re-protect so the cookie can slide forward on every visit without changing
            // the identity; the caller refreshes Max-Age with the new value.
            logger.LogDebug("Resumed an anonymous user: applicationId={ApplicationId}, userId={UserId}",
                applicationId, resumed.Value);
            return new AnonymousAuthorization(resumed.Value, Protect(resumed.Value, applicationId));
        }

        var userId = await CreateAsync(applicationId, anonymousProviderId, ct);
        logger.LogInformation("Created an anonymous user: applicationId={ApplicationId}, userId={UserId}",
            applicationId, userId);
        return new AnonymousAuthorization(userId, Protect(userId, applicationId));
    }

    private async Task<Guid?> TryResumeAsync(Guid applicationId, Guid anonymousProviderId, string? browserCookie,
        CancellationToken ct)
    {
        if (string.IsNullOrEmpty(browserCookie))
            return null;

        if (!TryRead(browserCookie, out var userId, out var boundApplicationId))
        {
            logger.LogDebug("Ignoring an unreadable anonymous browser binding: applicationId={ApplicationId}",
                applicationId);
            return null;
        }

        if (boundApplicationId != applicationId)
        {
            logger.LogDebug(
                "Ignoring an anonymous browser binding issued for another application: applicationId={ApplicationId}",
                applicationId);
            return null;
        }

        var user = await userRepository.GetUserAsync(userId, ct);
        if (user is null || user.ApplicationId != applicationId)
            return null;

        // The cookie never signs in a user who has a real credential (or whose account was
        // deleted): only a guest can be resumed from a browser binding.
        if (await userRepository.IsAnonymousAsync(userId, ct) != true)
        {
            logger.LogDebug("Anonymous browser binding belongs to a no-longer-anonymous user: userId={UserId}",
                userId);
            return null;
        }

        // The cookie may outlive a temporary provider disconnect, in which case the marker
        // account was soft-deleted together with the provider row: restore it for the same
        // user instead of handing the browser a new identity.
        if (await accountRepository.FindAccountAsync(userId, anonymousProviderId, ct) is null)
        {
            logger.LogInformation(
                "Restoring the anonymous account of an existing guest: userId={UserId}", userId);
            await accountRepository.CreateAccountAsync(userId, anonymousProviderId, CreateUserInfo(), null, ct);
        }

        return userId;
    }

    private async Task<Guid> CreateAsync(Guid applicationId, Guid anonymousProviderId, CancellationToken ct)
    {
        var userId = await userRepository.CreateUserAsync(applicationId, ct);

        // CreateAccountAsync saves the whole unit of work, so a guest never exists without
        // the account that makes them anonymous.
        await accountRepository.CreateAccountAsync(userId, anonymousProviderId, CreateUserInfo(), null, ct);
        return userId;
    }

    private UserInfo CreateUserInfo()
    {
        return new UserInfo
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = GuestName,
            AvatarUrl = imageService.CreateRandomAvatarUrl(GuestName),
        };
    }

    private string Protect(Guid userId, Guid applicationId)
    {
        return _protector.Protect($"{PayloadVersion}:{userId:N}:{applicationId:N}");
    }

    private bool TryRead(string cookie, out Guid userId, out Guid applicationId)
    {
        userId = Guid.Empty;
        applicationId = Guid.Empty;

        string payload;
        try
        {
            payload = _protector.Unprotect(cookie);
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            // A rotated/lost key ring or a hand-edited cookie: treat it as "no binding"
            // instead of failing the visitor's request.
            return false;
        }

        var parts = payload.Split(':');
        if (parts.Length != 3 || !string.Equals(parts[0], PayloadVersion, StringComparison.Ordinal))
            return false;

        return Guid.TryParseExact(parts[1], "N", out userId)
               && Guid.TryParseExact(parts[2], "N", out applicationId);
    }
}
