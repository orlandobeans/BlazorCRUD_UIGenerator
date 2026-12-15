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

        yield return (AppRolesPath(n), AppRoles(n));
        yield return ($"{web}/Pages/Admin/UserRoles.razor", UserRolesPage());

        yield return ($"{web}/Pages/_Imports.razor", PagesImports(n));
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

        /// <summary>The API doesn't answer at its configured address (ApiAddress), usually because the WebApi project isn't running.</summary>
        public sealed class ApiUnavailableException(Uri apiAddress, Exception? inner = null) : Exception(
            $"Can't reach the API at {apiAddress}. Start the {{n}}.WebApi project (its http profile), or set ApiBaseAddress " +
            "in wwwroot/appsettings.Development.json to where it runs.", inner);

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

        namespace {{n}}.WebUI.Auth;

        /// <summary>
        /// Calls the API's /api/auth endpoints. Uses its own HttpClient without the token handler, so refreshing a token
        /// never goes through the handler that asked for it.
        /// </summary>
        public sealed class AuthService(ApiAddress api, TokenStore tokens) : IDisposable
        {
            // Refresh a little before the access token expires, so a request never leaves with a token about to lapse.
            static readonly TimeSpan RefreshMargin = TimeSpan.FromSeconds(60);

            readonly HttpClient _http = new() { BaseAddress = api.BaseAddress };
            readonly SemaphoreSlim _refreshLock = new(1, 1);

            /// <summary>What the sign-in page offers. Throws <see cref="ApiUnavailableException"/> when the API isn't there.</summary>
            public async Task<AuthOptions> GetOptionsAsync()
            {
                try
                {
                    using var response = await _http.GetAsync("api/auth/options");
                    // A host without the API answers with the app's index.html (or an error), not JSON.
                    if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType != "application/json")
                    {
                        throw new ApiUnavailableException(api.BaseAddress);
                    }
                    return await response.Content.ReadFromJsonAsync<AuthOptions>() ?? new AuthOptions(false, []);
                }
                catch (HttpRequestException exception)
                {
                    throw new ApiUnavailableException(api.BaseAddress, exception);
                }
            }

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

    /// <summary>Present once the UI hides what the user's roles don't allow; list pages then use it.</summary>
    public static string AppRolesPath(string n) => $"{UiSolutionTemplates.ProjectFolder(n)}/Auth/AppRoles.cs";

    static string AppRoles(string n) => $$"""
        using System.Security.Claims;

        namespace {{n}}.WebUI.Auth;

        /// <summary>
        /// Who may change what, as the API's src/{{n}}.WebApi/Infrastructure/AppRoles.cs decides; used here only to hide
        /// buttons the API would refuse. Keep the two in step. A list is roles separated by commas.
        /// </summary>
        public static class AppRoles
        {
            public const string Admin = "Admin";
            public const string Editor = "Editor";

            /// <summary>May add and edit records.</summary>
            public const string Editors = Admin + "," + Editor;

            /// <summary>May delete records.</summary>
            public const string Deleters = Admin;

            /// <summary>May change the users table and assign roles (the Users and roles page).</summary>
            public const string UserManagers = Admin;

            /// <summary>Whether the user has any of the roles in the list.</summary>
            public static bool IsIn(ClaimsPrincipal user, string roles) =>
                roles.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Any(user.IsInRole);
        }

        """;

    static string UserRolesPage() => """
        @page "/admin/users"
        @attribute [Authorize(Roles = AppRoles.UserManagers)]
        @inject HttpClient Http
        @inject ISnackbar Snackbar

        <PageTitle>Users and roles</PageTitle>

        <MudContainer MaxWidth="MaxWidth.Large" Class="mt-4">
            <div class="mb-6">
                <MudText Typo="Typo.h4" Class="font-semibold">Users and roles</MudText>
                <MudText Typo="Typo.body1" Class="text-muted">
                    Everyone signed in can view. Editors can also add and edit; admins can also delete, change users and
                    assign roles here. A change applies when that person's sign-in next refreshes (within 15 minutes).
                </MudText>
            </div>

            <MudCard Class="pa-4">
                <MudTextField T="string" Value="_search" ValueChanged="OnSearchChanged" Placeholder="Search by email or user name"
                              Adornment="Adornment.Start" AdornmentIcon="@Icons.Material.Filled.Search" IconSize="Size.Medium"
                              DebounceInterval="300" Immediate="true" Clearable="true" Class="mb-4" />
                <MudTable Items="_users" T="AccountRoles" Dense="true" Hover="true" Elevation="0" Loading="_loading">
                    <HeaderContent>
                        <MudTh>User name</MudTh>
                        <MudTh>Email</MudTh>
                        @foreach (var role in _roles)
                        {
                            <MudTh Style="text-align: center;">@role</MudTh>
                        }
                    </HeaderContent>
                    <RowTemplate>
                        <MudTd DataLabel="User name">@context.UserName</MudTd>
                        <MudTd DataLabel="Email">@context.Email</MudTd>
                        @foreach (var role in _roles)
                        {
                            <MudTd DataLabel="@role" Style="text-align: center;">
                                <MudCheckBox T="bool" Value="@context.Roles.Contains(role)" Disabled="_saving"
                                             ValueChanged="@(value => SetRoleAsync(context, role, value))" />
                            </MudTd>
                        }
                    </RowTemplate>
                    <NoRecordsContent>
                        <MudText>No accounts found.</MudText>
                    </NoRecordsContent>
                </MudTable>
            </MudCard>
        </MudContainer>

        @code {
            sealed record AccountRoles(string Id, string? UserName, string? Email, List<string> Roles);

            List<AccountRoles> _users = [];
            List<string> _roles = [];
            string? _search;
            bool _loading = true;
            bool _saving;

            protected override async Task OnInitializedAsync()
            {
                try
                {
                    _roles = await Http.GetFromJsonAsync<List<string>>("api/admin/users/roles") ?? [];
                }
                catch (HttpRequestException exception)
                {
                    Snackbar.Add($"Error loading roles: {exception.Message}", Severity.Error);
                }
                await LoadAsync();
            }

            async Task OnSearchChanged(string? text)
            {
                _search = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
                await LoadAsync();
            }

            async Task LoadAsync()
            {
                _loading = true;
                try
                {
                    var url = _search is null ? "api/admin/users" : $"api/admin/users?search={Uri.EscapeDataString(_search)}";
                    _users = await Http.GetFromJsonAsync<List<AccountRoles>>(url) ?? [];
                }
                catch (HttpRequestException exception)
                {
                    Snackbar.Add($"Error loading accounts: {exception.Message}", Severity.Error);
                }
                finally
                {
                    _loading = false;
                }
            }

            async Task SetRoleAsync(AccountRoles user, string role, bool value)
            {
                var roles = value
                    ? user.Roles.Append(role).Distinct().ToList()
                    : user.Roles.Where(r => r != role).ToList();
                _saving = true;
                try
                {
                    using var response = await Http.PutAsJsonAsync($"api/admin/users/{Uri.EscapeDataString(user.Id)}/roles", new { Roles = roles });
                    if (!response.IsSuccessStatusCode)
                    {
                        Snackbar.Add((await ApiException.FromResponseAsync(response, CancellationToken.None)).Summary, Severity.Error);
                        return;
                    }
                    user.Roles.Clear();
                    user.Roles.AddRange(roles);
                    Snackbar.Add($"{user.Email ?? user.UserName}: {(value ? "added to" : "removed from")} {role}.", Severity.Success);
                }
                catch (HttpRequestException exception)
                {
                    Snackbar.Add($"Error saving roles: {exception.Message}", Severity.Error);
                }
                finally
                {
                    _saving = false;
                }
            }
        }

        """;

    /// <summary>Present in the sidebar once it links to the Users and roles page.</summary>
    public const string SidebarRolesMarker = "admin/users";

    /// <summary>The sidebar line the Users and roles link goes in front of (the API reference link).</summary>
    public const string SidebarRolesAnchor = "<SidebarLink Href=\"@Api.Url(\"scalar\")\"";

    /// <summary>The sidebar link to the Users and roles page, shown to user managers only, indented like the anchor line.</summary>
    public static string SidebarRolesLink(string n, string indent) =>
        $"{indent}<Microsoft.AspNetCore.Components.Authorization.AuthorizeView Roles=\"@{n}.WebUI.Auth.AppRoles.UserManagers\">\n" +
        $"{indent}    <SidebarLink Href=\"admin/users\" Icon=\"ki-people\">Users and roles</SidebarLink>\n" +
        $"{indent}</Microsoft.AspNetCore.Components.Authorization.AuthorizeView>\n";

    static string PagesImports(string n) => $$"""
        @* Every page needs a signed-in user. Pages that don't (sign-in, register) add [AllowAnonymous]. *@
        @using Microsoft.AspNetCore.Authorization
        @using Microsoft.AspNetCore.Components.Authorization
        @using {{n}}.WebUI.Auth
        @attribute [Authorize]

        """;

    // The sign-in pages look like the UI template's: a raised panel centred in the main layout, with the template's
    // wording and provider button colours.
    static string Login() => """
        @page "/login"
        @attribute [AllowAnonymous]
        @inject ApiAddress Api
        @inject AuthService Auth
        @inject NavigationManager Navigation

        <PageTitle>Login</PageTitle>

        <MudPaper Class="pa-4" Elevation="3" Style="max-width: 400px; margin: auto; margin-top: 50px;">
            <MudText Typo="Typo.h5" Align="Align.Center" Class="mb-4">Login</MudText>

            <EditForm Model="_model" OnValidSubmit="SubmitAsync">
                <DataAnnotationsValidator />
                <MudTextField @bind-Value="_model.UserName" For="@(() => _model.UserName)" Label="Username or email"
                              Class="mb-3" Immediate="true" autocomplete="username" />
                <MudTextField @bind-Value="_model.Password" For="@(() => _model.Password)" Label="Password" InputType="InputType.Password"
                              Class="mb-3" Immediate="true" autocomplete="current-password" />

                @if (_error is not null)
                {
                    <MudText Typo="Typo.caption" Color="Color.Error">@_error</MudText>
                }

                <MudButton ButtonType="ButtonType.Submit" Variant="Variant.Filled" Color="Color.Primary" Disabled="_busy" FullWidth="true">
                    @if (_busy)
                    {
                        <MudProgressCircular Size="Size.Small" Indeterminate="true" Class="mr-2" />
                    }
                    Login
                </MudButton>
            </EditForm>

            @if (_options is { ExternalProviders.Count: > 0 })
            {
                <MudDivider Class="my-4" />
                @foreach (var provider in _options.ExternalProviders)
                {
                    <MudButton Variant="Variant.Filled" Style="@ProviderStyle(provider.Name)" OnClick="@(() => SignInWith(provider.Name))"
                               FullWidth="true" Class="mb-2">
                        <MudIcon Icon="@ProviderIcon(provider.Name)" Class="mr-2" />
                        Sign in with @provider.DisplayName
                    </MudButton>
                }
            }

            @if (_options?.AllowRegistration == true)
            {
                <MudDivider Class="my-4" />
                <MudText Typo="Typo.body2" Align="Align.Center">
                    Don't have an account?
                    <MudLink Href="@RegisterHref">Register here</MudLink>
                </MudText>
            }
        </MudPaper>

        @code {
            [CascadingParameter] Task<AuthenticationState>? AuthenticationState { get; set; }
            [SupplyParameterFromQuery] public string? ReturnUrl { get; set; }
            [SupplyParameterFromQuery] public string? Error { get; set; }

            readonly LoginModel _model = new();
            AuthOptions? _options;
            string? _error;
            bool _busy;

            string RegisterHref => $"register?returnUrl={Uri.EscapeDataString(AuthService.SafeReturnUrl(ReturnUrl))}";

            protected override async Task OnInitializedAsync()
            {
                // Already signed in: nothing to do here.
                if (AuthenticationState is not null && (await AuthenticationState).User.Identity?.IsAuthenticated == true)
                {
                    Navigation.NavigateTo(AuthService.SafeReturnUrl(ReturnUrl), replace: true);
                    return;
                }

                _error = Error;
                try
                {
                    _options = await Auth.GetOptionsAsync();
                }
                catch (ApiUnavailableException exception)
                {
                    _error = exception.Message;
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

            // External sign-in leaves the app (to Google or Microsoft), so it is a full page load on the API, not Blazor navigation.
            // It finishes on the API's own address, which also serves this app.
            void SignInWith(string provider) => Navigation.NavigateTo(Api.Url(
                $"api/auth/external/{Uri.EscapeDataString(provider)}?returnUrl={Uri.EscapeDataString(AuthService.SafeReturnUrl(ReturnUrl))}"),
                forceLoad: true);

            static string ProviderIcon(string provider) => provider switch
            {
                "Google" => Icons.Custom.Brands.Google,
                "Microsoft" => Icons.Custom.Brands.Microsoft,
                _ => Icons.Material.Filled.Login,
            };

            // The providers' brand colours, as on the template's sign-in page.
            static string ProviderStyle(string provider) => provider switch
            {
                "Google" => "background-color: #4285F4; color: white;",
                "Microsoft" => "background-color: #0078D4; color: white;",
                _ => "",
            };
        }

        """;

    static string Register() => """
        @page "/register"
        @attribute [AllowAnonymous]
        @inject AuthService Auth
        @inject NavigationManager Navigation

        <PageTitle>Register</PageTitle>

        <MudPaper Class="pa-4" Elevation="3" Style="max-width: 450px; margin: auto; margin-top: 50px;">
            <MudText Typo="Typo.h5" Align="Align.Center" Class="mb-4">Register</MudText>

            <EditForm Model="_model" OnValidSubmit="SubmitAsync">
                <DataAnnotationsValidator />
                <MudTextField @bind-Value="_model.Email" For="@(() => _model.Email)" Label="Email" InputType="InputType.Email"
                              Variant="Variant.Outlined" Class="mb-2" autocomplete="username" />
                <MudTextField @bind-Value="_model.Password" For="@(() => _model.Password)" Label="Password" InputType="InputType.Password"
                              Variant="Variant.Outlined" Class="mb-2" autocomplete="new-password" />
                <MudTextField @bind-Value="_model.ConfirmPassword" For="@(() => _model.ConfirmPassword)" Label="Confirm Password"
                              InputType="InputType.Password" Variant="Variant.Outlined" Class="mb-3" autocomplete="new-password" />

                @if (_error is not null)
                {
                    <MudAlert Severity="Severity.Error" Class="mb-3">@_error</MudAlert>
                }

                <MudButton ButtonType="ButtonType.Submit" Variant="Variant.Filled" Color="Color.Primary" Disabled="_busy" FullWidth="true" Class="mb-3">
                    @if (_busy)
                    {
                        <MudProgressCircular Size="Size.Small" Indeterminate="true" Class="mr-2" />
                    }
                    Register
                </MudButton>

                <MudText Typo="Typo.body2" Align="Align.Center">
                    Already have an account?
                    <MudLink Href="@LoginHref">Login here</MudLink>
                </MudText>
            </EditForm>
        </MudPaper>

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
        @attribute [AllowAnonymous]
        @inject AuthService Auth
        @inject NavigationManager Navigation

        <PageTitle>Login</PageTitle>

        <MudPaper Class="pa-4" Elevation="3" Style="max-width: 400px; margin: auto; margin-top: 50px;">
            <MudText Typo="Typo.h5" Align="Align.Center" Class="mb-4">Login</MudText>
            @if (_error is null)
            {
                <div class="d-flex align-center justify-center gap-3">
                    <MudProgressCircular Size="Size.Small" Indeterminate="true" />
                    <MudText>Signing you in...</MudText>
                </div>
            }
            else
            {
                <MudAlert Severity="Severity.Error" Class="mb-3">@_error</MudAlert>
                <MudButton Href="login" Variant="Variant.Text" Color="Color.Default" FullWidth="true">Back to login</MudButton>
            }
        </MudPaper>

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
