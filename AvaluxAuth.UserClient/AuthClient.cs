using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Avalux.Auth.UserClient.Models;

namespace Avalux.Auth.UserClient;

public class AuthClient : IAuthClient
{
    private readonly HttpClient httpClient;
    private readonly string clientId;
    private readonly string clientSecret;
    private readonly ICredentialsStore? credentialsStore;
    private readonly IPendingAuthorizationStore pendingAuthorizationStore;

    // PKCE state for the authorization in flight (H-05/C-02). The desktop client is a public
    // client: the code is bound to the verifier, and `state` protects against a forged redirect.
    // The request is persisted through IPendingAuthorizationStore so that browser clients
    // (Blazor WebAssembly) keep the verifier across the full page reload caused by the redirect
    // to the provider and back.
    private PendingAuthorization? _pendingAuthorization;

    public AuthClient(HttpClient httpClient, string clientId, string clientSecret = "",
        ICredentialsStore? credentialsStore = null) : this(httpClient, clientId, clientSecret, credentialsStore, null)
    {
    }

    public AuthClient(HttpClient httpClient, string clientId, string clientSecret,
        ICredentialsStore? credentialsStore, IPendingAuthorizationStore? pendingAuthorizationStore)
    {
        this.httpClient = httpClient;
        this.clientId = clientId;
        this.clientSecret = clientSecret;
        this.credentialsStore = credentialsStore;
        this.pendingAuthorizationStore = pendingAuthorizationStore ?? new InMemoryPendingAuthorizationStore();
    }

    public AuthClient(string apiUrl, string clientId, string clientSecret = "",
        ICredentialsStore? credentialsStore = null) : this(
        new HttpClient { BaseAddress = new Uri(apiUrl) }, clientId, clientSecret, credentialsStore, null)
    {
    }

    public AuthClient(string apiUrl, string clientId, string clientSecret, ICredentialsStore? credentialsStore,
        IPendingAuthorizationStore? pendingAuthorizationStore) : this(
        new HttpClient { BaseAddress = new Uri(apiUrl) }, clientId, clientSecret, credentialsStore,
        pendingAuthorizationStore)
    {
    }

    public UserCredentials? Credentials { get; private set; }

    public bool IsAuthenticated => Credentials != null;
    public string? AccessToken => Credentials?.AccessToken;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>
    /// Ключ провайдера анонимных (гостевых) пользователей на сервере: он же приходит в
    /// <see cref="Models.AccountInfo.Provider"/> у гостевого аккаунта.
    /// </summary>
    public const string AnonymousProviderKey = "anonymous";

    public string GetAuthorizationUrl(string provider, string redirectUrl)
    {
        var pending = CreatePending(provider, redirectUrl, false);
        PersistPendingSynchronously(pending);
        return BuildAuthorizationUrl(pending, null);
    }

    public async Task<string> GetAuthorizationUrlAsync(string provider, string redirectUrl,
        CancellationToken ct = default)
    {
        var pending = CreatePending(provider, redirectUrl, false);
        await PersistPendingAsync(pending, ct);
        return BuildAuthorizationUrl(pending, null);
    }

    public string GetAnonymousAuthorizationUrl(string redirectUrl)
    {
        var pending = CreatePending(AnonymousProviderKey, redirectUrl, false);
        PersistPendingSynchronously(pending);
        return BuildAnonymousAuthorizationUrl(pending);
    }

    public async Task<string> GetAnonymousAuthorizationUrlAsync(string redirectUrl, CancellationToken ct = default)
    {
        var pending = CreatePending(AnonymousProviderKey, redirectUrl, false);
        await PersistPendingAsync(pending, ct);
        return BuildAnonymousAuthorizationUrl(pending);
    }

    public async Task<string> GetLinkUrl(string provider, string redirectUrl, CancellationToken ct = default)
    {
        var (_, url) = await CreateLinkAuthorizationAsync(provider, redirectUrl, ct);
        return url;
    }

    private async Task<(PendingAuthorization Pending, string Url)> CreateLinkAuthorizationAsync(string provider,
        string redirectUrl, CancellationToken ct)
    {
        var linkCode = await GetLinkCodeAsync(ct);
        var pending = CreatePending(provider, redirectUrl, true);
        await PersistPendingAsync(pending, ct);
        return (pending, BuildAuthorizationUrl(pending, linkCode));
    }

    private PendingAuthorization CreatePending(string provider, string redirectUrl, bool isLink)
    {
        return new PendingAuthorization
        {
            ClientId = clientId,
            Provider = provider,
            State = Pkce.CreateState(),
            CodeVerifier = Pkce.CreateCodeVerifier(),
            RedirectUrl = redirectUrl,
            IsLink = isLink,
        };
    }

    private string BuildAuthorizationUrl(PendingAuthorization pending, string? linkCode)
    {
        var url = $"{httpClient.BaseAddress?.AbsoluteUri}api/v1/auth/authorize" +
                  $"?provider={Uri.EscapeDataString(pending.Provider)}" +
                  $"&client_id={Uri.EscapeDataString(clientId)}" +
                  $"&redirect_uri={Uri.EscapeDataString(pending.RedirectUrl)}" +
                  $"&state={Uri.EscapeDataString(pending.State)}" +
                  $"&code_challenge={Pkce.CreateCodeChallenge(pending.CodeVerifier)}" +
                  "&code_challenge_method=S256";
        if (linkCode != null)
            url += $"&link_code={Uri.EscapeDataString(linkCode)}";
        return url;
    }

    private string BuildAnonymousAuthorizationUrl(PendingAuthorization pending)
    {
        // R-03: гостевой вход — отдельный endpoint; через /authorize анонимный провайдер
        // использовать нельзя. Сервер по этому URL создаст (или найдёт по cookie) гостя и
        // вернёт редирект на redirect_uri с code; cookie ставит и хранит браузер, клиент её
        // не читает и никуда не сохраняет.
        return $"{httpClient.BaseAddress?.AbsoluteUri}api/v1/auth/anonymous" +
               $"?client_id={Uri.EscapeDataString(clientId)}" +
               $"&redirect_uri={Uri.EscapeDataString(pending.RedirectUrl)}" +
               $"&state={Uri.EscapeDataString(pending.State)}" +
               $"&code_challenge={Pkce.CreateCodeChallenge(pending.CodeVerifier)}" +
               "&code_challenge_method=S256";
    }

    private async Task PersistPendingAsync(PendingAuthorization pending, CancellationToken ct)
    {
        _pendingAuthorization = pending;
        await pendingAuthorizationStore.SaveAsync(pending, ct);
    }

    private void PersistPendingSynchronously(PendingAuthorization pending)
    {
        // Blocking inside Blazor WebAssembly would deadlock, so the synchronous API is only
        // offered for stores that can persist without awaiting (in-memory, in-process JS interop).
        if (!pendingAuthorizationStore.IsSynchronous)
            throw new InvalidOperationException(
                $"The pending authorization store '{pendingAuthorizationStore.GetType().Name}' persists " +
                "asynchronously; use GetAuthorizationUrlAsync instead of GetAuthorizationUrl.");

        _pendingAuthorization = pending;
        pendingAuthorizationStore.SaveAsync(pending, CancellationToken.None).GetAwaiter().GetResult();
    }

    private async Task<string> GetLinkCodeAsync(CancellationToken ct = default)
    {
        await RefreshTokenAsync(false, ct);
        var request = new HttpRequestMessage(HttpMethod.Get, "api/v1/auth/linkCode")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", Credentials.AccessToken) }
        };
        var resp = await httpClient.SendAsync(request, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(ct);
    }

    public async Task<UserCredentials> GetTokenAsync(string code, CancellationToken ct = default)
    {
        var pending = _pendingAuthorization;
        _pendingAuthorization = null;
        if (pending == null)
            pending = await pendingAuthorizationStore.LoadAsync(clientId, ct);
        await pendingAuthorizationStore.ClearAsync(clientId, ct);

        if (pending == null || pending.IsExpired)
            throw new InvalidOperationException(
                "GetAuthorizationUrl/GetAuthorizationUrlAsync must be called before GetTokenAsync: " +
                "the PKCE verifier is not available");

        var form = new Dictionary<string, string>
        {
            { "grant_type", "authorization_code" },
            { "client_id", clientId },
            { "code", code },
            { "redirect_uri", pending.RedirectUrl },
            { "code_verifier", pending.CodeVerifier },
        };
        if (!string.IsNullOrEmpty(clientSecret))
            form["client_secret"] = clientSecret;

        var resp = await httpClient.PostAsync("api/v1/auth/token", new FormUrlEncodedContent(form), ct);
        resp.EnsureSuccessStatusCode();
        var data = await resp.Content.ReadFromJsonAsync<UserCredentialsSchema>(JsonOptions, ct) ??
                   throw new Exception("Invalid response");
        Credentials = UserCredentials.FromSchema(data);
        if (credentialsStore != null)
            await credentialsStore.SaveCredentials(Credentials, ct);
        return Credentials;
    }

    public async Task<UserCredentials> RefreshTokenAsync(string refreshToken, CancellationToken ct = default)
    {
        var resp = await httpClient.PostAsync("api/v1/auth/token", WithClientSecret(new Dictionary<string, string>
        {
            { "grant_type", "refresh_token" },
            { "client_id", clientId },
            { "refresh_token", refreshToken },
        }), ct);
        resp.EnsureSuccessStatusCode();
        var data = await resp.Content.ReadFromJsonAsync<UserCredentialsSchema>(JsonOptions, ct) ??
                   throw new Exception("Invalid response");
        return UserCredentials.FromSchema(data);
    }

    public async Task<UserCredentials> RefreshTokenAsync(UserCredentials credentials, bool force = false,
        CancellationToken ct = default)
    {
        if (!force && credentials.ExpiresAt - DateTime.UtcNow > TimeSpan.FromMinutes(1))
            return credentials;
        return await RefreshTokenAsync(credentials.RefreshToken, ct);
    }

    private bool _isRefreshing;

    [MemberNotNull(nameof(Credentials))]
    public async Task<UserCredentials> RefreshTokenAsync(bool force = false, CancellationToken ct = default)
    {
        if (_isRefreshing)
        {
            while (_isRefreshing)
                await Task.Delay(500, ct);
            return Credentials ?? throw new Exception("Not authorized");
        }

        _isRefreshing = true;
        if (credentialsStore != null)
            Credentials ??= await credentialsStore.LoadCredentials(ct);
        if (Credentials == null)
        {
            _isRefreshing = false;
            throw new Exception("Not authorized");
        }
        Credentials = await RefreshTokenAsync(Credentials, force, ct);
        if (credentialsStore != null)
            await credentialsStore.SaveCredentials(Credentials, ct);
        _isRefreshing = false;
        return Credentials;
    }

    public async Task RevokeTokenAsync(string refreshToken, CancellationToken ct = default)
    {
        var resp = await httpClient.PostAsync("api/v1/auth/revoke", WithClientSecret(new Dictionary<string, string>
        {
            { "client_id", clientId },
            { "refresh_token", refreshToken },
        }), ct);
        resp.EnsureSuccessStatusCode();
    }

    public async Task RevokeTokenAsync(UserCredentials credentials, CancellationToken ct = default)
    {
        await RevokeTokenAsync(credentials.RefreshToken, ct);
    }

    public async Task RevokeTokenAsync(CancellationToken ct = default)
    {
        if (Credentials == null)
            return;
        await RevokeTokenAsync(Credentials, ct);
        Credentials = null;
        if (credentialsStore != null)
            await credentialsStore.SaveCredentials(null, ct);
    }

    public async Task<UserInfo> GetUserInfoAsync(CancellationToken ct = default)
    {
        await RefreshTokenAsync(false, ct);
        var request = new HttpRequestMessage(HttpMethod.Get, "api/v1/auth/userinfo")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", Credentials.AccessToken) }
        };
        var resp = await httpClient.SendAsync(request, ct);
        resp.EnsureSuccessStatusCode();
        var data = await resp.Content.ReadFromJsonAsync<UserInfo>(JsonOptions, ct) ??
                   throw new Exception("Invalid response");
        return data;
    }

    public async Task<AccountCredentials> GetAccountCredentialsAsync(string provider, CancellationToken ct = default)
    {
        await RefreshTokenAsync(false, ct);
        var request = new HttpRequestMessage(HttpMethod.Get, $"api/v1/auth/{provider}/accessToken")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", Credentials.AccessToken) }
        };
        var resp = await httpClient.SendAsync(request, ct);
        resp.EnsureSuccessStatusCode();
        var data = await resp.Content.ReadFromJsonAsync<AccountCredentials>(JsonOptions, ct) ??
                   throw new Exception("Invalid response");
        return data;
    }

    public async Task<UserCredentials> AuthorizeInstalledAsync(string provider, string redirectUrl,
        CancellationToken ct = default)
    {
        var pending = CreatePending(provider, redirectUrl, false);
        await PersistPendingAsync(pending, ct);
        var url = BuildAuthorizationUrl(pending, null);
        var code = await OpenAndReceiveCodeAsync(url, redirectUrl, pending.State, ct);
        return await GetTokenAsync(code, ct);
    }

    public async Task<UserCredentials> AuthorizeAnonymousInstalledAsync(string redirectUrl,
        CancellationToken ct = default)
    {
        var pending = CreatePending(AnonymousProviderKey, redirectUrl, false);
        await PersistPendingAsync(pending, ct);
        var code = await OpenAndReceiveCodeAsync(BuildAnonymousAuthorizationUrl(pending), redirectUrl,
            pending.State, ct);
        return await GetTokenAsync(code, ct);
    }

    public async Task LinkInstalledAsync(string provider, string redirectUrl, CancellationToken ct = default)
    {
        var (pending, url) = await CreateLinkAuthorizationAsync(provider, redirectUrl, ct);
        // The link flow does not exchange the code, but the redirect must still carry our state.
        await OpenAndReceiveCodeAsync(url, redirectUrl, pending.State, ct);
        _pendingAuthorization = null;
        await pendingAuthorizationStore.ClearAsync(clientId, ct);
    }

    private async Task<string> OpenAndReceiveCodeAsync(string url, string redirectUrl, string expectedState,
        CancellationToken ct)
    {
        OpenUrl(url);
        var result = await ReceiveAuthCodeAsync(redirectUrl, expectedState, ct);
        if (result.Code == null)
            throw new Exception("Authorization failed");
        if (!string.Equals(result.State, expectedState, StringComparison.Ordinal))
            throw new Exception("Authorization state mismatch");
        return result.Code;
    }

    private FormUrlEncodedContent WithClientSecret(Dictionary<string, string> form)
    {
        if (!string.IsNullOrEmpty(clientSecret))
            form["client_secret"] = clientSecret;
        return new FormUrlEncodedContent(form);
    }

    private static void OpenUrl(string url)
    {
        if (OperatingSystem.IsWindows())
            Process.Start(new ProcessStartInfo
                { FileName = "cmd", Arguments = $"/c start {url[0]}\"{url.AsSpan(1)}\"", CreateNoWindow = true });
        else if (OperatingSystem.IsLinux())
            Process.Start(new ProcessStartInfo
                { FileName = "xdg-open", Arguments = $"\"{url}\"", CreateNoWindow = true });
        else if (OperatingSystem.IsMacOS())
            Process.Start(new ProcessStartInfo { FileName = "open", Arguments = $"\"{url}\"", CreateNoWindow = true });
    }

    private static async Task<(string? Code, string? State)> ReceiveAuthCodeAsync(string redirectUrl,
        string? expectedState, CancellationToken ct)
    {
        // Запускаем локальный HTTP-сервер
        var listener = new HttpListener();
        ct.Register(() => listener.Stop());
        if (!redirectUrl.EndsWith('/'))
            redirectUrl += '/';
        listener.Prefixes.Add(redirectUrl);
        listener.Start();

        // Ждем входящий запрос
        var context = await listener.GetContextAsync();
        var request = context.Request;
        var code = request.QueryString.Get("code");
        var state = request.QueryString.Get("state");

        // A redirect with a wrong/missing state is not ours: do not hand the code to the caller.
        var stateOk = expectedState == null || string.Equals(state, expectedState, StringComparison.Ordinal);
        if (!stateOk)
            code = null;

        // Отправляем ответ клиенту
        var response = context.Response;
        var bytes = Encoding.UTF8.GetBytes(stateOk
            ? "Code received. Close this page"
            : "Authorization failed. Close this page");
        response.StatusCode = stateOk ? 200 : 400;
        response.ContentLength64 = bytes.Length;
        response.ContentEncoding = Encoding.UTF8;
        await using (var output = response.OutputStream)
        {
            await output.WriteAsync(bytes, ct);
            output.Close();
        }

        listener.Stop();

        return (code, state);
    }
}
