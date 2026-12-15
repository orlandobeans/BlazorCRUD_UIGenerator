namespace DynamicCRUD.CleanArchitecture;

/// <summary>
/// Sign-in files for the WebUI project, written once when authentication is on: a token store (localStorage), an auth
/// service that talks to the API's /api/auth endpoints and refreshes tokens, an AuthenticationStateProvider that reads the
/// JWT, a DelegatingHandler that adds the bearer token to API calls, and login, register and external sign-in pages.
/// </summary>
public static class UiAuthTemplates
{
    public static IEnumerable<(string Path, string Content)> All(string n)
    {
        var web = UiSolutionTemplates.ProjectFolder(n);
        yield return ($"{web}/Auth/AuthModels.cs", AuthModels(n));
        yield return ($"{web}/Auth/TokenStore.cs", TokenStore(n));
        yield return ($"{web}/Auth/AuthService.cs", AuthService(n));
        yield return ($"{web}/Auth/JwtAuthenticationStateProvider.cs", JwtAuthenticationStateProvider(n));
        yield return ($"{web}/Auth/AuthTokenHandler.cs", AuthTokenHandler(n));

        yield return ($"{web}/Pages/_Imports.razor", PagesImports(n));
        yield return ($"{web}/Pages/Layout/AuthLayout.razor", AuthLayout(n));
        yield return ($"{web}/Pages/Account/Login.razor", Login());
        yield return ($"{web}/Pages/Account/Register.razor", Register());
        yield return ($"{web}/Pages/Account/ExternalLogin.razor", ExternalLogin());
        yield return ($"{web}/Shared/RedirectToLogin.razor", RedirectToLogin());
    }

    static string AuthModels(string n) => $$"""
        using System.ComponentModel.DataAnnotations;

        namespace {{n}}.WebUI.Auth;

        public sealed class LoginModel
        {
            /// <summary>The email address or user name.</summary>
            [Required(ErrorMessage = "Enter your email address or user name.")]
            public string UserName { get; set; } = "";

            [Required(ErrorMessage = "Enter your password.")]
            public string Password { get; set; } = "";
        }

        public sealed class RegisterModel
        {
            [Required(ErrorMessage = "Enter your email address.")]
            [EmailAddress(ErrorMessage = "Enter a valid email address.")]
            [StringLength(256)]
            public string Email { get; set; } = "";

            [Required(ErrorMessage = "Choose a password.")]
            [StringLength(100, MinimumLength = 6, ErrorMessage = "The password must be at least 6 characters.")]
            public string Password { get; set; } = "";

            [Required(ErrorMessage = "Enter the password again.")]
            [Compare(nameof(Password), ErrorMessage = "The passwords don't match.")]
            public string ConfirmPassword { get; set; } = "";
        }

        /// <summary>The tokens the API returns after signing in or refreshing.</summary>
        public sealed record AuthTokens(string AccessToken, DateTimeOffset AccessTokenExpiresAt, string RefreshToken);

        /// <summary>What the sign-in pages offer: self-registration and the external providers configured on the API.</summary>
        public sealed record AuthOptions(bool AllowRegistration, IReadOnlyList<ExternalProvider> ExternalProviders);

        public sealed record ExternalProvider(string Name, string DisplayName);

        public sealed record AuthResult(bool Succeeded, string? Error = null)
        {
            public static AuthResult Success { get; } = new(true);
        }

        """;

    static string TokenStore(string n) => $$"""
        using System.Text.Json;
        using Microsoft.JSInterop;

        namespace {{n}}.WebUI.Auth;

        /// <summary>Keeps the signed-in user's tokens in localStorage, so a page reload stays signed in.</summary>
        public sealed class TokenStore(IJSRuntime js)
        {
            const string StorageKey = "{{n}}.auth";

            AuthTokens? _tokens;
            bool _loaded;

            /// <summary>Raised when the user signs in, the tokens are refreshed, or the user signs out.</summary>
            public event Action? Changed;

            public async ValueTask<AuthTokens?> GetAsync()
            {
                if (!_loaded)
                {
                    var json = await js.InvokeAsync<string?>("localStorage.getItem", StorageKey);
                    _tokens = Deserialize(json);
                    _loaded = true;
                }
                return _tokens;
            }

            public async ValueTask SetAsync(AuthTokens tokens)
            {
                _tokens = tokens;
                _loaded = true;
                await js.InvokeVoidAsync("localStorage.setItem", StorageKey, JsonSerializer.Serialize(tokens));
                Changed?.Invoke();
            }

            public async ValueTask ClearAsync()
            {
                _tokens = null;
                _loaded = true;
                await js.InvokeVoidAsync("localStorage.removeItem", StorageKey);
                Changed?.Invoke();
            }

            static AuthTokens? Deserialize(string? json)
            {
                if (string.IsNullOrEmpty(json)) return null;
                try
                {
                    return JsonSerializer.Deserialize<AuthTokens>(json);
                }
                catch (JsonException)
                {
                    return null;
                }
            }
        }

        """;

    static string AuthService(string n) => $$"""
        using System.Net.Http.Json;
        using {{n}}.WebUI.ApiClients;
        using Microsoft.AspNetCore.Components;

        namespace {{n}}.WebUI.Auth;

        /// <summary>
        /// Calls the API's /api/auth endpoints. Uses its own HttpClient without the token handler, so refreshing a token
        /// never goes through the handler that asked for it.
        /// </summary>
        public sealed class AuthService(NavigationManager navigation, TokenStore tokens) : IDisposable
        {
            // Refresh a little before the access token expires, so a request never leaves with a token about to lapse.
            static readonly TimeSpan RefreshMargin = TimeSpan.FromSeconds(60);

            readonly HttpClient _http = new() { BaseAddress = new Uri(navigation.BaseUri) };
            readonly SemaphoreSlim _refreshLock = new(1, 1);

            public async Task<AuthOptions> GetOptionsAsync() =>
                await _http.GetFromJsonAsync<AuthOptions>("api/auth/options") ?? new AuthOptions(false, []);

            public async Task<AuthResult> LoginAsync(LoginModel model) =>
                await SignInAsync(await _http.PostAsJsonAsync("api/auth/login", new { model.UserName, model.Password }));

            public async Task<AuthResult> RegisterAsync(RegisterModel model) =>
                await SignInAsync(await _http.PostAsJsonAsync("api/auth/register", new { model.Email, model.Password }));

            /// <summary>Swaps the one-time code from an external sign-in (Google, Microsoft) for tokens.</summary>
            public async Task<AuthResult> ExchangeExternalCodeAsync(string code) =>
                await SignInAsync(await _http.PostAsJsonAsync("api/auth/external/exchange", new { code }));

            /// <summary>A valid access token, refreshed first when it is about to expire; null when signed out.</summary>
            public async Task<string?> GetAccessTokenAsync()
            {
                var current = await tokens.GetAsync();
                if (current is null || IsFresh(current)) return current?.AccessToken;

                await _refreshLock.WaitAsync();
                try
                {
                    // Another request may have refreshed while this one waited.
                    current = await tokens.GetAsync();
                    if (current is null || IsFresh(current)) return current?.AccessToken;

                    var response = await _http.PostAsJsonAsync("api/auth/refresh", new { current.RefreshToken });
                    if (!response.IsSuccessStatusCode)
                    {
                        // The refresh token expired or was revoked: the user has to sign in again.
                        await tokens.ClearAsync();
                        return null;
                    }

                    var refreshed = await response.Content.ReadFromJsonAsync<AuthTokens>();
                    if (refreshed is null) return null;
                    await tokens.SetAsync(refreshed);
                    return refreshed.AccessToken;
                }
                finally
                {
                    _refreshLock.Release();
                }
            }

            /// <summary>Revokes the refresh token on the API and forgets the tokens here.</summary>
            public async Task LogoutAsync()
            {
                var current = await tokens.GetAsync();
                if (current is not null)
                {
                    try
                    {
                        await _http.PostAsJsonAsync("api/auth/logout", new { current.RefreshToken });
                    }
                    catch (HttpRequestException)
                    {
                        // Signed out here anyway; the refresh token expires on its own.
                    }
                }
                await tokens.ClearAsync();
            }

            /// <summary>Forgets the tokens without calling the API, for when the API has already rejected them.</summary>
            public ValueTask ForgetTokensAsync() => tokens.ClearAsync();

            /// <summary>Only paths inside this app are followed after signing in, never another site.</summary>
            public static string SafeReturnUrl(string? returnUrl) =>
                string.IsNullOrWhiteSpace(returnUrl) || returnUrl.Contains("://") || returnUrl.StartsWith('/') || returnUrl.StartsWith('\\')
                    ? ""
                    : returnUrl;

            async Task<AuthResult> SignInAsync(HttpResponseMessage response)
            {
                if (response.IsSuccessStatusCode)
                {
                    var signedIn = await response.Content.ReadFromJsonAsync<AuthTokens>();
                    if (signedIn is null) return new AuthResult(false, "The API returned no tokens.");
                    await tokens.SetAsync(signedIn);
                    return AuthResult.Success;
                }

                var error = await ApiException.FromResponseAsync(response, CancellationToken.None);
                var message = error.Errors.Count > 0
                    ? string.Join(" ", error.Errors.Values.SelectMany(messages => messages))
                    : error.Detail ?? error.Title;
                return new AuthResult(false, message);
            }

            static bool IsFresh(AuthTokens tokens) => tokens.AccessTokenExpiresAt - RefreshMargin > DateTimeOffset.UtcNow;

            public void Dispose()
            {
                _http.Dispose();
                _refreshLock.Dispose();
            }
        }

        """;

    static string JwtAuthenticationStateProvider(string n) => $$"""
        using System.Security.Claims;
        using System.Text;
        using System.Text.Json;
        using Microsoft.AspNetCore.Components.Authorization;

        namespace {{n}}.WebUI.Auth;

        /// <summary>
        /// The signed-in user, read from the claims in the JWT access token. The UI only displays them; the API checks the
        /// token's signature on every request.
        /// </summary>
        public sealed class JwtAuthenticationStateProvider : AuthenticationStateProvider, IDisposable
        {
            static readonly AuthenticationState Anonymous = new(new ClaimsPrincipal(new ClaimsIdentity()));

            readonly AuthService _auth;
            readonly TokenStore _tokens;

            public JwtAuthenticationStateProvider(AuthService auth, TokenStore tokens)
            {
                _auth = auth;
                _tokens = tokens;
                _tokens.Changed += OnTokensChanged;
            }

            public override async Task<AuthenticationState> GetAuthenticationStateAsync()
            {
                // Also refreshes an expired access token, for example after the page was reloaded the next day.
                var accessToken = await _auth.GetAccessTokenAsync();
                if (accessToken is null) return Anonymous;

                var claims = ReadClaims(accessToken);
                return claims.Count == 0
                    ? Anonymous
                    : new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(claims, "jwt", "name", "role")));
            }

            void OnTokensChanged() => NotifyAuthenticationStateChanged(GetAuthenticationStateAsync());

            static List<Claim> ReadClaims(string jwt)
            {
                var parts = jwt.Split('.');
                if (parts.Length != 3) return [];

                try
                {
                    var payload = parts[1].Replace('-', '+').Replace('_', '/');
                    payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
                    using var document = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));

                    var claims = new List<Claim>();
                    foreach (var property in document.RootElement.EnumerateObject())
                    {
                        if (property.Value.ValueKind == JsonValueKind.Array)
                        {
                            claims.AddRange(property.Value.EnumerateArray().Select(value => new Claim(property.Name, value.ToString())));
                        }
                        else
                        {
                            claims.Add(new Claim(property.Name, property.Value.ToString()));
                        }
                    }
                    return claims;
                }
                catch (Exception exception) when (exception is FormatException or JsonException)
                {
                    return [];
                }
            }

            public void Dispose() => _tokens.Changed -= OnTokensChanged;
        }

        """;

    static string AuthTokenHandler(string n) => $$"""
        using System.Net;
        using System.Net.Http.Headers;

        namespace {{n}}.WebUI.Auth;

        /// <summary>
        /// Adds the signed-in user's access token to every API call, refreshing it first when it is about to expire.
        /// A 401 means the session is over, so the tokens are dropped and the app shows the sign-in page.
        /// </summary>
        public sealed class AuthTokenHandler(AuthService auth) : DelegatingHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var accessToken = await auth.GetAccessTokenAsync();
                if (accessToken is not null)
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                }

                var response = await base.SendAsync(request, cancellationToken);
                if (response.StatusCode == HttpStatusCode.Unauthorized && accessToken is not null)
                {
                    await auth.ForgetTokensAsync();
                }
                return response;
            }
        }

        """;

    static string PagesImports(string n) => $$"""
        @* Every page needs a signed-in user. Pages that don't (sign-in, register) add [AllowAnonymous]. *@
        @using Microsoft.AspNetCore.Authorization
        @using Microsoft.AspNetCore.Components.Authorization
        @using {{n}}.WebUI.Auth
        @attribute [Authorize]

        """;

    static string AuthLayout(string n) => $$"""
        @* Layout for the sign-in pages: the app's theme and logo, without the sidebar and header. *@
        @inherits LayoutComponentBase
        @inject LayoutState Layout

        <MudThemeProvider Theme="CustomTheme.Default" IsDarkMode="Layout.IsDarkMode" />
        <MudPopoverProvider />
        <MudDialogProvider />
        <MudSnackbarProvider />

        <div class="bg-background" data-mode="@(Layout.IsDarkMode ? "dark" : "light")"
             style="min-height: 100vh; display: flex; align-items: center; justify-content: center; padding: 1.5rem;">
            <div style="width: 100%; max-width: 420px;">
                <div style="display: flex; align-items: center; justify-content: center; gap: 0.75rem; margin-bottom: 1.5rem;">
                    <img src="toggle-logo.png" alt="logo" style="height: 36px;" />
                    <MudText Typo="Typo.h5" Class="font-semibold">{{n}}</MudText>
                </div>
                @Body
            </div>
        </div>

        """;

    static string Login() => """
        @page "/login"
        @layout AuthLayout
        @attribute [AllowAnonymous]
        @inject AuthService Auth
        @inject NavigationManager Navigation

        <PageTitle>Sign in</PageTitle>

        <MudCard Outlined="true">
            <MudCardContent>
                <MudText Typo="Typo.h6">Sign in</MudText>
                <MudText Typo="Typo.body2" Class="text-muted mb-4">Use your email address or user name, and your password.</MudText>

                @if (_error is not null)
                {
                    <MudAlert Severity="Severity.Error" Dense="true" Class="mb-3">@_error</MudAlert>
                }

                <EditForm Model="_model" OnValidSubmit="SubmitAsync">
                    <DataAnnotationsValidator />
                    <MudTextField @bind-Value="_model.UserName" For="@(() => _model.UserName)" Label="Email or user name"
                                  Variant="Variant.Outlined" Margin="Margin.Dense" Class="mb-3" autocomplete="username" />
                    <MudTextField @bind-Value="_model.Password" For="@(() => _model.Password)" Label="Password" InputType="InputType.Password"
                                  Variant="Variant.Outlined" Margin="Margin.Dense" Class="mb-3" autocomplete="current-password" />
                    <MudButton ButtonType="ButtonType.Submit" Variant="Variant.Filled" Color="Color.Primary" FullWidth="true" Disabled="_busy">
                        @if (_busy)
                        {
                            <MudProgressCircular Size="Size.Small" Indeterminate="true" Class="mr-2" />
                        }
                        Sign in
                    </MudButton>
                </EditForm>

                @if (_options is { ExternalProviders.Count: > 0 })
                {
                    <MudDivider Class="my-4" />
                    @foreach (var provider in _options.ExternalProviders)
                    {
                        <MudButton Variant="Variant.Outlined" FullWidth="true" Class="mb-2" StartIcon="@ProviderIcon(provider.Name)"
                                   OnClick="@(() => SignInWith(provider.Name))">
                            Continue with @provider.DisplayName
                        </MudButton>
                    }
                }

                @if (_options?.AllowRegistration == true)
                {
                    <MudText Typo="Typo.body2" Align="Align.Center" Class="mt-4">
                        No account yet? <MudLink Href="@RegisterHref">Create one</MudLink>
                    </MudText>
                }
            </MudCardContent>
        </MudCard>

        @code {
            [SupplyParameterFromQuery] public string? ReturnUrl { get; set; }
            [SupplyParameterFromQuery] public string? Error { get; set; }

            readonly LoginModel _model = new();
            AuthOptions? _options;
            string? _error;
            bool _busy;

            string RegisterHref => $"register?returnUrl={Uri.EscapeDataString(AuthService.SafeReturnUrl(ReturnUrl))}";

            protected override async Task OnInitializedAsync()
            {
                _error = Error;
                try
                {
                    _options = await Auth.GetOptionsAsync();
                }
                catch (HttpRequestException)
                {
                    // Without the options the page still offers email and password sign-in.
                }
            }

            async Task SubmitAsync()
            {
                _busy = true;
                _error = null;
                var result = await Auth.LoginAsync(_model);
                _busy = false;

                if (result.Succeeded)
                {
                    Navigation.NavigateTo(AuthService.SafeReturnUrl(ReturnUrl));
                }
                else
                {
                    _error = result.Error;
                }
            }

            // External sign-in leaves the app (to Google or Microsoft), so it is a full page load, not Blazor navigation.
            void SignInWith(string provider) => Navigation.NavigateTo(
                $"api/auth/external/{Uri.EscapeDataString(provider)}?returnUrl={Uri.EscapeDataString(AuthService.SafeReturnUrl(ReturnUrl))}",
                forceLoad: true);

            static string ProviderIcon(string provider) => provider switch
            {
                "Google" => Icons.Custom.Brands.Google,
                "Microsoft" => Icons.Custom.Brands.Microsoft,
                _ => Icons.Material.Filled.Login,
            };
        }

        """;

    static string Register() => """
        @page "/register"
        @layout AuthLayout
        @attribute [AllowAnonymous]
        @inject AuthService Auth
        @inject NavigationManager Navigation

        <PageTitle>Create account</PageTitle>

        <MudCard Outlined="true">
            <MudCardContent>
                <MudText Typo="Typo.h6">Create account</MudText>
                <MudText Typo="Typo.body2" Class="text-muted mb-4">You are signed in as soon as the account is created.</MudText>

                @if (_error is not null)
                {
                    <MudAlert Severity="Severity.Error" Dense="true" Class="mb-3">@_error</MudAlert>
                }

                <EditForm Model="_model" OnValidSubmit="SubmitAsync">
                    <DataAnnotationsValidator />
                    <MudTextField @bind-Value="_model.Email" For="@(() => _model.Email)" Label="Email" InputType="InputType.Email"
                                  Variant="Variant.Outlined" Margin="Margin.Dense" Class="mb-3" autocomplete="username" />
                    <MudTextField @bind-Value="_model.Password" For="@(() => _model.Password)" Label="Password" InputType="InputType.Password"
                                  Variant="Variant.Outlined" Margin="Margin.Dense" Class="mb-3" autocomplete="new-password"
                                  HelperText="At least 6 characters, with an upper-case letter, a lower-case letter, a digit and a symbol." />
                    <MudTextField @bind-Value="_model.ConfirmPassword" For="@(() => _model.ConfirmPassword)" Label="Confirm password"
                                  InputType="InputType.Password" Variant="Variant.Outlined" Margin="Margin.Dense" Class="mb-3"
                                  autocomplete="new-password" />
                    <MudButton ButtonType="ButtonType.Submit" Variant="Variant.Filled" Color="Color.Primary" FullWidth="true" Disabled="_busy">
                        @if (_busy)
                        {
                            <MudProgressCircular Size="Size.Small" Indeterminate="true" Class="mr-2" />
                        }
                        Create account
                    </MudButton>
                </EditForm>

                <MudText Typo="Typo.body2" Align="Align.Center" Class="mt-4">
                    Already have an account? <MudLink Href="@LoginHref">Sign in</MudLink>
                </MudText>
            </MudCardContent>
        </MudCard>

        @code {
            [SupplyParameterFromQuery] public string? ReturnUrl { get; set; }

            readonly RegisterModel _model = new();
            string? _error;
            bool _busy;

            string LoginHref => $"login?returnUrl={Uri.EscapeDataString(AuthService.SafeReturnUrl(ReturnUrl))}";

            async Task SubmitAsync()
            {
                _busy = true;
                _error = null;
                var result = await Auth.RegisterAsync(_model);
                _busy = false;

                if (result.Succeeded)
                {
                    Navigation.NavigateTo(AuthService.SafeReturnUrl(ReturnUrl));
                }
                else
                {
                    _error = result.Error;
                }
            }
        }

        """;

    static string ExternalLogin() => """
        @page "/login/external"
        @layout AuthLayout
        @attribute [AllowAnonymous]
        @inject AuthService Auth
        @inject NavigationManager Navigation

        <PageTitle>Signing in</PageTitle>

        <MudCard Outlined="true">
            <MudCardContent>
                @if (_error is null)
                {
                    <div class="d-flex align-center gap-3">
                        <MudProgressCircular Size="Size.Small" Indeterminate="true" />
                        <MudText>Signing you in...</MudText>
                    </div>
                }
                else
                {
                    <MudAlert Severity="Severity.Error" Dense="true" Class="mb-3">@_error</MudAlert>
                    <MudButton Href="login" Variant="Variant.Text" Color="Color.Primary">Back to sign in</MudButton>
                }
            </MudCardContent>
        </MudCard>

        @code {
            [SupplyParameterFromQuery] public string? ReturnUrl { get; set; }

            string? _error;

            protected override async Task OnInitializedAsync()
            {
                // The API passes a one-time code in the fragment, which browsers never send to a server or log.
                var fragment = new Uri(Navigation.Uri).Fragment.TrimStart('#');
                var code = fragment.Split('&')
                    .Select(part => part.Split('=', 2))
                    .Where(pair => pair.Length == 2 && pair[0] == "code")
                    .Select(pair => Uri.UnescapeDataString(pair[1]))
                    .FirstOrDefault();

                if (string.IsNullOrEmpty(code))
                {
                    _error = "The sign-in link is missing its code. Please sign in again.";
                    return;
                }

                var result = await Auth.ExchangeExternalCodeAsync(code);
                if (result.Succeeded)
                {
                    Navigation.NavigateTo(AuthService.SafeReturnUrl(ReturnUrl), replace: true);
                }
                else
                {
                    _error = result.Error;
                }
            }
        }

        """;

    static string RedirectToLogin() => """
        @* Shown by App.razor for a page that needs a signed-in user: goes to the sign-in page and comes back afterwards. *@
        @inject NavigationManager Navigation

        @code {
            protected override void OnInitialized()
            {
                var returnUrl = Navigation.ToBaseRelativePath(Navigation.Uri);
                Navigation.NavigateTo(
                    string.IsNullOrEmpty(returnUrl) ? "login" : $"login?returnUrl={Uri.EscapeDataString(returnUrl)}",
                    replace: true);
            }
        }

        """;
}
