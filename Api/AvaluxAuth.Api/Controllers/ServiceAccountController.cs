using System.ComponentModel.DataAnnotations;
using AvaluxAuth.Abstractions;
using AvaluxAuth.Api.Schemas;
using AvaluxAuth.Models;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;

namespace AvaluxAuth.Api.Controllers;

[ApiController]
[Route("api/v1/service/users")]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme, Policy = Config.ServiceAccountPolicy)]
[EnableCors(PolicyName = Config.AdminPolicy)]
public class ServiceAccountController(
    IUserRepository userRepository,
    IUserService userService,
    IProviderRepository providerRepository,
    IProviderFactory providerFactory,
    IEnumerable<IAuthProvider> authProviders) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IEnumerable<UserInfoResponseSchema>>> GetUsers([FromQuery] string? username = null,
        [FromQuery] string? login = null,
        [FromQuery] string? email = null,
        [FromQuery] string? provider = null,
        [FromQuery, Range(0, int.MaxValue)] int page = 0,
        [FromQuery, Range(1, Pagination.MaxLimit)] int? limit = null,
        CancellationToken ct = default)
    {
        if (!User.HasPermission(TokenPermission.SearchUsers))
            return Unauthorized();
        var applicationId = User.ApplicationId;

        Provider? p = null;
        if (provider != null && providerFactory.TryGetProvider(provider, out var authProvider))
        {
            p = await providerRepository.GetProviderByProviderIdAsync(applicationId, authProvider.Id, ct);
        }

        var users = await userRepository.SearchUsersAsync(applicationId, username, login, email, p?.Id, page, limit,
            ct);
        var providers = (await providerRepository.GetAllProvidersAsync(applicationId, ct)).ToList();
        return Ok(users.Select(e => ConvertUser(e, providers)));
    }

    [HttpGet("{userId:guid}")]
    public async Task<ActionResult<UserInfoResponseSchema>> GetUser(Guid userId, CancellationToken ct)
    {
        if (!User.HasPermission(TokenPermission.ReadUserInfo))
            return Unauthorized();
        var user = await userRepository.GetUserWithAccountsAsync(userId, ct);
        if (!User.HasApplication(user?.ApplicationId))
            return Unauthorized();
        if (user == null)
            return NotFound();
        var providers = await providerRepository.GetAllProvidersAsync(user.ApplicationId, ct);
        return Ok(ConvertUser(user, providers.ToList()));
    }

    /// <summary>
    /// R-03: the fast anonymous check. One user lookup plus one aggregate query, no account
    /// list, so a payment gate can call it on every request.
    /// </summary>
    [HttpGet("{userId:guid}/anonymous")]
    public async Task<ActionResult<UserAnonymousResponseSchema>> GetAnonymousStatus(Guid userId,
        CancellationToken ct)
    {
        if (!User.HasPermission(TokenPermission.ReadUserInfo))
            return Unauthorized();

        var user = await userRepository.GetUserAsync(userId, ct);
        // A missing user answers like a user of another application (401) on purpose: the
        // endpoint must not become an existence oracle across tenants.
        if (!User.HasApplication(user?.ApplicationId))
            return Unauthorized();

        return Ok(new UserAnonymousResponseSchema
        {
            IsAnonymous = await userRepository.IsAnonymousAsync(userId, ct) ?? true,
        });
    }

    [HttpGet("{userId:guid}/accessToken")]
    public async Task<ActionResult<AccountCredentialsSchema>> GetUserAccessToken(Guid userId,
        [FromQuery] Guid? providerId, [FromQuery] string? providerKey,
        CancellationToken ct)
    {
        if (providerId == null && providerKey == null)
            return BadRequest("providerId or providerKey is required");
        if (!User.HasPermission(TokenPermission.ReadUserAccessToken))
            return Unauthorized();

        var user = await userRepository.GetUserWithAccountsAsync(userId, ct);
        if (!User.HasApplication(user?.ApplicationId))
            return Unauthorized();

        var accessToken = providerId == null
            ? await userService.GetAccessTokenAsync(userId, providerKey!, ct)
            : await userService.GetAccessTokenAsync(userId, providerId.Value, ct);
        if (accessToken == null)
            return NotFound();
        return Ok(new AccountCredentialsSchema
        {
            AccessToken = accessToken.AccessToken ?? throw new Exception("Token not found"),
            ExpiresAt = accessToken.ExpiresAt,
        });
    }

    [HttpDelete("{userId:guid}")]
    public async Task<ActionResult> DeleteUser(Guid userId, CancellationToken ct = default)
    {
        if (!User.HasPermission(TokenPermission.DeleteUser))
            return Unauthorized();
        var user = await userRepository.GetUserWithAccountsAsync(userId, ct);
        if (!User.HasApplication(user?.ApplicationId))
            return Unauthorized();

        var res = await userRepository.DeleteUserAsync(userId, ct);
        if (!res)
            return NotFound("User not found");
        return Ok("User successfully deleted");
    }

    private UserInfoResponseSchema ConvertUser(UserWithAccounts user, ICollection<Provider> providers)
    {
        // R-03: a guest is a user whose live accounts are all anonymous.
        var anonymousProviderId = providers.FirstOrDefault(p => p.ProviderId == AuthProviders.Anonymous)?.Id;
        return new UserInfoResponseSchema
        {
            Id = user.Id,
            IsAnonymous = user.Accounts.All(account => account.ProviderId == anonymousProviderId),
            Accounts = user.Accounts.Select(account => new AccountInfoSchema
            {
                Provider = authProviders.First(p => p.Id == providers.First(x => x.Id == account.ProviderId).ProviderId)
                    .Key,
                Id = account.UserInfo.Id,
                Name = account.UserInfo.Name,
                Login = account.UserInfo.Login,
                Email = account.UserInfo.Email,
                AvatarUrl = account.UserInfo.AvatarUrl,
            }).ToArray(),
        };
    }
}