using System.Globalization;
using System.Text.Encodings.Web;
using AvaluxAuth.Abstractions;
using AvaluxAuth.Api.Schemas;
using AvaluxAuth.Models;
using AvaluxAuth.Utils;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using IAuthorizationService = AvaluxAuth.Abstractions.IAuthorizationService;

namespace AvaluxAuth.Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
public class AuthController(
    IOauthService oauthService,
    IUserRepository userRepository,
    IUserService userService,
    IProviderRepository providerRepository,
    IEnumerable<IAuthProvider> authProviders,
    IAuthorizationService authorizationService,
    IConfiguration configuration,
    ILogger<AuthController> logger)
    : ControllerBase
{
    [HttpGet("authorize")]
    public async Task<ActionResult> Authorize(
        [FromQuery(Name = "provider")] string providerKey,
        [FromQuery(Name = "client_id")] string clientId,
        [FromQuery(Name = "redirect_uri")] string redirectUri,
        [FromQuery(Name = "state")] string? state = null,
        [FromQuery(Name = "nonce")] string? nonce = null,
        [FromQuery(Name = "link_code")] string? linkCode = null,
        [FromQuery(Name = "code_challenge")] string? codeChallenge = null,
        [FromQuery(Name = "code_challenge_method")] string? codeChallengeMethod = null,
        CancellationToken ct = default)
    {
        try
        {
            var url = await oauthService.GetAuthUrlAsync(clientId, providerKey, redirectUri, state, nonce, linkCode,
                codeChallenge, codeChallengeMethod, ct);
            return Redirect(url);
        }
        catch (Exception e)
        {
            return ErrorHtml(e);
        }
    }

    [HttpGet("{providerKey}/callback")]
    public async Task<ActionResult> Callback(string providerKey,
        [FromQuery(Name = "state")] string state,
        CancellationToken ct = default)
    {
        try
        {
            var processed = await oauthService.ProcessCodeAsync(
                Request.Query.ToDictionary(x => x.Key, x => x.Value.ToString()), state, ct);

            var authState = processed.State;
            if (string.IsNullOrEmpty(authState.ClientId))
                throw new Exception("Authorization state has no client binding");

            var code = await authorizationService.CreateAuthorizationCodeAsync(processed.UserId,
                authState.ClientId, authState.RedirectUrl, authState.UserNonce, authState.CodeChallenge,
                authState.CodeChallengeMethod, ct);

            var builder = new UrlBuilder(processed.State.RedirectUrl)
                .AddQuery("code", code);
            if (processed.State.UserState != null)
                builder.AddQuery("state", processed.State.UserState);
            return Redirect(builder.ToString());
        }
        catch (Exception e)
        {
            return ErrorHtml(e);
        }
    }

    /// <summary>
    /// R-03: issues a code for a browser-bound guest. The application must have the
    /// anonymous provider connected; the browser receives a cookie that names its guest,
    /// and following visits reuse that user while it has no real credential.
    /// </summary>
    /// <remarks>
    /// This is a top-level browser navigation (like <c>/authorize</c>), which is what makes
    /// the <c>SameSite=Lax</c> binding cookie usable across the client/auth site boundary.
    /// </remarks>
    [HttpGet("anonymous")]
    [EnableRateLimiting(Config.AnonymousSessionRateLimitPolicy)]
    public async Task<ActionResult> AuthorizeAnonymous(
        [FromQuery(Name = "client_id")] string clientId,
        [FromQuery(Name = "redirect_uri")] string redirectUri,
        [FromQuery(Name = "state")] string? state = null,
        [FromQuery(Name = "nonce")] string? nonce = null,
        [FromQuery(Name = "code_challenge")] string? codeChallenge = null,
        [FromQuery(Name = "code_challenge_method")] string? codeChallengeMethod = null,
        CancellationToken ct = default)
    {
        // The application id is only known after validation, so the cookie is scoped by
        // the public client id: one browser can be a guest of several clients at once.
        var cookieName = Config.AnonymousCookieName(clientId);

        try
        {
            var authorization = await oauthService.CreateAnonymousAuthorizationAsync(clientId, redirectUri,
                codeChallenge, codeChallengeMethod, Request.Cookies[cookieName], ct);

            Response.Cookies.Append(cookieName, authorization.BrowserCookie, new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                // Lax, not Strict: the client site navigates here cross-site, and Strict
                // would withhold the cookie on exactly that top-level navigation.
                SameSite = SameSiteMode.Lax,
                Path = Config.AnonymousCookiePath,
                IsEssential = true,
                MaxAge = TimeSpan.FromDays(GetAnonymousLifetimeDays()),
            });

            var code = await authorizationService.CreateAuthorizationCodeAsync(authorization.UserId, clientId,
                redirectUri, nonce, codeChallenge, codeChallengeMethod, ct);

            var builder = new UrlBuilder(redirectUri).AddQuery("code", code);
            if (state != null)
                builder.AddQuery("state", state);

            // The Location header carries a single-use code: never let it be cached.
            Response.Headers.CacheControl = "no-store";
            return Redirect(builder.ToString());
        }
        catch (AnonymousUsersNotEnabledException e)
        {
            logger.LogWarning(e, "Anonymous authorization is not enabled: clientId={ClientId}", clientId);
            return AnonymousDisabledHtml();
        }
        catch (Exception e)
        {
            return ErrorHtml(e);
        }
    }

    [HttpPost("token")]
    public async Task<ActionResult<UserCredentials>> GetToken(
        [FromForm(Name = "client_id")] string? clientId,
        [FromForm(Name = "client_secret")] string? clientSecret,
        [FromForm(Name = "code")] string? code = null,
        [FromForm(Name = "code_verifier")] string? codeVerifier = null,
        [FromForm(Name = "redirect_uri")] string? redirectUri = null,
        [FromForm(Name = "refresh_token")] string? refreshToken = null,
        [FromForm(Name = "grant_type")] string grantType = "authorization_code",
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(clientId))
            return OAuthError(StatusCodes.Status400BadRequest, "invalid_request", "client_id is required");

        // Client authentication is per application: confidential clients must prove the secret,
        // public clients (SPAs, desktop apps) rely on mandatory PKCE (H-05).
        if (!await oauthService.AuthenticateClientAsync(clientId, clientSecret, ct))
            return OAuthError(StatusCodes.Status401Unauthorized, "invalid_client", "Client authentication failed");

        switch (grantType)
        {
            case "authorization_code":
            {
                if (string.IsNullOrEmpty(code))
                    return OAuthError(StatusCodes.Status400BadRequest, "invalid_request", "code is required");

                var credentials = await authorizationService.GetTokenAsync(code, clientId, codeVerifier, redirectUri,
                    ct);
                if (credentials == null)
                    return OAuthError(StatusCodes.Status400BadRequest, "invalid_grant",
                        "Authorization code is invalid");
                return Ok(credentials);
            }
            case "refresh_token":
            {
                if (string.IsNullOrEmpty(refreshToken))
                    return OAuthError(StatusCodes.Status400BadRequest, "invalid_request",
                        "refresh_token is required");

                var credentials = await authorizationService.RefreshTokenAsync(refreshToken, clientId, ct);
                if (credentials == null)
                    return OAuthError(StatusCodes.Status400BadRequest, "invalid_grant", "Refresh token is invalid");
                return Ok(credentials);
            }
            default:
                return OAuthError(StatusCodes.Status400BadRequest, "unsupported_grant_type",
                    "Unsupported grant type");
        }
    }

    [HttpGet("linkCode")]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme, Policy = Config.UserPolicy)]
    public async Task<ActionResult<string>> GetLinkCode(CancellationToken ct = default)
    {
        if (!Guid.TryParse(User.FindFirst("UserId")?.Value, out var userId))
            return Unauthorized();

        var linkCode = await oauthService.CreateLinkCode(userId, ct);
        return Ok(linkCode);
    }

    [HttpPost("refresh")]
    public async Task<ActionResult<UserCredentials>> RefreshToken(
        [FromForm(Name = "client_id")] string? clientId,
        [FromForm(Name = "client_secret")] string? clientSecret,
        [FromForm(Name = "refresh_token")] string refreshToken,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(clientId))
            return OAuthError(StatusCodes.Status400BadRequest, "invalid_request", "client_id is required");
        if (!await oauthService.AuthenticateClientAsync(clientId, clientSecret, ct))
            return OAuthError(StatusCodes.Status401Unauthorized, "invalid_client", "Client authentication failed");

        var credentials = await authorizationService.RefreshTokenAsync(refreshToken, clientId, ct);
        if (credentials == null)
            return OAuthError(StatusCodes.Status400BadRequest, "invalid_grant", "Refresh token is invalid");
        return Ok(credentials);
    }

    [HttpPost("revoke")]
    public async Task<ActionResult> Revoke(
        [FromForm(Name = "client_id")] string? clientId,
        [FromForm(Name = "client_secret")] string? clientSecret,
        [FromForm(Name = "refresh_token")] string refreshToken,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(clientId))
            return OAuthError(StatusCodes.Status400BadRequest, "invalid_request", "client_id is required");
        if (!await oauthService.AuthenticateClientAsync(clientId, clientSecret, ct))
            return OAuthError(StatusCodes.Status401Unauthorized, "invalid_client", "Client authentication failed");

        var res = await authorizationService.RevokeTokenAsync(refreshToken, clientId, ct);
        if (!res)
            return OAuthError(StatusCodes.Status400BadRequest, "invalid_grant", "Refresh token is invalid");
        return Ok();
    }

    [HttpGet("userinfo")]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme, Policy = Config.UserPolicy)]
    public async Task<ActionResult<UserInfoResponseSchema>> GetUserInfo(CancellationToken ct = default)
    {
        if (!Guid.TryParse(User.FindFirst("UserId")?.Value, out var userId))
            return Unauthorized();
        var userInfo = await userRepository.GetUserWithAccountsAsync(userId, ct);
        if (userInfo is null)
            return NotFound();
        var providers = (await providerRepository.GetAllProvidersAsync(userInfo.ApplicationId, ct)).ToList();
        // R-03: a guest is a user whose live accounts are all anonymous.
        var anonymousProviderId = providers.FirstOrDefault(p => p.ProviderId == AuthProviders.Anonymous)?.Id;

        return Ok(new UserInfoResponseSchema
        {
            Id = userInfo.Id,
            IsAnonymous = userInfo.Accounts.All(account => account.ProviderId == anonymousProviderId),
            Accounts = userInfo.Accounts.Select(account => new AccountInfoSchema
            {
                Provider = authProviders.First(p => p.Id == providers.First(x => x.Id == account.ProviderId).ProviderId)
                    .Key,
                Id = account.UserInfo.Id,
                Name = account.UserInfo.Name,
                Login = account.UserInfo.Login,
                Email = account.UserInfo.Email,
                AvatarUrl = account.UserInfo.AvatarUrl,
            }).ToArray(),
        });
    }

    [HttpGet("{providerKey}/accessToken")]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme, Policy = Config.UserPolicy)]
    public async Task<ActionResult<AccountCredentialsSchema>> GetAccessToken(string providerKey,
        CancellationToken ct = default)
    {
        if (!Guid.TryParse(User.FindFirst("UserId")?.Value, out var userId))
            return Unauthorized();
        var credentials = await userService.GetAccessTokenAsync(userId, providerKey, ct);
        if (credentials is null)
            return NotFound();

        return Ok(new AccountCredentialsSchema
        {
            AccessToken = credentials.AccessToken ?? throw new Exception("Access token is null"),
            ExpiresAt = credentials.ExpiresAt,
        });
    }

    /// <summary>
    /// Lifetime of the browser binding cookie (R-03). A configured value is clamped so a
    /// typo cannot produce a guest session that outlives the data-protection key ring.
    /// </summary>
    private int GetAnonymousLifetimeDays()
    {
        return int.TryParse(configuration["Security:AnonymousLifetimeDays"], NumberStyles.Integer,
            CultureInfo.InvariantCulture, out var days) && days > 0
            ? Math.Min(days, Config.MaxAnonymousLifetimeDays)
            : Config.DefaultAnonymousLifetimeDays;
    }

    /// <summary>
    /// R-03: the client has not connected the anonymous provider, so guest accounts are
    /// forbidden there. The page is static by design (H-02): nothing from the request is
    /// reflected into the markup.
    /// </summary>
    private ContentResult AnonymousDisabledHtml()
    {
        Response.Headers["Content-Security-Policy"] =
            "default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; " +
            "form-action 'none'; frame-ancestors 'none'";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["Cache-Control"] = "no-store";

        var html = """
            <!DOCTYPE html>
            <html lang="ru">
            <head>
                <meta charset="utf-8">
                <meta name="viewport" content="width=device-width, initial-scale=1">
                <title>Анонимный вход недоступен</title>
                <style>
                    body {
                        font-family: Arial, sans-serif;
                        margin: 40px;
                        line-height: 1.6;
                    }
                    .error-container {
                        max-width: 600px;
                        margin: 0 auto;
                        padding: 20px;
                        border: 1px solid #f5c6cb;
                        border-radius: 5px;
                        background-color: #f8d7da;
                        color: #721c24;
                    }
                    .error-title {
                        font-size: 1.5em;
                        font-weight: bold;
                        margin-bottom: 10px;
                    }
                </style>
            </head>
            <body>
                <div class="error-container">
                    <div class="error-title">Анонимный вход недоступен</div>
                    <div class="error-message">
                        Приложение не разрешает гостевой вход. Вернитесь на сайт и войдите в аккаунт.
                    </div>
                </div>
            </body>
            </html>
            """;

        return new ContentResult
        {
            Content = html,
            ContentType = "text/html; charset=utf-8",
            StatusCode = StatusCodes.Status403Forbidden,
        };
    }

    /// <summary>
    /// OAuth 2.0 error response (RFC 6749 §5.2). Token responses must not be cached.
    /// </summary>
    private ContentResult OAuthError(int statusCode, string error, string description)
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers.Pragma = "no-cache";
        return new ContentResult
        {
            Content = System.Text.Json.JsonSerializer.Serialize(new
            {
                error,
                error_description = description,
            }),
            ContentType = "application/json; charset=utf-8",
            StatusCode = statusCode,
        };
    }

    /// <summary>
    /// Renders a generic error page for the browser redirect flows (authorize/callback).
    /// </summary>
    /// <remarks>
    /// The page is deliberately static: exception messages, inner exceptions and query
    /// values (e.g. the provider's <c>error_description</c>) are only written to the log,
    /// never to the markup. The auth origin also hosts the password form, so reflecting
    /// attacker-controlled text here would be a same-origin XSS (H-02 in SECURITY-AUDIT.md).
    /// </remarks>
    private ContentResult ErrorHtml(Exception ex)
    {
        var traceId = HttpContext.TraceIdentifier;
        logger.LogWarning(ex, "Authorization failed: traceId={TraceId}, path={Path}", traceId, Request.Path);

        Response.Headers["Content-Security-Policy"] =
            "default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; " +
            "form-action 'none'; frame-ancestors 'none'";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["Cache-Control"] = "no-store";

        var errorHtml = $$"""
            <!DOCTYPE html>
            <html lang="ru">
            <head>
                <meta charset="utf-8">
                <meta name="viewport" content="width=device-width, initial-scale=1">
                <title>Ошибка авторизации</title>
                <style>
                    body {
                        font-family: Arial, sans-serif;
                        margin: 40px;
                        line-height: 1.6;
                    }
                    .error-container {
                        max-width: 600px;
                        margin: 0 auto;
                        padding: 20px;
                        border: 1px solid #f5c6cb;
                        border-radius: 5px;
                        background-color: #f8d7da;
                        color: #721c24;
                    }
                    .error-title {
                        font-size: 1.5em;
                        font-weight: bold;
                        margin-bottom: 10px;
                    }
                    .error-message {
                        margin-bottom: 15px;
                    }
                    .error-details {
                        font-size: 0.9em;
                        color: #6c757d;
                        border-top: 1px solid #f5c6cb;
                        padding-top: 10px;
                        margin-top: 10px;
                    }
                </style>
            </head>
            <body>
                <div class="error-container">
                    <div class="error-title">Ошибка авторизации</div>
                    <div class="error-message">
                        Не удалось завершить авторизацию. Вернитесь на страницу входа и попробуйте снова.
                    </div>
                    <div class="error-details">Код ошибки: {{HtmlEncoder.Default.Encode(traceId)}}</div>
                </div>
            </body>
            </html>
            """;

        return new ContentResult
        {
            Content = errorHtml,
            ContentType = "text/html; charset=utf-8",
            StatusCode = StatusCodes.Status400BadRequest,
        };
    }
}