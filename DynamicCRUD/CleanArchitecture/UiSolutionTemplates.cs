namespace DynamicCRUD.CleanArchitecture;

/// <summary>
/// Shared files for the optional Blazor UI project ({Name}.WebUI), modelled on the UI template (BlazorBlueprint's WebUI):
/// a Blazor WebAssembly app using MudBlazor, the Metronic sidebar/header shell and the template's theme.
/// The WebApi project serves it, so it calls the API on its own origin. Written once and never overwritten.
/// The template's stylesheets, icons, theme and sidebar components are copied by <see cref="UiTemplate"/>.
/// </summary>
public static class UiSolutionTemplates
{
    public const string MudBlazorVersion = "8.0.0";

    public static string ProjectFolder(string n) => $"src/{n}.WebUI";

    public static string ProjectPath(string n) => $"{ProjectFolder(n)}/{n}.WebUI.csproj";

    public static IEnumerable<(string Path, string Content)> All(string n, bool includeAuth = false)
    {
        var web = ProjectFolder(n);
        yield return (ProjectPath(n), Project(includeAuth));
        yield return ($"{web}/Program.cs", Program(n, includeAuth));
        yield return ($"{web}/_Imports.razor", Imports(n));
        yield return ($"{web}/App.razor", App(includeAuth));
        yield return ($"{web}/wwwroot/index.html", IndexHtml(n));

        yield return ($"{web}/Common/EntityPageAttribute.cs", EntityPageAttribute(n));
        yield return ($"{web}/Services/LayoutState.cs", LayoutState(n));

        yield return ($"{web}/ApiClients/ApiClientRegistration.cs", ApiClientRegistration(n));
        yield return ($"{web}/ApiClients/CrudApiClient.cs", CrudApiClient(n));
        yield return ($"{web}/ApiClients/ApiException.cs", ApiException(n));
        yield return ($"{web}/ApiClients/PagedResult.cs", PagedResult(n));

        yield return ($"{web}/Pages/Layout/MainLayout.razor", MainLayout());
        yield return ($"{web}/Pages/Home.razor", Home(n));
        yield return ($"{web}/Shared/Sidebar.razor", Sidebar(n));
        yield return ($"{web}/Shared/Topbar.razor", Topbar(n, includeAuth));
        yield return ($"{web}/Shared/Footer.razor", Footer(n));
    }

    /// <summary>
    /// WebUI files that differ when authentication is on, as (path, content without auth, content with auth). When auth is
    /// added to an existing UI, a file still identical to its no-auth version is replaced; an edited one is reported instead.
    /// </summary>
    public static IEnumerable<(string Path, string WithoutAuth, string WithAuth)> AuthVariants(string n)
    {
        var web = ProjectFolder(n);
        yield return (ProjectPath(n), Project(false), Project(true));
        yield return ($"{web}/Program.cs", Program(n, false), Program(n, true));
        yield return ($"{web}/App.razor", App(false), App(true));
        yield return ($"{web}/Shared/Topbar.razor", Topbar(n, false), Topbar(n, true));
    }

    static string Project(bool includeAuth) => $"""
        <Project Sdk="Microsoft.NET.Sdk.BlazorWebAssembly">

          <PropertyGroup>
            <!-- Suppress auto-generated Razor nullable context warnings -->
            <NoWarn>$(NoWarn);CS8669</NoWarn>
            <!-- Incremental builds can leave a stale _framework/dotnet.js.gz (boot manifest) after a page changes, so the app
                 asks for an assembly that no longer exists and fails to start. Publish still compresses (gzip and brotli). -->
            <DisableBuildCompression>true</DisableBuildCompression>
          </PropertyGroup>

          <ItemGroup>
            <PackageReference Include="Microsoft.AspNetCore.Components.WebAssembly" Version="{SolutionTemplates.AspNetCoreVersion}" />
            <PackageReference Include="MudBlazor" Version="{MudBlazorVersion}" />{(includeAuth ? AuthorizationPackage() : "")}
          </ItemGroup>

        </Project>

        """;

    static string AuthorizationPackage() =>
        $"\n    <PackageReference Include=\"Microsoft.AspNetCore.Components.Authorization\" Version=\"{SolutionTemplates.AspNetCoreVersion}\" />";

    static string Program(string n, bool includeAuth) => includeAuth ? ProgramWithAuth(n) : $$"""
        using {{n}}.WebUI;
        using {{n}}.WebUI.ApiClients;
        using {{n}}.WebUI.Services;
        using Microsoft.AspNetCore.Components.Web;
        using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
        using MudBlazor.Services;

        var builder = WebAssemblyHostBuilder.CreateDefault(args);

        builder.RootComponents.Add<App>("#app");
        builder.RootComponents.Add<HeadOutlet>("head::after");

        builder.Services.AddMudServices();

        // The WebApi project serves this app, so the API is on the same origin.
        builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
        builder.Services.AddApiClients();

        builder.Services.AddScoped<LayoutState>();

        await builder.Build().RunAsync();

        """;

    static string ProgramWithAuth(string n) => $$"""
        using {{n}}.WebUI;
        using {{n}}.WebUI.ApiClients;
        using {{n}}.WebUI.Auth;
        using {{n}}.WebUI.Services;
        using Microsoft.AspNetCore.Components.Authorization;
        using Microsoft.AspNetCore.Components.Web;
        using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
        using MudBlazor.Services;

        var builder = WebAssemblyHostBuilder.CreateDefault(args);

        builder.RootComponents.Add<App>("#app");
        builder.RootComponents.Add<HeadOutlet>("head::after");

        builder.Services.AddMudServices();

        // Sign-in: the API issues JWT access tokens and refresh tokens (see the Auth folder).
        builder.Services.AddAuthorizationCore();
        builder.Services.AddCascadingAuthenticationState();
        builder.Services.AddScoped<TokenStore>();
        builder.Services.AddScoped<AuthService>();
        builder.Services.AddScoped<JwtAuthenticationStateProvider>();
        builder.Services.AddScoped<AuthenticationStateProvider>(sp => sp.GetRequiredService<JwtAuthenticationStateProvider>());
        builder.Services.AddScoped<AuthTokenHandler>();

        // The WebApi project serves this app, so the API is on the same origin. Requests carry the signed-in user's token.
        builder.Services.AddScoped(sp =>
        {
            var handler = sp.GetRequiredService<AuthTokenHandler>();
            handler.InnerHandler = new HttpClientHandler();
            return new HttpClient(handler) { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) };
        });
        builder.Services.AddApiClients();

        builder.Services.AddScoped<LayoutState>();

        await builder.Build().RunAsync();

        """;

    static string Imports(string n) => $$"""
        @using System.Net.Http
        @using System.Net.Http.Json
        @using Microsoft.AspNetCore.Components.Forms
        @using Microsoft.AspNetCore.Components.Routing
        @using Microsoft.AspNetCore.Components.Web
        @using Microsoft.AspNetCore.Components.Web.Virtualization
        @using Microsoft.JSInterop
        @using MudBlazor
        @using {{n}}.WebUI
        @using {{n}}.WebUI.ApiClients
        @using {{n}}.WebUI.Common
        @using {{n}}.WebUI.Models
        @using {{n}}.WebUI.Pages.Layout
        @using {{n}}.WebUI.Services
        @using {{n}}.WebUI.Shared
        @using {{n}}.WebUI.Shared.Components

        """;

    static string App(bool includeAuth) => includeAuth ? AppWithAuth() : """
        <Router AppAssembly="@typeof(App).Assembly">
            <Found Context="routeData">
                <RouteView RouteData="@routeData" DefaultLayout="@typeof(MainLayout)" />
            </Found>
            <NotFound>
                <PageTitle>Not found</PageTitle>
                <LayoutView Layout="@typeof(MainLayout)">
                    <MudAlert Severity="Severity.Warning">Sorry, there's nothing at this address.</MudAlert>
                </LayoutView>
            </NotFound>
        </Router>

        """;

    static string AppWithAuth() => """
        @using Microsoft.AspNetCore.Components.Authorization

        <Router AppAssembly="@typeof(App).Assembly">
            <Found Context="routeData">
                @* Pages need a signed-in user (Pages/_Imports.razor adds [Authorize]); the sign-in pages are [AllowAnonymous]. *@
                <AuthorizeRouteView RouteData="@routeData" DefaultLayout="@typeof(MainLayout)">
                    <NotAuthorized>
                        <RedirectToLogin />
                    </NotAuthorized>
                    <Authorizing>
                        <div class="custom-loading-screen">
                            <div class="loading-spinner"></div>
                        </div>
                    </Authorizing>
                </AuthorizeRouteView>
            </Found>
            <NotFound>
                <PageTitle>Not found</PageTitle>
                <LayoutView Layout="@typeof(MainLayout)">
                    <MudAlert Severity="Severity.Warning">Sorry, there's nothing at this address.</MudAlert>
                </LayoutView>
            </NotFound>
        </Router>

        """;

    static string IndexHtml(string n) => $$"""
        <!DOCTYPE html>
        <html lang="en" data-mode="light">

        <head>
            <meta charset="utf-8" />
            <meta name="viewport" content="width=device-width, initial-scale=1.0" />
            <title>{{n}}</title>
            <base href="/" />
            <link rel="icon" href="favicon.ico" />

            <!-- Fonts -->
            <link href="https://fonts.googleapis.com/css2?family=Inter:wght@400;500;600;700&display=swap" rel="stylesheet" />

            <!-- Tailwind CSS (prebuilt, copied from the UI template) -->
            <link rel="stylesheet" href="css/tailwind.generated.css" />

            <!-- MudBlazor -->
            <link href="_content/MudBlazor/MudBlazor.min.css" rel="stylesheet" />

            <!-- App styles, KeenIcons and the Metronic skin (copied from the UI template) -->
            <link rel="stylesheet" href="css/app.css" />
            <link rel="stylesheet" href="css/site.css" />
            <link rel="stylesheet" href="lib/keenicons/keenicons-filled.css" />
            <link rel="stylesheet" href="css/metronic.css" />
        </head>

        <body class="font-cerebri">
            <div id="app">
                <div class="custom-loading-screen">
                    <div class="loading-spinner"></div>
                    <p class="loading-text">Loading, please wait...</p>
                </div>
            </div>

            <div id="blazor-error-ui">
                An unhandled error has occurred.
                <a href="" class="reload">Reload</a>
                <a class="dismiss">X</a>
            </div>

            <script src="_content/MudBlazor/MudBlazor.min.js"></script>
            <script src="_framework/blazor.webassembly.js"></script>
        </body>

        </html>

        """;

    static string EntityPageAttribute(string n) => $$"""
        using System.Reflection;

        namespace {{n}}.WebUI.Common;

        /// <summary>Marks a list page so the sidebar and home page link to it.</summary>
        [AttributeUsage(AttributeTargets.Class)]
        public sealed class EntityPageAttribute(string title, string href, string icon = "ki-row-horizontal") : Attribute
        {
            public string Title { get; } = title;
            public string Href { get; } = href;

            /// <summary>KeenIcons class, for example "ki-row-horizontal".</summary>
            public string Icon { get; } = icon;
        }

        public static class EntityPages
        {
            /// <summary>Every page marked with <see cref="EntityPageAttribute"/>, by title.</summary>
            public static IReadOnlyList<EntityPageAttribute> All { get; } = typeof(EntityPages).Assembly.GetTypes()
                .Select(t => t.GetCustomAttribute<EntityPageAttribute>())
                .OfType<EntityPageAttribute>()
                .OrderBy(p => p.Title)
                .ToList();

            /// <summary>The page whose address the current path starts with, if any.</summary>
            public static EntityPageAttribute? ForPath(string relativePath)
            {
                var segment = relativePath.Split('?', '#')[0].Split('/')[0];
                return All.FirstOrDefault(p => string.Equals(p.Href, segment, StringComparison.OrdinalIgnoreCase));
            }
        }

        """;

    static string LayoutState(string n) => $$"""
        namespace {{n}}.WebUI.Services;

        /// <summary>Sidebar and colour-mode state shared by the layout components.</summary>
        public sealed class LayoutState
        {
            public bool SidebarCollapsed { get; private set; }
            public bool MobileSidebarOpen { get; private set; }
            public bool IsDarkMode { get; private set; }

            public event Action? OnChange;

            public void ToggleSidebar()
            {
                SidebarCollapsed = !SidebarCollapsed;
                OnChange?.Invoke();
            }

            public void SetMobileSidebarOpen(bool? open = null)
            {
                MobileSidebarOpen = open ?? !MobileSidebarOpen;
                OnChange?.Invoke();
            }

            public void ToggleDarkMode()
            {
                IsDarkMode = !IsDarkMode;
                OnChange?.Invoke();
            }
        }

        """;

    static string ApiClientRegistration(string n) => $$"""
        using Microsoft.Extensions.DependencyInjection;

        namespace {{n}}.WebUI.ApiClients;

        public static class ApiClientRegistration
        {
            /// <summary>Registers every CrudApiClient subclass in this project.</summary>
            public static IServiceCollection AddApiClients(this IServiceCollection services)
            {
                var clientTypes = typeof(ApiClientRegistration).Assembly.GetTypes()
                    .Where(t => t is { IsClass: true, IsAbstract: false } && IsCrudApiClient(t));
                foreach (var clientType in clientTypes)
                {
                    services.AddScoped(clientType);
                }

                return services;
            }

            static bool IsCrudApiClient(Type? type)
            {
                for (; type is not null; type = type.BaseType)
                {
                    if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(CrudApiClient<,>))
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        """;

    static string CrudApiClient(string n) => $$"""
        using System.Net.Http.Json;

        namespace {{n}}.WebUI.ApiClients;

        public sealed record PageRequest(int PageNumber, int PageSize, string? Search, string? SortBy, bool Descending);

        /// <summary>Calls one table's endpoints on the Web API. Errors become <see cref="ApiException"/>.</summary>
        public abstract class CrudApiClient<TModel, TKey>(HttpClient http, string resource)
            where TModel : class
            where TKey : notnull
        {
            public async Task<PagedResult<TModel>> GetPageAsync(
                PageRequest request, IReadOnlyDictionary<string, string?>? filters = null, CancellationToken cancellationToken = default)
            {
                var query = new Dictionary<string, string?>
                {
                    ["pageNumber"] = request.PageNumber.ToString(),
                    ["pageSize"] = request.PageSize.ToString(),
                    ["search"] = request.Search,
                    ["sortBy"] = request.SortBy,
                    ["descending"] = request.Descending ? "true" : "false",
                };
                foreach (var (key, value) in filters ?? new Dictionary<string, string?>())
                {
                    query[key] = value;
                }

                var queryString = string.Join("&", query
                    .Where(q => !string.IsNullOrEmpty(q.Value))
                    .Select(q => $"{Uri.EscapeDataString(q.Key)}={Uri.EscapeDataString(q.Value!)}"));
                using var response = await SendAsync(() => http.GetAsync($"{resource}?{queryString}", cancellationToken), cancellationToken);
                return (await response.Content.ReadFromJsonAsync<PagedResult<TModel>>(cancellationToken))!;
            }

            public async Task<TModel> GetAsync(TKey id, CancellationToken cancellationToken = default)
            {
                using var response = await SendAsync(() => http.GetAsync(ItemUrl(id), cancellationToken), cancellationToken);
                return (await response.Content.ReadFromJsonAsync<TModel>(cancellationToken))!;
            }

            public async Task<TKey> CreateAsync(TModel model, CancellationToken cancellationToken = default)
            {
                using var response = await SendAsync(() => http.PostAsJsonAsync(resource, model, cancellationToken), cancellationToken);
                return (await response.Content.ReadFromJsonAsync<TKey>(cancellationToken))!;
            }

            public async Task UpdateAsync(TKey id, TModel model, CancellationToken cancellationToken = default)
            {
                using var response = await SendAsync(() => http.PutAsJsonAsync(ItemUrl(id), model, cancellationToken), cancellationToken);
            }

            public async Task DeleteAsync(TKey id, CancellationToken cancellationToken = default)
            {
                using var response = await SendAsync(() => http.DeleteAsync(ItemUrl(id), cancellationToken), cancellationToken);
            }

            string ItemUrl(TKey id) => $"{resource}/{Uri.EscapeDataString(id.ToString()!)}";

            static async Task<HttpResponseMessage> SendAsync(Func<Task<HttpResponseMessage>> send, CancellationToken cancellationToken)
            {
                HttpResponseMessage response;
                try
                {
                    response = await send();
                }
                catch (HttpRequestException exception)
                {
                    throw new ApiException(0, "The API could not be reached.", exception.Message);
                }

                if (!response.IsSuccessStatusCode)
                {
                    using (response)
                    {
                        throw await ApiException.FromResponseAsync(response, cancellationToken);
                    }
                }
                return response;
            }
        }

        """;

    static string ApiException(string n) => $$"""
        using System.Net.Http.Json;
        using System.Text.Json;

        namespace {{n}}.WebUI.ApiClients;

        /// <summary>A failed API call, carrying the problem details the API returned (validation errors keyed by property).</summary>
        public sealed class ApiException(
            int statusCode, string title, string? detail = null, IReadOnlyDictionary<string, string[]>? errors = null)
            : Exception(detail ?? title)
        {
            public int StatusCode { get; } = statusCode;
            public string Title { get; } = title;
            public string? Detail { get; } = detail;
            public IReadOnlyDictionary<string, string[]> Errors { get; } = errors ?? new Dictionary<string, string[]>();

            /// <summary>Title and detail in one line, for snackbars and alerts.</summary>
            public string Summary => string.IsNullOrWhiteSpace(Detail) || Detail == Title ? Title : $"{Title} {Detail}";

            public static async Task<ApiException> FromResponseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
            {
                ProblemResponse? problem = null;
                try
                {
                    problem = await response.Content.ReadFromJsonAsync<ProblemResponse>(cancellationToken);
                }
                catch (Exception exception) when (exception is JsonException or NotSupportedException)
                {
                    // Not a problem-details body; fall back to the status code below.
                }

                var title = problem?.Title ?? $"The API returned {(int)response.StatusCode} {response.ReasonPhrase}.";
                var errors = problem?.Errors is { Count: > 0 } e
                    ? new Dictionary<string, string[]>(e, StringComparer.OrdinalIgnoreCase)
                    : null;
                return new ApiException((int)response.StatusCode, title, problem?.Detail, errors);
            }

            /// <summary>The parts of an RFC 7807 problem-details body that the UI uses.</summary>
            sealed class ProblemResponse
            {
                public string? Title { get; set; }
                public string? Detail { get; set; }
                public Dictionary<string, string[]>? Errors { get; set; }
            }
        }

        """;

    static string PagedResult(string n) => $$"""
        namespace {{n}}.WebUI.ApiClients;

        public sealed record PagedResult<T>(
            IReadOnlyList<T> Items, int PageNumber, int PageSize, int TotalCount, int TotalPages, bool HasPreviousPage, bool HasNextPage);

        """;

    static string MainLayout() => """
        @inherits LayoutComponentBase
        @inject LayoutState Layout
        @implements IDisposable

        <MudThemeProvider Theme="CustomTheme.Default" IsDarkMode="Layout.IsDarkMode" />
        <MudPopoverProvider />
        <MudDialogProvider />
        <MudSnackbarProvider />

        <div class="flex min-h-screen bg-background" data-mode="@(Layout.IsDarkMode ? "dark" : "light")">
            <!-- Sidebar -->
            <Sidebar />

            <!-- Main Content Area (min-w-0 lets wide tables scroll inside their card instead of widening the page) -->
            <div class="main-content min-w-0 @(Layout.SidebarCollapsed ? "sidebar-collapsed" : "")">
                <!-- Topbar -->
                <Topbar />

                <!-- Page Content -->
                <div class="page-content bg-background min-h-[calc(100vh-120px)] overflow-y-auto">
                    <div class="p-4 lg:p-6">
                        @Body
                    </div>
                </div>

                <!-- Footer -->
                <Footer />
            </div>
        </div>

        @code {
            protected override void OnInitialized() => Layout.OnChange += OnLayoutChanged;

            void OnLayoutChanged() => InvokeAsync(StateHasChanged);

            public void Dispose() => Layout.OnChange -= OnLayoutChanged;
        }

        """;

    static string Home(string n) => $$"""
        @page "/"

        <PageTitle>{{n}}</PageTitle>

        <MudContainer MaxWidth="MaxWidth.Large" Class="mt-4">
            <div class="mb-6">
                <MudText Typo="Typo.h4" Class="font-semibold">{{n}}</MudText>
                <MudText Typo="Typo.body1" Class="text-muted">Pick a table to view, search and edit its rows.</MudText>
            </div>

            <MudGrid>
                @foreach (var entityPage in EntityPages.All)
                {
                    <MudItem xs="12" sm="6" md="4">
                        <MudCard Outlined="true">
                            <MudCardContent>
                                <div class="d-flex align-center gap-3">
                                    <i class="@($"ki-filled {entityPage.Icon}")" style="font-size: 1.5rem;"></i>
                                    <div>
                                        <MudText Typo="Typo.h6">@entityPage.Title</MudText>
                                        <MudText Typo="Typo.body2" Class="text-muted">View, search and edit @entityPage.Title.ToLowerInvariant().</MudText>
                                    </div>
                                </div>
                            </MudCardContent>
                            <MudCardActions>
                                <MudButton Href="@entityPage.Href" Variant="Variant.Text" Color="Color.Primary">Open</MudButton>
                            </MudCardActions>
                        </MudCard>
                    </MudItem>
                }
            </MudGrid>
        </MudContainer>

        """;

    static string Sidebar(string n) => $$"""
        @* Metronic demo1-style sidebar, as in the UI template. Styling lives in wwwroot/css/metronic.css (mt-* classes).
           Tables appear under Data automatically: their list pages carry an [EntityPage] attribute. *@
        @inject LayoutState Layout
        @inject NavigationManager Navigation
        @implements IDisposable

        @if (Layout.MobileSidebarOpen)
        {
            <div class="mt-sidebar-backdrop lg:hidden" @onclick="@(() => Layout.SetMobileSidebarOpen(false))"></div>
        }

        @* "hover-expand" lets a collapsed sidebar widen on hover. It is switched off when the toggle is clicked and back on
           once the pointer leaves, so the sidebar doesn't spring open under the pointer right after collapsing. *@
        <nav class="@($"sidebar mt-sidebar {(Layout.SidebarCollapsed ? "collapsed" : "")} {(_hoverExpandArmed ? "hover-expand" : "")} {(Layout.MobileSidebarOpen ? "open" : "")}")"
             @onmouseleave="@(() => _hoverExpandArmed = true)">
            <div class="mt-sidebar-header">
                <a href="" class="mt-sidebar-logo">
                    <img src="toggle-logo.png" class="logo-mark" alt="logo" />
                    <span class="logo-text">{{n}}</span>
                </a>
                <button type="button" class="mt-sidebar-toggle" title="Toggle sidebar" @onclick="ToggleCollapsed">
                    <i class="ki-filled ki-black-left-line"></i>
                </button>
            </div>

            <div class="mt-sidebar-content">
                <div class="mt-menu">
                    <div class="mt-menu-heading">Menu</div>
                    <SidebarLink Href="" Icon="ki-home-2" Match="NavLinkMatch.All">Home</SidebarLink>

                    <div class="mt-menu-heading">Data</div>
                    @foreach (var entityPage in EntityPages.All)
                    {
                        <SidebarLink Href="@entityPage.Href" Icon="@entityPage.Icon">@entityPage.Title</SidebarLink>
                    }

                    <div class="mt-menu-heading">System</div>
                    <SidebarLink Href="scalar" Icon="ki-code" Target="_blank">API reference</SidebarLink>
                </div>
            </div>
        </nav>

        @code {
            bool _hoverExpandArmed = true;

            protected override void OnInitialized()
            {
                Layout.OnChange += OnLayoutChanged;
                Navigation.LocationChanged += OnLocationChanged;
            }

            void ToggleCollapsed()
            {
                _hoverExpandArmed = false;
                Layout.ToggleSidebar();
            }

            void OnLayoutChanged() => InvokeAsync(StateHasChanged);

            // Close the off-canvas sidebar after navigating on small screens.
            void OnLocationChanged(object? sender, LocationChangedEventArgs e) => Layout.SetMobileSidebarOpen(false);

            public void Dispose()
            {
                Layout.OnChange -= OnLayoutChanged;
                Navigation.LocationChanged -= OnLocationChanged;
            }
        }

        """;

    static string Topbar(string n, bool includeAuth) => $$"""
        @* Metronic demo1 header, as in the UI template: page title and breadcrumb on the left, actions on the right. *@{{(includeAuth ? TopbarAuthUsings(n) : "")}}
        @inject LayoutState Layout
        @inject NavigationManager Navigation
        @implements IDisposable

        <div class="topbar mt-header flex gap-4 items-center justify-between">
            <div class="flex items-center gap-2">
                <button type="button" class="mt-header-btn lg:hidden" title="Menu" @onclick="@(() => Layout.SetMobileSidebarOpen())">
                    <i class="ki-filled ki-menu"></i>
                </button>
                <div class="hidden lg:flex flex-col gap-0.5">
                    <span class="mt-page-title">@CurrentTitle</span>
                    <span class="mt-page-breadcrumb">
                        <span>{{n}}</span>
                        <i class="ki-filled ki-right text-[9px]"></i>
                        <span class="current">@CurrentTitle</span>
                    </span>
                </div>
            </div>

            <div class="flex items-center gap-2">
                <MudTooltip Text="@(Layout.IsDarkMode ? "Light mode" : "Dark mode")">
                    <MudIconButton Class="mt-header-btn" OnClick="Layout.ToggleDarkMode" aria-label="Toggle dark mode">
                        <i class="@($"ki-filled {(Layout.IsDarkMode ? "ki-sun" : "ki-moon")}")"></i>
                    </MudIconButton>
                </MudTooltip>{{(includeAuth ? TopbarUserMenu() : "")}}
            </div>
        </div>

        @code {
            string CurrentTitle => EntityPages.ForPath(Navigation.ToBaseRelativePath(Navigation.Uri))?.Title ?? "Home";

            protected override void OnInitialized()
            {
                Layout.OnChange += OnChanged;
                Navigation.LocationChanged += OnLocationChanged;
            }

            void OnChanged() => InvokeAsync(StateHasChanged);

            void OnLocationChanged(object? sender, LocationChangedEventArgs e) => OnChanged();

            public void Dispose()
            {
                Layout.OnChange -= OnChanged;
                Navigation.LocationChanged -= OnLocationChanged;
            }{{(includeAuth ? TopbarAuthCode() : "")}}
        }

        """;

    static string TopbarAuthUsings(string n) => $"""

        @using Microsoft.AspNetCore.Components.Authorization
        @using {n}.WebUI.Auth
        @inject AuthService Auth
        """;

    // The user menu from the UI template's header: initials avatar, name, and Sign out.
    static string TopbarUserMenu() => """


                <AuthorizeView>
                    <Authorized>
                        <MudMenu AnchorOrigin="Origin.BottomRight" TransformOrigin="Origin.TopRight">
                            <ActivatorContent>
                                <div class="flex items-center gap-2 cursor-pointer ml-1">
                                    <span class="mt-user-avatar">@Initials(context.User.Identity?.Name)</span>
                                    <span class="hidden xl:block text-2sm font-medium text-foreground">@context.User.Identity?.Name</span>
                                </div>
                            </ActivatorContent>
                            <ChildContent>
                                <MudMenuItem OnClick="SignOutAsync" Icon="@Icons.Material.Filled.Logout">Sign out</MudMenuItem>
                            </ChildContent>
                        </MudMenu>
                    </Authorized>
                </AuthorizeView>
        """;

    static string TopbarAuthCode() => """


            static string Initials(string? name) =>
                string.IsNullOrWhiteSpace(name) ? "?" : name.Trim()[..1].ToUpperInvariant();

            async Task SignOutAsync()
            {
                await Auth.LogoutAsync();
                Navigation.NavigateTo("login");
            }
        """;

    static string Footer(string n) => $$"""
        @inject LayoutState Layout
        @implements IDisposable

        <footer class="@(Layout.IsDarkMode ? "bg-darklight border-darkborder" : "bg-white border-black/10") px-4 py-3 border-t">
            <div class="flex flex-col sm:flex-row items-center justify-between gap-2 text-sm">
                <div class="@(Layout.IsDarkMode ? "text-white/60" : "text-gray-500")">
                    @DateTime.Now.Year {{n}}
                </div>
            </div>
        </footer>

        @code {
            protected override void OnInitialized() => Layout.OnChange += OnLayoutChanged;

            void OnLayoutChanged() => InvokeAsync(StateHasChanged);

            public void Dispose() => Layout.OnChange -= OnLayoutChanged;
        }

        """;
}
