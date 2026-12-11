using System.Diagnostics.CodeAnalysis;
using System.Runtime.Versioning;
using Avalux.Auth.UserClient.Models;

namespace Avalux.Auth.UserClient;

public interface IAuthClient
{
    public UserCredentials? Credentials { get; }

    /// <summary>
    /// True, если клиент авторизован
    /// </summary>
    public bool IsAuthenticated { get; }

    /// <summary>
    /// Токен доступа. Может быть использован для запросов к API Avalux Auth и к
    /// Вашему API, если используется авторизация через Avalux Auth.
    /// </summary>
    [NotNullIfNotNull(nameof(Credentials))]
    public string? AccessToken { get; }

    /// <summary>
    /// Получение ссылки для авторизации через один из провайдеров.
    /// Не проверяет существование провайдера, но для успешной авторизации
    /// он должен быть подключен через интерфейс администратора.
    /// Далее нужно открыть ссылку в браузере, дождаться редиректа на <c>redirectUrl</c>,
    /// получить код (query-параметр <c>code</c>) и вызвать метод <c>GetTokenAsync</c>
    /// </summary>
    /// <param name="provider">Строковый идентификатор провайдера. Например: <c>google</c>, <c>yandex</c>, <c>github</c></param>
    /// <param name="redirectUrl">Url, на который будет перенаправлен пользователь после авторизации в провайдере</param>
    /// <returns>URL для открытия в браузере. Метод генерирует PKCE S256 verifier и <c>state</c> и сохраняет их
    /// в <see cref="IPendingAuthorizationStore"/>; обмен кода (<c>GetTokenAsync</c>) может выполнять другой
    /// экземпляр клиента, если хранилище переживает перезагрузку страницы.</returns>
    /// <exception cref="InvalidOperationException">Хранилище умеет сохранять только асинхронно;
    /// используйте <see cref="GetAuthorizationUrlAsync"/>.</exception>
    public string GetAuthorizationUrl(string provider, string redirectUrl);

    /// <summary>
    /// Асинхронный вариант <see cref="GetAuthorizationUrl"/>. Нужен браузерным приложениям
    /// (Blazor Server, WebView без синхронного JS interop), где сохранение verifier требует
    /// ожидания, а также когда хранилище не умеет работать синхронно.
    /// После перехода на страницу провайдера и обратно verifier остаётся в
    /// <see cref="IPendingAuthorizationStore"/>, поэтому вход можно завершить на новом
    /// экземпляре клиента (например, в Blazor WebAssembly после полной перезагрузки).
    /// </summary>
    /// <param name="provider">Строковый идентификатор провайдера. Например: <c>google</c>, <c>yandex</c>, <c>github</c></param>
    /// <param name="redirectUrl">Url, на который будет перенаправлен пользователь после авторизации в провайдере</param>
    /// <param name="ct">CancellationToken</param>
    /// <returns>URL для открытия в браузере</returns>
    public Task<string> GetAuthorizationUrlAsync(string provider, string redirectUrl, CancellationToken ct = default)
        => Task.FromResult(GetAuthorizationUrl(provider, redirectUrl));

    /// <summary>
    /// Получение ссылки для гостевого (анонимного) входа: пользователь попадает на сайт, ничего
    /// не вводя, но получает аккаунт, привязанный к браузеру. Приложение должно разрешать
    /// гостевой вход — в админке к нему подключён провайдер «Анонимный пользователь»; иначе
    /// сервер вернёт страницу <c>403</c>.
    /// </summary>
    /// <remarks>
    /// Ссылку нужно открывать обычным переходом браузера (top-level navigation), а не запросом
    /// <c>HttpClient</c>/<c>fetch</c>: сервер отвечает редиректом на <c>redirectUrl</c> с
    /// <c>code</c> и ставит cookie-привязку к браузеру. Клиент cookie не хранит и не читает —
    /// это делает браузер; для Blazor WebAssembly достаточно
    /// <see cref="BrowserPendingAuthorizationStore"/>, чтобы verifier пережил перезагрузку
    /// страницы после редиректа, а обмен кода cookie не требует.
    /// Дальше код обменивается обычным <see cref="GetTokenAsync"/>.
    /// </remarks>
    /// <param name="redirectUrl">Url, на который сервер вернёт пользователя с кодом</param>
    /// <returns>URL для открытия в браузере. Метод генерирует PKCE S256 verifier и <c>state</c>
    /// и сохраняет их в <see cref="IPendingAuthorizationStore"/>.</returns>
    /// <exception cref="InvalidOperationException">Хранилище умеет сохранять только асинхронно;
    /// используйте <see cref="GetAnonymousAuthorizationUrlAsync"/>.</exception>
    public string GetAnonymousAuthorizationUrl(string redirectUrl);

    /// <summary>
    /// Асинхронный вариант <see cref="GetAnonymousAuthorizationUrl"/>. Нужен браузерным
    /// приложениям, где сохранение verifier требует ожидания (Blazor Server, асинхронный
    /// JS interop), а также когда хранилище не умеет работать синхронно.
    /// После перезагрузки страницы вход можно завершить на новом экземпляре клиента:
    /// ожидающий запрос лежит в <see cref="IPendingAuthorizationStore"/>.
    /// </summary>
    /// <param name="redirectUrl">Url, на который сервер вернёт пользователя с кодом</param>
    /// <param name="ct">CancellationToken</param>
    /// <returns>URL для открытия в браузере</returns>
    public Task<string> GetAnonymousAuthorizationUrlAsync(string redirectUrl, CancellationToken ct = default)
        => Task.FromResult(GetAnonymousAuthorizationUrl(redirectUrl));

    /// <summary>
    /// Получение ссылки для авторизации и линковки нового аккаунта к старым.
    /// Не проверяет существование провайдера, но для успешной авторизации
    /// он должен быть подключен через интерфейс администратора.
    /// Далее нужно открыть ссылку в браузере и дождаться редиректа на <c>redirectUrl</c>.
    /// Требует, чтобы текущий клиент был авторизован.
    /// Обменивать полученный код на новый токен необязательно.
    /// </summary>
    /// <param name="provider">Строковый идентификатор провайдера. Например: <c>google</c>, <c>yandex</c>, <c>github</c></param>
    /// <param name="redirectUrl">Url, на который будет перенаправлен пользователь после авторизации в провайдере</param>
    /// <param name="ct">CancellationToken</param>
    /// <returns></returns>
    public Task<string> GetLinkUrl(string provider, string redirectUrl, CancellationToken ct = default);

    /// <summary>
    /// Завершение авторизации. Авторизует текущий клиент.
    /// Verifier берётся из <see cref="IPendingAuthorizationStore"/>, поэтому в браузере метод
    /// можно вызывать после полной перезагрузки страницы (в том числе на новом экземпляре клиента).
    /// </summary>
    /// <param name="code">Код авторизации (query-параметр <c>code</c>)</param>
    /// <param name="ct">CancellationToken</param>
    /// <returns>Пара токенов (доступа + обновления) и время, до которого действителен токен доступа</returns>
    /// <exception cref="InvalidOperationException">Метод вызван без предварительного <c>GetAuthorizationUrl</c>.</exception>
    [MemberNotNull(nameof(Credentials))]
    public Task<UserCredentials> GetTokenAsync(string code, CancellationToken ct = default);

    /// <summary>
    /// Обмен токена обновления на новую пару токенов. Старый токен обновления перестанет действовать.
    /// Старый токен доступа (если был актуален) продолжит действовать до конца срока.
    /// </summary>
    /// <param name="refreshToken">Токен обновления</param>
    /// <param name="ct">CancellationToken</param>
    /// <returns>Пара токенов (доступа + обновления) и время, до которого действителен токен доступа</returns>
    public Task<UserCredentials> RefreshTokenAsync(string refreshToken, CancellationToken ct = default);

    /// <summary>
    /// Обмен токена обновления на новую пару токенов.
    /// Если токен обновления будет активен еще хотя бы минуту, ничего не делает и возвращает параметр <c>credentials</c>.
    /// Старый токен обновления перестанет действовать.
    /// </summary>
    /// <param name="credentials">Данные авторизации пользователя</param>
    /// <param name="force">Следует ли выполнить обновление несмотря на то, что токен доступа еще действует. По умолчанию <c>false</c></param>
    /// <param name="ct">CancellationToken</param>
    /// <returns>Пара токенов (доступа + обновления) и время, до которого действителен токен доступа</returns>
    public Task<UserCredentials> RefreshTokenAsync(UserCredentials credentials, bool force = false,
        CancellationToken ct = default);

    /// <summary>
    /// Обмен токена обновления на новую пару токенов.
    /// Требует, чтобы текущий клиент был авторизован.
    /// Если токен обновления будет активен еще хотя бы минуту, ничего не делает и возвращает параметр <c>credentials</c>.
    /// Старый токен обновления перестанет действовать.
    /// Если метод выполнен успешно, клиент гарантированно будет авторизован.
    /// </summary>
    /// <param name="force">Следует ли выполнить обновление несмотря на то, что токен доступа еще действует. По умолчанию <c>false</c></param>
    /// <param name="ct">CancellationToken</param>
    /// <returns>Пара токенов (доступа + обновления) и время, до которого действителен токен доступа</returns>
    [MemberNotNull(nameof(Credentials))]
    public Task<UserCredentials> RefreshTokenAsync(bool force = false, CancellationToken ct = default);

    /// <summary>
    /// Отзыв токена обновления.
    /// После этого токен обновления перестанет действовать.
    /// Связанный токен доступа (если был актуален) продолжит действовать до конца срока.
    /// </summary>
    /// <param name="refreshToken">Токен обновления</param>
    /// <param name="ct">CancellationToken</param>
    /// <returns></returns>
    public Task RevokeTokenAsync(string refreshToken, CancellationToken ct = default);

    /// <summary>
    /// Отзыв токена обновления.
    /// После этого токен обновления перестанет действовать.
    /// Связанный токен доступа (если был актуален) продолжит действовать до конца срока.
    /// </summary>
    /// <param name="credentials">Данные авторизации пользователя</param>
    /// <param name="ct">CancellationToken</param>
    /// <returns></returns>
    public Task RevokeTokenAsync(UserCredentials credentials, CancellationToken ct = default);

    /// <summary>
    /// Отзыв токена обновления.
    /// После этого токен обновления перестанет действовать.
    /// Авторизация текущего клиента будет снята.
    /// Если клиент не авторизован, не делает ничего.
    /// </summary>
    /// <param name="ct">CancellationToken</param>
    /// <returns></returns>
    public Task RevokeTokenAsync(CancellationToken ct = default);

    /// <summary>
    /// Получение информации о пользователе: ID, список аккаунтов и подписок.
    /// Требует, чтобы текущий клиент был авторизован.
    /// </summary>
    /// <param name="ct">CancellationToken</param>
    /// <returns>UserInfo</returns>
    public Task<UserInfo> GetUserInfoAsync(CancellationToken ct = default);

    /// <summary>
    /// Получение токена доступа провайдера.
    /// Требует, чтобы текущий клиент был авторизован.
    /// Для провайдера должно быть включено сохранение токенов в интерфейсе администратора.
    /// </summary>
    /// <param name="provider">Строковый идентификатор провайдера. Например: <c>google</c>, <c>yandex</c>, <c>github</c></param>
    /// <param name="ct">CancellationToken</param>
    /// <returns><c>AccountCredentials</c> - токен доступа и время, до которого актуален</returns>
    public Task<AccountCredentials> GetAccountCredentialsAsync(string provider, CancellationToken ct = default);

    /// <summary>
    /// Полный процесс авторизации для десктопного или консольного приложения.
    /// </summary>
    /// <param name="provider">Строковый идентификатор провайдера. Например: <c>google</c>, <c>yandex</c>, <c>github</c></param>
    /// <param name="redirectUrl">Url для приема кода авторизации. Должен быть <c>http://localhost:{port}</c></param>
    /// <param name="ct"></param>
    /// <returns>CancellationToken</returns>
    [SupportedOSPlatform("Windows")]
    [SupportedOSPlatform("Linux")]
    [SupportedOSPlatform("Macos")]
    public Task<UserCredentials> AuthorizeInstalledAsync(string provider, string redirectUrl, CancellationToken ct = default);

    /// <summary>
    /// Полный процесс гостевого входа для десктопного или консольного приложения:
    /// открывает браузер на гостевом endpoint, принимает код на <c>redirectUrl</c> и меняет
    /// его на токены. Cookie браузера клиенту не нужны и никуда не сохраняются: дальше аккаунт
    /// живёт на сохранённом refresh-токене. Если браузер не сохранил привязку, сервер создаст
    /// нового гостя — прежний остаётся доступен по своему refresh-токену.
    /// </summary>
    /// <param name="redirectUrl">Url для приема кода авторизации. Должен быть <c>http://localhost:{port}</c></param>
    /// <param name="ct">CancellationToken</param>
    /// <returns>Пара токенов (доступа + обновления) и время, до которого действителен токен доступа</returns>
    [SupportedOSPlatform("Windows")]
    [SupportedOSPlatform("Linux")]
    [SupportedOSPlatform("Macos")]
    public Task<UserCredentials> AuthorizeAnonymousInstalledAsync(string redirectUrl,
        CancellationToken ct = default);

    /// <summary>
    /// Полный процесс добавления аккаунта для десктопного или консольного приложения.
    /// </summary>
    /// <param name="provider">Строковый идентификатор провайдера. Например: <c>google</c>, <c>yandex</c>, <c>github</c></param>
    /// <param name="redirectUrl">Url для приема кода авторизации. Должен быть <c>http://localhost:{port}</c></param>
    /// <param name="ct"></param>
    /// <returns>CancellationToken</returns>
    [SupportedOSPlatform("Windows")]
    [SupportedOSPlatform("Linux")]
    [SupportedOSPlatform("Macos")]
    public Task LinkInstalledAsync(string provider, string redirectUrl, CancellationToken ct = default);
}