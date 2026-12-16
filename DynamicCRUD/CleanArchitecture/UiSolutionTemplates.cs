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
        yield return ($"{web}/wwwroot/appsettings.json", WebUiAppSettings());
        yield return ($"{web}/wwwroot/appsettings.Development.json", WebUiAppSettingsDevelopment());
        yield return ($"{web}/Properties/launchSettings.json", WebUiLaunchSettings(n));

        yield return ($"{web}/Common/EntityPageAttribute.cs", EntityPageAttribute(n));
        yield return ($"{web}/Common/RelatedListAttribute.cs", RelatedListAttribute(n));
        yield return ($"{web}/Shared/Components/RelatedRecords.razor", RelatedRecords());
        yield return ($"{web}/Services/LayoutState.cs", LayoutState(n));

        yield return ($"{web}/ApiClients/ApiClientRegistration.cs", ApiClientRegistration(n));
        yield return ($"{web}/ApiClients/CrudApiClient.cs", CrudApiClient(n));
        yield return ($"{web}/ApiClients/ApiException.cs", ApiException(n));
        yield return ($"{web}/ApiClients/PagedResult.cs", PagedResult(n));
        yield return ($"{web}/ApiClients/ApiAddress.cs", ApiAddress(n));
        yield return ($"{web}/ApiClients/Lookup.cs", Lookup(n));
        yield return ($"{web}/ApiClients/KeyPath.cs", KeyPath(n));
        yield return ($"{web}/Shared/Components/FileField.razor", FileField());
        yield return ($"{web}/Shared/Components/FileField.razor.cs", FileFieldCode(n));
        yield return ($"{web}/wwwroot/js/files.js", FilesScript());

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
        // Program.cs as generated before the API address became configurable.
        yield return ($"{web}/Program.cs", Program(n, false).Replace(ApiAddressRegistration, LegacyHttpClient), Program(n, true));
        yield return ($"{web}/App.razor", App(false), App(true));
        yield return ($"{web}/Shared/Topbar.razor", Topbar(n, false), Topbar(n, true));
        // Topbar.razor as generated before it used the template's header markup exactly.
        yield return ($"{web}/Shared/Topbar.razor", Topbar(n, false, legacy: true), Topbar(n, true));
    }

    const string ApiAddressRegistration = """
        // The API is on this app's own origin when the WebApi project serves it, or at ApiBaseAddress
        // (wwwroot/appsettings.Development.json) when the WebUI project runs on its own.
        var api = ApiAddress.From(builder.Configuration["ApiBaseAddress"], builder.HostEnvironment.BaseAddress);
        builder.Services.AddSingleton(api);
        builder.Services.AddScoped(_ => new HttpClient { BaseAddress = api.BaseAddress });
        """;

    const string LegacyHttpClient = """
        // The WebApi project serves this app, so the API is on the same origin.
        builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
        """;

    /// <summary>The WebUI project's compression setting as first generated: it broke publishing the WebApi project.</summary>
    public const string OldBuildCompression = "<DisableBuildCompression>true</DisableBuildCompression>";

    /// <summary>
    /// Debug builds only: incremental builds could leave a stale compressed boot manifest, while a Release publish of the
    /// WebApi needs the WebUI's compressed build assets (without them it fails with "Endpoints not found for compressed asset").
    /// </summary>
    public const string BuildCompression = "<DisableBuildCompression Condition=\"'$(Configuration)' == 'Debug'\">true</DisableBuildCompression>";

    static string Project(bool includeAuth) => $"""
        <Project Sdk="Microsoft.NET.Sdk.BlazorWebAssembly">

          <PropertyGroup>
            <!-- Suppress auto-generated Razor nullable context warnings -->
            <NoWarn>$(NoWarn);CS8669</NoWarn>
            <!-- Debug only: incremental builds can leave a stale _framework/dotnet.js.gz (boot manifest) after a page changes,
                 so the app asks for an assembly that no longer exists and fails to start. Release builds and publish compress
                 (gzip and brotli), which publishing the WebApi project needs. -->
            {BuildCompression}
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

        // The API is on this app's own origin when the WebApi project serves it, or at ApiBaseAddress
        // (wwwroot/appsettings.Development.json) when the WebUI project runs on its own.
        var api = ApiAddress.From(builder.Configuration["ApiBaseAddress"], builder.HostEnvironment.BaseAddress);
        builder.Services.AddSingleton(api);
        builder.Services.AddScoped(_ => new HttpClient { BaseAddress = api.BaseAddress });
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

        // The API is on this app's own origin when the WebApi project serves it, or at ApiBaseAddress
        // (wwwroot/appsettings.Development.json) when the WebUI project runs on its own.
        var api = ApiAddress.From(builder.Configuration["ApiBaseAddress"], builder.HostEnvironment.BaseAddress);
        builder.Services.AddSingleton(api);

        // Requests carry the signed-in user's token.
        builder.Services.AddScoped(sp =>
        {
            var handler = sp.GetRequiredService<AuthTokenHandler>();
            handler.InnerHandler = new HttpClientHandler();
            return new HttpClient(handler) { BaseAddress = api.BaseAddress };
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

    /// <summary>CrudApiClient's item address as first generated: it took a single key only.</summary>
    public const string OldItemUrl = "    string ItemUrl(TKey id) => $\"{resource}/{Uri.EscapeDataString(id.ToString()!)}\";";

    /// <summary>
    /// What replaces <see cref="OldItemUrl"/> in CrudApiClient (as generated, indented for the class body): file methods
    /// for binary columns, and addresses for composite keys.
    /// </summary>
    public const string ItemUrlAndFileMethods = """
    /// <summary>Downloads a binary column (the API's .../{column} endpoints); null when it is empty.</summary>
    public async Task<FileDownload?> DownloadAsync(TKey id, string column, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(() => http.GetAsync($"{ItemUrl(id)}/{column}", cancellationToken), cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NoContent)
        {
            return null;
        }
        var headers = response.Content.Headers;
        var name = headers.ContentDisposition?.FileNameStar ?? headers.ContentDisposition?.FileName?.Trim('"') ?? column;
        return new FileDownload(await response.Content.ReadAsByteArrayAsync(cancellationToken), name,
            headers.ContentType?.MediaType ?? "application/octet-stream");
    }

    /// <summary>Uploads a file into a binary column.</summary>
    public async Task UploadAsync(TKey id, string column, Stream content, string fileName, CancellationToken cancellationToken = default)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StreamContent(content), "file", fileName);
        using var response = await SendAsync(() => http.PutAsync($"{ItemUrl(id)}/{column}", form, cancellationToken), cancellationToken);
    }

    /// <summary>Empties a binary column.</summary>
    public async Task ClearFileAsync(TKey id, string column, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(() => http.DeleteAsync($"{ItemUrl(id)}/{column}", cancellationToken), cancellationToken);
    }

    // A composite key (IKeyPath) is several path segments, e.g. orderlines/7/2.
    string ItemUrl(TKey id) => $"{resource}/{(id is IKeyPath path ? path.ToPath() : Uri.EscapeDataString(id.ToString()!))}";
""";

    /// <summary>RelatedListAttribute's addresses as first generated: one query-string parameter only.</summary>
    public const string OldRelatedListAddresses = """
    /// <summary>The list page filtered to one parent record.</summary>
    public string PageFor(string key) => $"{Href}?{Parameter}={Uri.EscapeDataString(key)}";

    /// <summary>The API request that counts the related records (one item per page; the total is all that's used).</summary>
    public string CountRequestFor(string key) => $"api/{Href}?pageSize=1&{Parameter}={Uri.EscapeDataString(key)}";
""";

    /// <summary>What replaces <see cref="OldRelatedListAddresses"/>: parents with a composite key too.</summary>
    public const string RelatedListAddresses = """
    /// <summary>The list page filtered to one parent record.</summary>
    public string PageFor(string key) => $"{Href}?{QueryFor(key)}";

    /// <summary>The API request that counts the related records (one item per page; the total is all that's used).</summary>
    public string CountRequestFor(string key) => $"api/{Href}?pageSize=1&{QueryFor(key)}";

    /// <summary>
    /// The filter for one parent record. A parent with a composite key has several parameters (comma-separated, in
    /// key order) and passes its key as its path, e.g. "7/2" (see ApiClients/KeyPath.cs), whose parts are already escaped.
    /// </summary>
    string QueryFor(string key)
    {
        var names = Parameter.Split(',');
        var values = names.Length == 1 ? [Uri.EscapeDataString(key)] : key.Split('/');
        return string.Join("&", names.Zip(values, (name, value) => $"{name}={value}"));
    }
""";

    static string KeyPath(string n) => $$"""
        namespace {{n}}.WebUI.ApiClients;

        /// <summary>A composite key: its values as URL path segments, e.g. "7/2" for api/orderlines/7/2.</summary>
        public interface IKeyPath
        {
            string ToPath();
        }

        /// <summary>A downloaded binary column.</summary>
        public sealed record FileDownload(byte[] Content, string FileName, string ContentType);

        """;

    static string FilesScript() => """
        // Saves bytes from .NET as a download (Shared/Components/FileField.razor imports this module).
        export function saveFile(fileName, contentType, bytes) {
          const url = URL.createObjectURL(new Blob([bytes], { type: contentType }));
          const link = document.createElement("a");
          link.href = url;
          link.download = fileName;
          document.body.appendChild(link);
          link.click();
          link.remove();
          setTimeout(() => URL.revokeObjectURL(url), 10000);
        }

        """;

    // The C# lives in FileField.razor.cs: Visual Studio's Razor editor misreads generic calls such as
    // InvokeAsync<IJSObjectReference> inside lambdas in an @code block as markup.
    internal static string FileField() => """
        @* A binary column in a dialog: its size, and Download, Upload or Replace, and Clear when it may be empty. *@

        <MudItem xs="12" sm="6">
            <MudText Typo="Typo.caption" Class="d-block">@Label</MudText>
            <div class="d-flex align-center gap-2 flex-wrap">
                <MudText Typo="Typo.body2">@SizeText</MudText>
                @if (Disabled)
                {
                    <MudText Typo="Typo.caption">@DisabledText</MudText>
                }
                else
                {
                    @if (HasContent)
                    {
                        <MudButton Size="MudBlazor.Size.Small" StartIcon="@Icons.Material.Filled.Download" Disabled="_busy" OnClick="DownloadAsync">Download</MudButton>
                    }
                    <MudFileUpload T="IBrowserFile" FilesChanged="UploadAsync" Disabled="_busy">
                        <ActivatorContent>
                            <MudButton Size="MudBlazor.Size.Small" StartIcon="@Icons.Material.Filled.Upload" Disabled="_busy">@UploadText</MudButton>
                        </ActivatorContent>
                    </MudFileUpload>
                    @if (CanClear)
                    {
                        <MudButton Size="MudBlazor.Size.Small" Color="Color.Error" StartIcon="@Icons.Material.Filled.Clear" Disabled="_busy" OnClick="ClearAsync">Clear</MudButton>
                    }
                }
                @if (_busy)
                {
                    <MudProgressCircular Size="MudBlazor.Size.Small" Indeterminate="true" />
                }
            </div>
        </MudItem>

        """;

    static string FileFieldCode(string n) => $$"""
        using {{n}}.WebUI.ApiClients;
        using Microsoft.AspNetCore.Components;
        using Microsoft.AspNetCore.Components.Forms;
        using Microsoft.JSInterop;
        using MudBlazor;

        namespace {{n}}.WebUI.Shared.Components;

        public partial class FileField
        {
            [Inject] IJSRuntime JS { get; set; } = null!;
            [Inject] ISnackbar Snackbar { get; set; } = null!;

            [Parameter, EditorRequired] public string Label { get; set; } = "";

            /// <summary>Size in bytes; null when empty.</summary>
            [Parameter] public int? Size { get; set; }

            /// <summary>Largest file accepted, in bytes.</summary>
            [Parameter] public long MaxSize { get; set; } = 25 * 1024 * 1024;

            /// <summary>No buttons, e.g. while the record isn't saved yet.</summary>
            [Parameter] public bool Disabled { get; set; }

            [Parameter] public string DisabledText { get; set; } = "Save first, then add the file.";

            [Parameter, EditorRequired] public Func<Task<FileDownload?>> Download { get; set; } = null!;

            /// <summary>Uploads the content with the file's name.</summary>
            [Parameter, EditorRequired] public Func<Stream, string, Task> Upload { get; set; } = null!;

            /// <summary>Empties the column; null when it can't be empty.</summary>
            [Parameter] public Func<Task>? Clear { get; set; }

            bool _busy;

            bool HasContent => Size.GetValueOrDefault() > 0;

            bool CanClear => Clear is not null && HasContent;

            string SizeText => HasContent ? FormatSize(Size.GetValueOrDefault()) : "Empty";

            string UploadText => HasContent ? "Replace" : "Upload";

            async Task DownloadAsync() => await RunAsync(async () =>
            {
                var file = await Download();
                if (file is null)
                {
                    return;
                }
                await using var module = await JS.InvokeAsync<IJSObjectReference>("import", "./js/files.js");
                await module.InvokeVoidAsync("saveFile", file.FileName, file.ContentType, file.Content);
            });

            async Task UploadAsync(IBrowserFile? file)
            {
                if (file is null)
                {
                    return;
                }
                if (file.Size > MaxSize)
                {
                    Snackbar.Add($"{file.Name} is {FormatSize(file.Size)}; {Label} takes at most {FormatSize(MaxSize)}.", Severity.Warning);
                    return;
                }
                await RunAsync(async () =>
                {
                    await using var stream = file.OpenReadStream(MaxSize);
                    await Upload(stream, file.Name);
                    Snackbar.Add($"{Label}: {file.Name} uploaded.", Severity.Success);
                });
            }

            async Task ClearAsync() => await RunAsync(async () =>
            {
                await Clear!();
                Snackbar.Add($"{Label} cleared.", Severity.Success);
            });

            async Task RunAsync(Func<Task> action)
            {
                _busy = true;
                try
                {
                    await action();
                }
                catch (ApiException exception)
                {
                    Snackbar.Add(exception.Summary, Severity.Error);
                }
                finally
                {
                    _busy = false;
                }
            }

            static string FormatSize(long bytes)
            {
                if (bytes < 1024)
                {
                    return $"{bytes} bytes";
                }
                return bytes < 1024 * 1024 ? $"{bytes / 1024.0:0.#} KB" : $"{bytes / (1024.0 * 1024):0.#} MB";
            }
        }

        """;

    static string RelatedListAttribute(string n) => $$"""
        using System.Reflection;

        namespace {{n}}.WebUI.Common;

        /// <summary>
        /// Marks a list page as a related list of another table's records: the page of the "Account" table's records
        /// shows a link to this page filtered by that record, e.g. Contacts → contacts?accountId=5. Generated on the child
        /// list page, once per foreign key with a dropdown.
        /// </summary>
        /// <param name="parentEntity">The entity the foreign key refers to, e.g. "Account".</param>
        /// <param name="title">Link text, e.g. "Contacts".</param>
        /// <param name="href">This page's address, e.g. "contacts"; its API is at api/{href}.</param>
        /// <param name="parameter">
        /// The query-string filter that takes the parent's key, e.g. "accountId"; for a parent with a composite key, one per
        /// key column in key order, comma-separated, e.g. "orderId,lineNo".
        /// </param>
        [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
        public sealed class RelatedListAttribute(string parentEntity, string title, string href, string parameter) : Attribute
        {
            public string ParentEntity { get; } = parentEntity;
            public string Title { get; } = title;
            public string Href { get; } = href;
            public string Parameter { get; } = parameter;

            {{RelatedListAddresses.TrimStart()}}
        }

        public static class RelatedLists
        {
            static readonly IReadOnlyList<RelatedListAttribute> All = typeof(RelatedLists).Assembly.GetTypes()
                .SelectMany(t => t.GetCustomAttributes<RelatedListAttribute>())
                .OrderBy(r => r.Title)
                .ToList();

            /// <summary>The lists of records that refer to the given entity, by title.</summary>
            public static IReadOnlyList<RelatedListAttribute> For(string parentEntity) =>
                All.Where(r => string.Equals(r.ParentEntity, parentEntity, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        """;

    static string RelatedRecords() => """
        @* Links from one record to the lists of records that refer to it (see Common/RelatedListAttribute.cs), with counts. *@
        @inject HttpClient Http
        @inject NavigationManager Navigation

        @if (_lists.Count > 0)
        {
            <MudDivider Class="my-4" />
            <MudText Typo="Typo.subtitle2" Class="mb-2">Related</MudText>
            <div class="d-flex flex-wrap gap-2">
                @foreach (var list in _lists)
                {
                    <MudButton Variant="Variant.Outlined" Size="Size.Small" OnClick="@(() => OpenAsync(list))">
                        @list.Title
                        @if (_counts.TryGetValue(list, out var count))
                        {
                            <MudChip T="string" Size="Size.Small" Class="ml-2 my-0">@count</MudChip>
                        }
                    </MudButton>
                }
            </div>
        }

        @code {
            /// <summary>The entity of the record shown, e.g. "Account".</summary>
            [Parameter, EditorRequired] public string Entity { get; set; } = "";

            /// <summary>The record's key.</summary>
            [Parameter, EditorRequired] public string Key { get; set; } = "";

            /// <summary>Called before leaving for a related list, e.g. to close the dialog showing the record.</summary>
            [Parameter] public EventCallback OnOpen { get; set; }

            IReadOnlyList<RelatedListAttribute> _lists = [];
            readonly Dictionary<RelatedListAttribute, int> _counts = [];

            protected override async Task OnParametersSetAsync()
            {
                _lists = RelatedLists.For(Entity);
                _counts.Clear();
                await Task.WhenAll(_lists.Select(CountAsync));
            }

            async Task CountAsync(RelatedListAttribute list)
            {
                try
                {
                    var page = await Http.GetFromJsonAsync<PageCount>(list.CountRequestFor(Key));
                    if (page is not null)
                    {
                        _counts[list] = page.TotalCount;
                    }
                }
                catch (Exception exception) when (exception is HttpRequestException or System.Text.Json.JsonException)
                {
                    // The link still works without a count.
                }
            }

            async Task OpenAsync(RelatedListAttribute list)
            {
                await OnOpen.InvokeAsync();
                Navigation.NavigateTo(list.PageFor(Key));
            }

            sealed record PageCount(int TotalCount);
        }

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

            {{ItemUrlAndFileMethods.TrimStart()}}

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

    static string Lookup(string n) => $$"""
        using System.Net.Http.Json;

        namespace {{n}}.WebUI.ApiClients;

        /// <summary>A record's id and display name, from a table's lookup endpoint (api/{table}/lookup).</summary>
        public sealed record LookupItem<TKey>(TKey Id, string Name);

        /// <summary>
        /// Calls the lookup endpoints for foreign-key dropdowns and for the names shown in lists. Errors become
        /// <see cref="ApiException"/>.
        /// </summary>
        public static class LookupApi
        {
            /// <summary>Records whose name contains <paramref name="search"/> (the first ones when it is empty).</summary>
            public static Task<IReadOnlyList<LookupItem<TKey>>> SearchAsync<TKey>(
                HttpClient http, string resource, string? search, CancellationToken cancellationToken = default)
            {
                var query = string.IsNullOrWhiteSpace(search) ? "" : $"&search={Uri.EscapeDataString(search.Trim())}";
                return GetAsync<TKey>(http, $"{resource}/lookup?take=20{query}", cancellationToken);
            }

            /// <summary>Names of the given records, by id. Ids that don't exist are left out.</summary>
            public static async Task<IReadOnlyDictionary<TKey, string>> NamesAsync<TKey>(
                HttpClient http, string resource, IEnumerable<TKey> ids, CancellationToken cancellationToken = default)
                where TKey : notnull
            {
                var distinct = ids.Distinct().Take(100).ToList();
                if (distinct.Count == 0)
                {
                    return new Dictionary<TKey, string>();
                }

                var query = string.Join("&", distinct.Select(id => $"ids={Uri.EscapeDataString(id.ToString()!)}"));
                var items = await GetAsync<TKey>(http, $"{resource}/lookup?{query}", cancellationToken);
                return items.ToDictionary(item => item.Id, item => item.Name);
            }

            static async Task<IReadOnlyList<LookupItem<TKey>>> GetAsync<TKey>(HttpClient http, string url, CancellationToken cancellationToken)
            {
                HttpResponseMessage response;
                try
                {
                    response = await http.GetAsync(url, cancellationToken);
                }
                catch (HttpRequestException exception)
                {
                    throw new ApiException(0, "The API could not be reached.", exception.Message);
                }

                using (response)
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        throw await ApiException.FromResponseAsync(response, cancellationToken);
                    }
                    return await response.Content.ReadFromJsonAsync<List<LookupItem<TKey>>>(cancellationToken) ?? [];
                }
            }
        }

        """;

    static string ApiAddress(string n) => $$"""
        namespace {{n}}.WebUI.ApiClients;

        /// <summary>
        /// Where the API is. Empty ApiBaseAddress (wwwroot/appsettings.json) means this app's own origin, which is the case when
        /// the WebApi project serves the app. In Development it points at the WebApi project's address, so the WebUI project
        /// can also run on its own (the API allows localhost origins in Development).
        /// </summary>
        public sealed record ApiAddress(Uri BaseAddress)
        {
            public static ApiAddress From(string? configured, string appBaseAddress) =>
                new(new Uri(string.IsNullOrWhiteSpace(configured) ? appBaseAddress : configured.TrimEnd('/') + "/"));

            /// <summary>An absolute URL on the API, for links and full-page navigation (Scalar, external sign-in).</summary>
            public string Url(string relativePath) => new Uri(BaseAddress, relativePath).ToString();
        }

        """;

    static string WebUiAppSettings() => """
        {
          "ApiBaseAddress": ""
        }

        """;

    // The WebApi project's http profile. When the API serves the app on that address the calls stay same-origin.
    static string WebUiAppSettingsDevelopment() => """
        {
          "ApiBaseAddress": "http://localhost:5080/"
        }

        """;

    static string WebUiLaunchSettings(string n) => $$"""
        {
          "$schema": "https://json.schemastore.org/launchsettings.json",
          "profiles": {
            "{{n}}.WebUI": {
              "commandName": "Project",
              "launchBrowser": true,
              "inspectUri": "{wsProtocol}://{url.hostname}:{url.port}/_framework/debug/ws-proxy?browser={browserInspectUri}",
              "applicationUrl": "http://localhost:5090",
              "environmentVariables": {
                "ASPNETCORE_ENVIRONMENT": "Development"
              }
            }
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
        @inject ApiAddress Api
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
                    <SidebarLink Href="@Api.Url("scalar")" Icon="ki-code" Target="_blank">API reference</SidebarLink>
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

    // legacy: the header as generated before it followed the template's markup exactly; kept so that an unchanged file
    // from then is still recognised (and upgraded) when sign-in is added.
    static string Topbar(string n, bool includeAuth, bool legacy = false) => $$"""
        @* Metronic demo1 header, as in the UI template: page title and breadcrumb on the left, actions on the right. *@{{(includeAuth ? TopbarAuthUsings(n) : "")}}
        @inject LayoutState Layout
        @inject NavigationManager Navigation
        @implements IDisposable

        <div class="topbar mt-header flex gap-4 items-center justify-between">
            <div class="flex items-center gap-2">
                <button type="button" class="mt-header-btn lg:hidden" title="Menu" @onclick="@(() => Layout.SetMobileSidebarOpen())">
                    <i class="ki-filled ki-menu"></i>
                </button>{{(legacy ? "" : TopbarMobileLogo())}}
                <div class="hidden lg:flex flex-col gap-0.5">
                    <span class="mt-page-title">@CurrentTitle</span>
                    <span class="mt-page-breadcrumb">
                        <span>{{n}}</span>
                        <i class="ki-filled ki-right text-[9px]"></i>
                        <span class="current">@CurrentTitle</span>
                    </span>
                </div>
            </div>

        {{(legacy ? LegacyTopbarActions : TopbarActions)}}{{(includeAuth ? TopbarUserMenu() : "")}}
            </div>
        </div>

        @code {{{(legacy ? LegacyTopbarTitle : TopbarTitle)}}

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

    static string TopbarMobileLogo() => """

                <a href="" class="lg:hidden flex items-center">
                    <img src="toggle-logo.png" class="h-7 w-7" alt="logo" />
                </a>
        """;

    // The template's header buttons.
    const string TopbarActions = """
            <div class="flex items-center gap-1.5">
                <button type="button" class="mt-header-btn" title="Toggle dark mode" @onclick="Layout.ToggleDarkMode">
                    <i class="@($"ki-filled {(Layout.IsDarkMode ? "ki-sun" : "ki-moon")}")"></i>
                </button>
        """;

    const string LegacyTopbarActions = """
            <div class="flex items-center gap-2">
                <MudTooltip Text="@(Layout.IsDarkMode ? "Light mode" : "Dark mode")">
                    <MudIconButton Class="mt-header-btn" OnClick="Layout.ToggleDarkMode" aria-label="Toggle dark mode">
                        <i class="@($"ki-filled {(Layout.IsDarkMode ? "ki-sun" : "ki-moon")}")"></i>
                    </MudIconButton>
                </MudTooltip>
        """;

    // As in the template: a table's title, otherwise the page's address in title case ("login" -> "Login").
    const string TopbarTitle = """

            string CurrentTitle
            {
                get
                {
                    var path = Navigation.ToBaseRelativePath(Navigation.Uri);
                    if (EntityPages.ForPath(path) is { } page) return page.Title;
                    var first = path.Split('?', '#')[0].Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                    return first is null
                        ? "Home"
                        : System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(Uri.UnescapeDataString(first).Replace('-', ' '));
                }
            }
        """;

    const string LegacyTopbarTitle = """

            string CurrentTitle => EntityPages.ForPath(Navigation.ToBaseRelativePath(Navigation.Uri))?.Title ?? "Home";
        """;

    static string TopbarAuthUsings(string n) => $"""

        @using Microsoft.AspNetCore.Components.Authorization
        @using {n}.WebUI.Auth
        @inject AuthService Auth
        """;

    // The user menu from the UI template's header: initials avatar, name, and Sign Out; a Sign In button when signed out.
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
                                <MudMenuItem OnClick="SignOutAsync" Icon="@Icons.Material.Filled.Logout">Sign Out</MudMenuItem>
                            </ChildContent>
                        </MudMenu>
                    </Authorized>
                    <NotAuthorized>
                        <MudButton Href="login" Variant="Variant.Text" Color="Color.Primary">Sign In</MudButton>
                    </NotAuthorized>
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
