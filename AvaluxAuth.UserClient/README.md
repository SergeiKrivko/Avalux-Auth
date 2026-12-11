# Avalux.Auth.UserClient

Клиент API Avalux Auth для интерфейсных приложений, использующих Avalux Auth.

## PKCE

Начиная с 1.4.0 клиент использует PKCE (S256) и `state` для installed-приложений:
`GetAuthorizationUrl`/`GetLinkUrl` генерируют verifier и state, поэтому обмен кода
(`GetTokenAsync`) привязан к PKCE verifier. Сервер Avalux Auth требует PKCE для публичных
клиентов (SPA и десктоп-приложения), поэтому клиенты старее 1.4.0 после обновления сервера
не смогут завершить вход.

## 1.5.0: verifier переживает перезагрузку страницы

В браузере переход на страницу провайдера и обратно — это полная перезагрузка приложения.
В Blazor WebAssembly (и Blazor Server) экземпляр `AuthClient` создаётся заново, поэтому verifier,
который в 1.4.0 жил только в памяти, терялся и `GetTokenAsync` падал с
`GetAuthorizationUrl must be called before GetTokenAsync`.

Теперь ожидающий запрос (`state`, PKCE verifier, `redirect_uri`) хранится в
`IPendingAuthorizationStore`:

* `InMemoryPendingAuthorizationStore` — по умолчанию; подходит десктопным и консольным
  приложениям, где код обменивается в том же процессе.
* `BrowserPendingAuthorizationStore` — `sessionStorage` (по умолчанию) или `localStorage`
  через JS interop. `sessionStorage` переживает переход на внешний сайт и обратно,
  но привязан к вкладке и очищается при её закрытии.

Запись одноразовая: клиент удаляет её после обмена кода, по истечении часа или при
повреждённом значении.

### Blazor WebAssembly

```csharp
builder.Services.AddScoped<IPendingAuthorizationStore>(sp =>
    new BrowserPendingAuthorizationStore(sp.GetRequiredService<IJSRuntime>()));
builder.Services.AddScoped<IAuthClient>(sp => new AuthClient(
    Config.AuthApiUrl,
    Config.AuthClientId,
    Config.AuthClientSecret,
    sp.GetRequiredService<ICredentialsStore>(),
    sp.GetRequiredService<IPendingAuthorizationStore>()));
```

`IJSRuntime` в Blazor зарегистрирован, поэтому `BrowserPendingAuthorizationStore`
создаётся контейнером. В WebAssembly JS interop синхронный, так что существующий вызов
`GetAuthorizationUrl` продолжает работать без изменений. Для Blazor Server, где JS interop
асинхронный, используйте `GetAuthorizationUrlAsync` — синхронный метод в этом случае
бросает `InvalidOperationException` с понятным сообщением.

`localStorage` выбирается явно: `new BrowserPendingAuthorizationStore(js, BrowserStorage.Local)`.
Он общий для вкладок, поэтому параллельные входы в разных вкладках будут перезаписывать
друг друга — берите его, только если это осознанное требование.

## 1.6.0: гостевой вход

Посетитель без авторизации может сразу получить аккаунт, привязанный к браузеру
(R-03 в `SECURITY-AUDIT.md`). Приложению для этого нужно только подключить в админке
провайдер «Анонимный пользователь»; без него сервер ответит страницей `403`.

```csharp
// Сайт / Blazor WebAssembly: получить URL и открыть его переходом браузера.
var url = await authClient.GetAnonymousAuthorizationUrlAsync(redirectUrl, ct);
NavigationManager.NavigateTo(url, forceLoad: true);

// Десктоп / консоль: всё сразу — открыть браузер, принять код на redirectUrl, обменять его.
var credentials = await authClient.AuthorizeAnonymousInstalledAsync("http://localhost:54321/");
```

После получения `code` на `redirectUrl` вызывается обычный `GetTokenAsync(code)`; в Blazor
WebAssembly это работает после полной перезагрузки страницы, если ожидающий запрос лежит в
`BrowserPendingAuthorizationStore` (см. раздел 1.5.0). Признак гостя:

```csharp
var user = await authClient.GetUserInfoAsync();
if (user.IsAnonymous) { /* предложить привязать аккаунт */ }
```

### Что с cookie

Клиент **не хранит и не читает cookie**: привязку к браузеру ставит сам сервер
(`HttpOnly`, `Secure`, `SameSite=Lax`, `Path=/api/v1/auth/anonymous`), а хранит и отправляет
её браузер. Обмен кода на токены cookie не требует.

* **Blazor WebAssembly.** Всё работает само собой при одном условии: URL открывается
  переходом браузера (`NavigateTo(..., forceLoad: true)`) или редиректом, а не запросом
  `HttpClient`/`fetch`. При top-level переходе браузер сохраняет `Set-Cookie` с домена
  авторизации и позже отправит его сам, поэтому повторный гостевой вход в том же браузере
  вернёт того же гостя. При `fetch` браузер не отдаст `Location`/`Set-Cookie` странице,
  а `SameSite=Lax` не отправит cookie в cross-site подзапросе — поток просто не завершится.
  Отдельно ничего настраивать не нужно; cookie не видна JavaScript (и не должна).
* **Десктоп / консоль.** Браузер, который открыл `AuthorizeAnonymousInstalledAsync`,
  сохранит cookie у себя — клиенту она не нужна: аккаунт дальше живёт на сохранённом
  refresh-токене. Если браузер привязку потерял (другой браузер, очистка cookie), сервер
  создаст нового гостя; прежний остаётся доступен по своему refresh-токену.

Привязка cookie действует, только пока у пользователя нет аккаунта реального провайдера:
после линковки (`GetLinkUrl("password"/"google"/…)`) тот же браузер получит нового гостя, а не
сессию привязанного аккаунта — это защита для общего компьютера.

## Остальное

`GetAuthorizationUrl`/`GetAuthorizationUrlAsync`/`GetAnonymousAuthorizationUrl`/
`GetAnonymousAuthorizationUrlAsync`/`GetLinkUrl` сохраняют ожидающий запрос;
`GetTokenAsync` забирает его из хранилища и удаляет (в том числе при ошибке обмена), поэтому
повторно использовать verifier нельзя. Произвольное хранилище можно реализовать через
`IPendingAuthorizationStore` (например, настройки приложения или защищённое хранилище ОС).
