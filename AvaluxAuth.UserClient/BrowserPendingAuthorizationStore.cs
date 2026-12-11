using System.Text.Json;
using Avalux.Auth.UserClient.Models;
using Microsoft.JSInterop;

namespace Avalux.Auth.UserClient;

/// <summary>
/// Где именно браузерное хранилище держит ожидающий запрос авторизации.
/// </summary>
public enum BrowserStorage
{
    /// <summary>
    /// <c>sessionStorage</c>: переживает полную перезагрузку страницы и переход на внешний сайт
    /// и обратно, но привязан к вкладке и очищается при её закрытии. Рекомендуемый вариант.
    /// </summary>
    Session,

    /// <summary>
    /// <c>localStorage</c>: общий для всех вкладок и переживает перезапуск браузера.
    /// Берите, только если авторизация должна продолжаться в другой вкладке.
    /// </summary>
    Local,
}

/// <summary>
/// Хранит ожидающий авторизации запрос в браузере через JS interop. В Blazor WebAssembly
/// вызовы выполняются синхронно (<see cref="IJSInProcessRuntime" />), поэтому работает и
/// обычный синхронный <see cref="AuthClient.GetAuthorizationUrl" />; в Blazor Server
/// используйте <see cref="AuthClient.GetAuthorizationUrlAsync" />.
/// </summary>
/// <remarks>
/// Значение доступно скриптам той же origin — как и токены в хранилище
/// <see cref="ICredentialsStore" />. Запись одноразовая: клиент удаляет её после обмена кода,
/// по истечении <see cref="PendingAuthorization.Lifetime" /> или при ошибке чтения.
/// </remarks>
public sealed class BrowserPendingAuthorizationStore : IPendingAuthorizationStore
{
    /// <summary>Префикс ключа по умолчанию.</summary>
    public const string DefaultKeyPrefix = "avalux.auth.pending";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IJSRuntime _jsRuntime;
    private readonly BrowserStorage _storage;
    private readonly string _keyPrefix;

    public BrowserPendingAuthorizationStore(IJSRuntime jsRuntime, BrowserStorage storage = BrowserStorage.Session,
        string keyPrefix = DefaultKeyPrefix)
    {
        _jsRuntime = jsRuntime ?? throw new ArgumentNullException(nameof(jsRuntime));
        _storage = storage;
        _keyPrefix = string.IsNullOrWhiteSpace(keyPrefix) ? DefaultKeyPrefix : keyPrefix;
    }

    /// <inheritdoc />
    public bool IsSynchronous => _jsRuntime is IJSInProcessRuntime;

    private string StorageName => _storage == BrowserStorage.Local ? "localStorage" : "sessionStorage";

    private string GetKey(string clientId) => $"{_keyPrefix}.{clientId}";

    /// <inheritdoc />
    public async Task SaveAsync(PendingAuthorization pending, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pending);
        var json = JsonSerializer.Serialize(pending, JsonOptions);
        var key = GetKey(pending.ClientId);
        if (_jsRuntime is IJSInProcessRuntime inProcess)
        {
            inProcess.InvokeVoid($"{StorageName}.setItem", key, json);
            return;
        }

        await _jsRuntime.InvokeVoidAsync($"{StorageName}.setItem", ct, key, json);
    }

    /// <inheritdoc />
    public async Task<PendingAuthorization?> LoadAsync(string clientId, CancellationToken ct = default)
    {
        var key = GetKey(clientId);
        string? json;
        if (_jsRuntime is IJSInProcessRuntime inProcess)
            json = inProcess.Invoke<string?>($"{StorageName}.getItem", key);
        else
            json = await _jsRuntime.InvokeAsync<string?>($"{StorageName}.getItem", ct, key);

        if (string.IsNullOrEmpty(json))
            return null;

        PendingAuthorization? pending;
        try
        {
            pending = JsonSerializer.Deserialize<PendingAuthorization>(json, JsonOptions);
        }
        catch (JsonException)
        {
            // Повреждённое значение (например, от старой версии клиента) не должно ломать вход.
            await ClearAsync(clientId, ct);
            return null;
        }

        if (pending == null)
            return null;
        if (!pending.IsExpired)
            return pending;

        await ClearAsync(clientId, ct);
        return null;
    }

    /// <inheritdoc />
    public async Task ClearAsync(string clientId, CancellationToken ct = default)
    {
        var key = GetKey(clientId);
        if (_jsRuntime is IJSInProcessRuntime inProcess)
        {
            inProcess.InvokeVoid($"{StorageName}.removeItem", key);
            return;
        }

        await _jsRuntime.InvokeVoidAsync($"{StorageName}.removeItem", ct, key);
    }
}
