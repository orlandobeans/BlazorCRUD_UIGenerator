namespace DynamicCRUD.CleanArchitecture;

/// <summary>
/// Files that make up the empty Clean Architecture solution. They are written once and never overwritten,
/// so you can change them freely after the first generation.
/// </summary>
public static class SolutionTemplates
{
    public const string TargetFramework = "net10.0";
    public const string EfCoreVersion = "10.0.16";
    public const string AspNetCoreVersion = "10.0.16";
    // MediatR 12.5.0 is the last Apache-2.0 release; 13+ needs a commercial license key.
    public const string MediatRVersion = "12.5.0";
    public const string FluentValidationVersion = "12.2.0";
    public const string ScalarVersion = "3.5.0";

    /// <summary>Returns (relative path, content) for every solution-level file.</summary>
    public static IEnumerable<(string Path, string Content)> All(string n, string dbContext, string userSecretsId, bool includeUi = false)
    {
        yield return ($"{n}.slnx", Solution(n, includeUi));
        yield return ("Directory.Build.props", DirectoryBuildProps());
        yield return (".gitignore", GitIgnore());
        yield return ("README.md", Readme(n, includeUi) + ReadmeTests(n));

        yield return ($"src/{n}.Domain/{n}.Domain.csproj", DomainProject());

        yield return ($"src/{n}.Application/{n}.Application.csproj", ApplicationProject(n));
        yield return ($"src/{n}.Application/DependencyInjection.cs", ApplicationDependencyInjection(n));
        yield return ($"src/{n}.Application/Common/Interfaces/IApplicationDbContext.cs", ApplicationDbContextInterface(n));
        yield return ($"src/{n}.Application/Common/Behaviors/ValidationBehavior.cs", ValidationBehavior(n));
        yield return ($"src/{n}.Application/Common/Exceptions/NotFoundException.cs", NotFoundException(n));
        yield return (ConflictExceptionPath(n), ConflictException(n));
        yield return ($"src/{n}.Application/Common/Models/PagedResult.cs", PagedResult(n));
        yield return ($"src/{n}.Application/Common/Models/PagedQuery.cs", PagedQuery(n));
        yield return ($"src/{n}.Application/Common/Models/LookupItem.cs", LookupItem(n));
        yield return ($"src/{n}.Application/Common/Interfaces/ICurrentUser.cs", CurrentUserInterface(n));

        yield return ($"src/{n}.Infrastructure/{n}.Infrastructure.csproj", InfrastructureProject(n));
        yield return ($"src/{n}.Infrastructure/DependencyInjection.cs", InfrastructureDependencyInjection(n, dbContext));
        yield return ($"src/{n}.Infrastructure/Persistence/{dbContext}.cs", DbContext(n, dbContext));

        yield return ($"src/{n}.WebApi/{n}.WebApi.csproj", WebApiProject(n, userSecretsId));
        yield return ($"src/{n}.WebApi/Program.cs", Program(n));
        yield return ($"src/{n}.WebApi/Infrastructure/GlobalExceptionHandler.cs", GlobalExceptionHandler(n));
        yield return ($"src/{n}.WebApi/Infrastructure/HttpCurrentUser.cs", HttpCurrentUser(n));
        yield return (FileContentPath(n), FileContent(n));
        yield return ($"src/{n}.WebApi/appsettings.json", AppSettings());
        yield return ($"src/{n}.WebApi/appsettings.Development.json", AppSettingsDevelopment());
        yield return ($"src/{n}.WebApi/Properties/launchSettings.json", LaunchSettings());
    }

    static string Solution(string n, bool includeUi) => $"""
        <Solution>
          <Folder Name="/src/">
            <Project Path="src/{n}.Domain/{n}.Domain.csproj" />
            <Project Path="src/{n}.Application/{n}.Application.csproj" />
            <Project Path="src/{n}.Infrastructure/{n}.Infrastructure.csproj" />
            <Project Path="src/{n}.WebApi/{n}.WebApi.csproj" />{(includeUi ? $"\n    {SolutionProjectLine(UiSolutionTemplates.ProjectPath(n))}" : "")}
          </Folder>
          <Folder Name="/tests/">
            {SolutionProjectLine(TestTemplates.ProjectPath(n))}
          </Folder>
        </Solution>

        """;

    public static string SolutionProjectLine(string projectPath) => $"<Project Path=\"{projectPath}\" />";

    static string DirectoryBuildProps() => $"""
        <Project>
          <PropertyGroup>
            <TargetFramework>{TargetFramework}</TargetFramework>
            <Nullable>enable</Nullable>
            <ImplicitUsings>enable</ImplicitUsings>
          </PropertyGroup>
        </Project>

        """;

    static string GitIgnore() => """
        bin/
        obj/
        .vs/
        *.user
        *.env

        """;

    static string Readme(string n, bool includeUi) => Readme(n) + (includeUi ? ReadmeUi(n) : "");

    public static string ReadmeTests(string n) => $$"""

        ## Tests

        `tests/{{n}}.Application.Tests` runs each table's commands and queries the way the API does (MediatR, validation,
        the real DbContext with its mappings and query filters) on EF Core's in-memory database, with a fixed signed-in
        user and clock (`Common/TestHost.cs`). Each table gets `Features/<Plural>/<Entity>FeatureTests.cs`: create and
        read back, paging, not found, update, refusing a stale update (tables with rowversion or ChangedOn), validation
        and delete (soft or hard). That file is overwritten when the table is regenerated; put your own tests in other
        files.

        ```bash
        dotnet test
        ```

        The in-memory database doesn't enforce foreign keys, unique indexes, column sizes or SQL defaults, so these tests
        don't replace running against SQL Server.

        """;

    public static string ReadmeUi(string n) => $$"""

        ## Blazor UI (`{{n}}.WebUI`)

        A Blazor WebAssembly app built with MudBlazor, using the sidebar, header, theme and styles of the UI template it was
        generated from. Each table gets a list page (`Pages/<Plural>/Index.razor`: search, sortable columns, paging, delete)
        and an add/edit dialog (`<Entity>Dialog.razor`). It calls the Web API over HTTP only, through one typed client per table.

        The WebApi project serves the UI, so one command runs both:

        ```bash
        dotnet run --project src/{{n}}.WebApi
        ```

        Then open http://localhost:5080. You can also start `{{n}}.WebUI` on its own (http://localhost:5090), for example
        together with the API as multiple startup projects in Visual Studio: in Development it calls the API at
        `ApiBaseAddress` (`wwwroot/appsettings.Development.json`, http://localhost:5080), and the API allows localhost
        origins in Development. Start the API with its `http` profile (not IIS Express) so it listens on that address. New tables appear in
        the sidebar automatically: list pages carry an `[EntityPage]` attribute and API clients are registered by scanning.

        """;

    /// <summary>Items added to the WebApi project so it serves the WebUI project.</summary>
    public static string WebApiUiHostingItems(string n) => $"""
          <ItemGroup>
            <!-- Serves the Blazor WebAssembly UI ({n}.WebUI) from this API, so both share one origin. -->
            <PackageReference Include="Microsoft.AspNetCore.Components.WebAssembly.Server" Version="{AspNetCoreVersion}" />
            <ProjectReference Include="..\{n}.WebUI\{n}.WebUI.csproj" />
          </ItemGroup>


        """;

    /// <summary>Present in Program.cs once the services that fill audit columns are registered.</summary>
    public const string AuditServicesMarker = "HttpCurrentUser";

    /// <summary>Registers who is signed in and the clock, which handlers use to fill CreatedOn, ChangedBy and the like.</summary>
    public const string AuditServices =
        "// The signed-in user and the clock, for the audit columns (CreatedOn, ChangedBy, ...).\n" +
        "builder.Services.AddHttpContextAccessor();\n" +
        "builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();\n" +
        "builder.Services.AddSingleton(TimeProvider.System);";

    /// <summary>Edits to an existing WebApi Program.cs that add <see cref="AuditServices"/>, as (anchor, replacement).</summary>
    public static IEnumerable<(string Anchor, string Replacement)> AuditServicesEdits(string n) =>
    [
        ($"using {n}.Application;", $"using {n}.Application;\nusing {n}.Application.Common.Interfaces;"),
        ("builder.Services.AddControllers();", "builder.Services.AddControllers();\n" + AuditServices),
    ];

    static string CurrentUserInterface(string n) => $$"""
        namespace {{n}}.Application.Common.Interfaces;

        /// <summary>Who is making the request. Both are null when nobody is signed in.</summary>
        public interface ICurrentUser
        {
            string? UserId { get; }

            string? UserName { get; }
        }

        public static class CurrentUserExtensions
        {
            /// <summary>What audit columns such as CreatedBy record: the user name, else the id, cut to the column's length.</summary>
            public static string? AuditName(this ICurrentUser user, int? maxLength = null)
            {
                var name = user.UserName ?? user.UserId;
                return name is not null && maxLength is { } max && name.Length > max ? name[..max] : name;
            }
        }

        """;

    public static string FileContentPath(string n) => $"src/{n}.WebApi/Infrastructure/FileContent.cs";

    /// <summary>Helpers for the endpoints of binary columns: reading uploads and naming downloads.</summary>
    static string FileContent(string n) => $$"""
        namespace {{n}}.WebApi.Infrastructure;

        /// <summary>
        /// Reads uploaded files and names downloads for binary columns. The database keeps only the bytes, so the type is
        /// recognised from the first bytes for common formats (otherwise application/octet-stream and .bin).
        /// </summary>
        public static class FileContent
        {
            static readonly (byte[] Signature, int Offset, string ContentType, string Extension)[] Formats =
            [
                ([0x89, 0x50, 0x4E, 0x47], 0, "image/png", ".png"),
                ([0xFF, 0xD8, 0xFF], 0, "image/jpeg", ".jpg"),
                ("GIF8"u8.ToArray(), 0, "image/gif", ".gif"),
                ("WEBP"u8.ToArray(), 8, "image/webp", ".webp"),
                ("%PDF"u8.ToArray(), 0, "application/pdf", ".pdf"),
                ([0x50, 0x4B, 0x03, 0x04], 0, "application/zip", ".zip"),
            ];

            public static async Task<byte[]> ReadAsync(IFormFile file, CancellationToken cancellationToken)
            {
                using var stream = new MemoryStream();
                await file.CopyToAsync(stream, cancellationToken);
                return stream.ToArray();
            }

            public static string TypeOf(byte[] content) => Find(content)?.ContentType ?? "application/octet-stream";

            /// <summary>A download name: <paramref name="name"/> plus the extension of the content's type.</summary>
            public static string Name(string name, byte[] content) => name + (Find(content)?.Extension ?? ".bin");

            static (byte[] Signature, int Offset, string ContentType, string Extension)? Find(byte[] content) =>
                Formats.FirstOrDefault(f => content.Length >= f.Offset + f.Signature.Length
                    && content.AsSpan(f.Offset, f.Signature.Length).SequenceEqual(f.Signature)) is { Signature: not null } found
                    ? found
                    : null;
        }

        """;

    static string HttpCurrentUser(string n) => $$"""
        using System.Security.Claims;
        using {{n}}.Application.Common.Interfaces;

        namespace {{n}}.WebApi.Infrastructure;

        /// <summary>The signed-in user of the current HTTP request, from its claims.</summary>
        public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
        {
            ClaimsPrincipal? User => accessor.HttpContext?.User is { Identity.IsAuthenticated: true } user ? user : null;

            public string? UserId => User?.FindFirstValue("sub") ?? User?.FindFirstValue(ClaimTypes.NameIdentifier);

            public string? UserName => User?.Identity?.Name ?? User?.FindFirstValue("email") ?? User?.FindFirstValue(ClaimTypes.Email);
        }

        """;

    /// <summary>Present in Program.cs once the API allows the WebUI project's own dev address.</summary>
    public const string WebUiDevCorsMarker = "WebUiDev";

    /// <summary>
    /// Edits to the WebApi Program.cs that let the WebUI project call the API when it runs on its own port, as
    /// (anchor, replacement). Development only, and only from localhost.
    /// </summary>
    public static IEnumerable<(string Anchor, string Replacement)> WebUiDevCorsEdits() =>
    [
        ("builder.Services.AddControllers();",
         "builder.Services.AddControllers();\n" +
         "// Lets the WebUI project call the API when it runs on its own (Development only, see below): any localhost origin.\n" +
         "builder.Services.AddCors(options => options.AddPolicy(\"WebUiDev\", policy => policy\n" +
         "    .SetIsOriginAllowed(origin => Uri.TryCreate(origin, UriKind.Absolute, out var uri) && uri.IsLoopback)\n" +
         "    .AllowAnyHeader()\n" +
         "    .AllowAnyMethod()));"),
        ("// Serve the Blazor WebAssembly UI (the WebUI project) from this API.",
         "if (app.Environment.IsDevelopment())\n{\n    app.UseCors(\"WebUiDev\");\n}\n\n" +
         "// Serve the Blazor WebAssembly UI (the WebUI project) from this API."),
    ];

    /// <summary>Replaces "app.MapControllers();" in the WebApi Program.cs so the API also serves the WebUI project.</summary>
    public static string WebApiUiHostingPipeline() => """
        // Serve the Blazor WebAssembly UI (the WebUI project) from this API.
        app.UseBlazorFrameworkFiles();
        app.UseStaticFiles();

        app.MapControllers();

        // Unknown API routes stay 404s; every other path loads the UI, which does its own routing.
        app.MapFallback("/api/{**path}", () => Results.NotFound());
        app.MapFallbackToFile("index.html");
        """;

    static string Readme(string n) => $$"""
        # {{n}}

        Clean Architecture Web API generated by the Blazor CRUD UI Generator (DynamicCRUD).

        | Project | Contains | Depends on |
        |---|---|---|
        | `{{n}}.Domain` | Entities | nothing |
        | `{{n}}.Application` | CQRS commands and queries (MediatR), validators (FluentValidation), DTOs and mappings | Domain |
        | `{{n}}.Infrastructure` | EF Core DbContext and entity configurations | Application |
        | `{{n}}.WebApi` | Controllers, exception handling, OpenAPI | Application, Infrastructure |

        Each table lives in `src/{{n}}.Application/Features/<Plural>/`. Handlers, validators, EF configurations and
        controllers are found by assembly scanning, so adding a table never edits a shared file.

        ## Run

        The connection string is read from `ConnectionStrings:DefaultConnection`. The generator stores it in
        user secrets for the WebApi project, so it is not in source control. To change it:

        ```bash
        dotnet user-secrets set "ConnectionStrings:DefaultConnection" "<connection string>" --project src/{{n}}.WebApi
        ```

        ```bash
        dotnet run --project src/{{n}}.WebApi
        ```

        Then open http://localhost:5080/scalar for the API reference (Development only).

        ## Endpoints per table

        | Method | Route | Does |
        |---|---|---|
        | GET | `/api/<plural>?pageNumber=1&pageSize=20&search=&sortBy=&descending=false` | Paged, searchable, sortable list |
        | GET | `/api/<plural>/{id}` | One item, 404 if missing |
        | POST | `/api/<plural>` | Create, 201 with the new id |
        | PUT | `/api/<plural>/{id}` | Update, 204 |
        | DELETE | `/api/<plural>/{id}` | Delete, 204 |

        Validation failures return 400 with a `ValidationProblemDetails` body.

        ## Notes

        - MediatR is pinned to 12.5.0, the last Apache-2.0 release. Versions 13 and later need a commercial license key.
        - The schema is owned by the existing database; no EF migrations are generated.

        """;

    static string DomainProject() => """
        <Project Sdk="Microsoft.NET.Sdk">
        </Project>

        """;

    static string ApplicationProject(string n) => $"""
        <Project Sdk="Microsoft.NET.Sdk">

          <ItemGroup>
            <PackageReference Include="FluentValidation.DependencyInjectionExtensions" Version="{FluentValidationVersion}" />
            <PackageReference Include="MediatR" Version="{MediatRVersion}" />
            <PackageReference Include="Microsoft.EntityFrameworkCore" Version="{EfCoreVersion}" />
          </ItemGroup>

          <ItemGroup>
            <ProjectReference Include="..\{n}.Domain\{n}.Domain.csproj" />
          </ItemGroup>

        </Project>

        """;

    static string ApplicationDependencyInjection(string n) => $$"""
        using System.Reflection;
        using FluentValidation;
        using {{n}}.Application.Common.Behaviors;
        using Microsoft.Extensions.DependencyInjection;

        namespace {{n}}.Application;

        public static class DependencyInjection
        {
            public static IServiceCollection AddApplication(this IServiceCollection services)
            {
                var assembly = Assembly.GetExecutingAssembly();
                services.AddMediatR(cfg =>
                {
                    cfg.RegisterServicesFromAssembly(assembly);
                    cfg.AddOpenBehavior(typeof(ValidationBehavior<,>));
                });
                services.AddValidatorsFromAssembly(assembly);
                return services;
            }
        }

        """;

    static string ApplicationDbContextInterface(string n) => $$"""
        using Microsoft.EntityFrameworkCore;

        namespace {{n}}.Application.Common.Interfaces;

        /// <summary>
        /// The Application layer's view of the database. Implemented by the DbContext in Infrastructure.
        /// Set&lt;T&gt;() means a new entity needs no change here.
        /// </summary>
        public interface IApplicationDbContext
        {
            DbSet<TEntity> Set<TEntity>() where TEntity : class;

            Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
        }

        """;

    static string ValidationBehavior(string n) => $$"""
        using FluentValidation;
        using MediatR;

        namespace {{n}}.Application.Common.Behaviors;

        /// <summary>Runs every FluentValidation validator for a request before its handler.</summary>
        public sealed class ValidationBehavior<TRequest, TResponse>(IEnumerable<IValidator<TRequest>> validators)
            : IPipelineBehavior<TRequest, TResponse>
            where TRequest : notnull
        {
            public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
            {
                if (!validators.Any())
                {
                    return await next();
                }

                var context = new ValidationContext<TRequest>(request);
                var results = await Task.WhenAll(validators.Select(v => v.ValidateAsync(context, cancellationToken)));
                var failures = results.SelectMany(r => r.Errors).Where(f => f is not null).ToList();

                if (failures.Count != 0)
                {
                    throw new ValidationException(failures);
                }

                return await next();
            }
        }

        """;

    static string NotFoundException(string n) => $$"""
        namespace {{n}}.Application.Common.Exceptions;

        public sealed class NotFoundException(string entityName, object key)
            : Exception($"{entityName} with key '{key}' was not found.");

        """;

    public static string ConflictExceptionPath(string n) => $"src/{n}.Application/Common/Exceptions/ConflictException.cs";

    static string ConflictException(string n) => $$"""
        namespace {{n}}.Application.Common.Exceptions;

        /// <summary>The record changed after the client read it; the API answers 409 instead of overwriting.</summary>
        public sealed class ConflictException(string entityName, object key)
            : Exception($"Someone else saved {entityName} {key} after you opened it. Close and reopen it to see their changes, then make yours again.");

        """;

    /// <summary>Present in GlobalExceptionHandler.cs once it answers 409 for conflicts.</summary>
    public const string ConflictHandlingMarker = "ConflictException";

    /// <summary>The line the conflict case goes in front of, in GlobalExceptionHandler.cs.</summary>
    public const string ConflictHandlingAnchor = "NotFoundException notFound => new ProblemDetails";

    /// <summary>The switch case that turns a ConflictException into 409 problem details, indented like the anchor.</summary>
    public static string ConflictHandlingCase(string indent) =>
        $"{indent}ConflictException conflict => new ProblemDetails\n" +
        $"{indent}{{\n" +
        $"{indent}    Status = StatusCodes.Status409Conflict,\n" +
        $"{indent}    Title = \"This record has changed.\",\n" +
        $"{indent}    Detail = conflict.Message,\n" +
        $"{indent}}},\n";

    static string PagedResult(string n) => $$"""
        using Microsoft.EntityFrameworkCore;

        namespace {{n}}.Application.Common.Models;

        public sealed record PagedResult<T>(IReadOnlyList<T> Items, int PageNumber, int PageSize, int TotalCount)
        {
            public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
            public bool HasPreviousPage => PageNumber > 1;
            public bool HasNextPage => PageNumber < TotalPages;
        }

        public static class PagedResultExtensions
        {
            public static async Task<PagedResult<T>> ToPagedResultAsync<T>(
                this IQueryable<T> query, int pageNumber, int pageSize, CancellationToken cancellationToken)
            {
                var totalCount = await query.CountAsync(cancellationToken);
                var items = await query
                    .Skip((pageNumber - 1) * pageSize)
                    .Take(pageSize)
                    .ToListAsync(cancellationToken);
                return new PagedResult<T>(items, pageNumber, pageSize, totalCount);
            }
        }

        """;

    static string LookupItem(string n) => $$"""
        namespace {{n}}.Application.Common.Models;

        /// <summary>A record's id and display name, as the lookup endpoints return them for dropdowns.</summary>
        public sealed record LookupItem<TKey>(TKey Id, string Name);

        """;

    static string PagedQuery(string n) => $$"""
        using FluentValidation;

        namespace {{n}}.Application.Common.Models;

        /// <summary>Paging, search and sort options shared by every list query.</summary>
        public abstract record PagedQuery
        {
            public const int MaxPageSize = 100;

            public int PageNumber { get; set; } = 1;
            public int PageSize { get; set; } = 20;
            /// <summary>Text matched against the table's searchable columns.</summary>
            public string? Search { get; set; }
            /// <summary>Name of a sortable property. Defaults to the primary key.</summary>
            public string? SortBy { get; set; }
            public bool Descending { get; set; }
        }

        public abstract class PagedQueryValidator<TQuery> : AbstractValidator<TQuery> where TQuery : PagedQuery
        {
            protected PagedQueryValidator(IReadOnlyCollection<string> sortableProperties)
            {
                RuleFor(q => q.PageNumber).GreaterThanOrEqualTo(1);
                RuleFor(q => q.PageSize).InclusiveBetween(1, PagedQuery.MaxPageSize);
                RuleFor(q => q.SortBy)
                    .Must(s => s is null || sortableProperties.Contains(s, StringComparer.OrdinalIgnoreCase))
                    .WithMessage($"SortBy must be one of: {string.Join(", ", sortableProperties)}.");
            }
        }

        """;

    static string InfrastructureProject(string n) => $"""
        <Project Sdk="Microsoft.NET.Sdk">

          <ItemGroup>
            <PackageReference Include="Microsoft.EntityFrameworkCore.SqlServer" Version="{EfCoreVersion}" />
          </ItemGroup>

          <ItemGroup>
            <ProjectReference Include="..\{n}.Application\{n}.Application.csproj" />
          </ItemGroup>

        </Project>

        """;

    static string InfrastructureDependencyInjection(string n, string dbContext) => $$"""
        using {{n}}.Application.Common.Interfaces;
        using {{n}}.Infrastructure.Persistence;
        using Microsoft.EntityFrameworkCore;
        using Microsoft.Extensions.Configuration;
        using Microsoft.Extensions.DependencyInjection;

        namespace {{n}}.Infrastructure;

        public static class DependencyInjection
        {
            public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
            {
                var connectionString = configuration.GetConnectionString("DefaultConnection")
                    ?? throw new InvalidOperationException(
                        "Connection string 'DefaultConnection' is missing. Set it with dotnet user-secrets (see README.md).");

                services.AddDbContext<{{dbContext}}>(options => options.UseSqlServer(connectionString));
                services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<{{dbContext}}>());
                return services;
            }
        }

        """;

    static string DbContext(string n, string dbContext) => $$"""
        using {{n}}.Application.Common.Interfaces;
        using Microsoft.EntityFrameworkCore;

        namespace {{n}}.Infrastructure.Persistence;

        public class {{dbContext}}(DbContextOptions<{{dbContext}}> options) : DbContext(options), IApplicationDbContext
        {
            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                // Picks up every IEntityTypeConfiguration in Persistence/Configurations.
                modelBuilder.ApplyConfigurationsFromAssembly(typeof({{dbContext}}).Assembly);
                base.OnModelCreating(modelBuilder);
            }
        }

        """;

    static string WebApiProject(string n, string userSecretsId) => $"""
        <Project Sdk="Microsoft.NET.Sdk.Web">

          <PropertyGroup>
            <UserSecretsId>{userSecretsId}</UserSecretsId>
          </PropertyGroup>

          <ItemGroup>
            <PackageReference Include="Microsoft.AspNetCore.OpenApi" Version="{AspNetCoreVersion}" />
            <PackageReference Include="Scalar.AspNetCore" Version="{ScalarVersion}" />
          </ItemGroup>

          <ItemGroup>
            <ProjectReference Include="..\{n}.Application\{n}.Application.csproj" />
            <ProjectReference Include="..\{n}.Infrastructure\{n}.Infrastructure.csproj" />
          </ItemGroup>

        </Project>

        """;

    static string Program(string n) => $$"""
        using {{n}}.Application;
        using {{n}}.Application.Common.Interfaces;
        using {{n}}.Infrastructure;
        using {{n}}.WebApi.Infrastructure;
        using Scalar.AspNetCore;

        var builder = WebApplication.CreateBuilder(args);

        builder.Services.AddApplication();
        builder.Services.AddInfrastructure(builder.Configuration);

        builder.Services.AddControllers();
        {{AuditServices}}
        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
        builder.Services.AddOpenApi();

        var app = builder.Build();

        app.UseExceptionHandler();

        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi();
            app.MapScalarApiReference();
        }

        app.MapControllers();

        app.Run();

        """;

    static string GlobalExceptionHandler(string n) => $$"""
        using FluentValidation;
        using {{n}}.Application.Common.Exceptions;
        using Microsoft.AspNetCore.Diagnostics;
        using Microsoft.AspNetCore.Mvc;

        namespace {{n}}.WebApi.Infrastructure;

        /// <summary>Turns validation, conflict and not-found exceptions into 400, 409 and 404 problem details.</summary>
        internal sealed class GlobalExceptionHandler(IProblemDetailsService problemDetailsService) : IExceptionHandler
        {
            public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
            {
                ProblemDetails? problem = exception switch
                {
                    ValidationException validation => new ValidationProblemDetails(
                        validation.Errors
                            .GroupBy(e => e.PropertyName)
                            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray()))
                    {
                        Status = StatusCodes.Status400BadRequest,
                        Title = "One or more validation errors occurred.",
                    },
                    ConflictException conflict => new ProblemDetails
                    {
                        Status = StatusCodes.Status409Conflict,
                        Title = "This record has changed.",
                        Detail = conflict.Message,
                    },
                    NotFoundException notFound => new ProblemDetails
                    {
                        Status = StatusCodes.Status404NotFound,
                        Title = "Not found",
                        Detail = notFound.Message,
                    },
                    _ => null,
                };

                if (problem is null)
                {
                    return false; // let the default handler return a 500
                }

                httpContext.Response.StatusCode = problem.Status!.Value;
                return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
                {
                    HttpContext = httpContext,
                    ProblemDetails = problem,
                    Exception = exception,
                });
            }
        }

        """;

    static string AppSettings() => """
        {
          "Logging": {
            "LogLevel": {
              "Default": "Information",
              "Microsoft.AspNetCore": "Warning"
            }
          },
          "AllowedHosts": "*"
        }

        """;

    static string AppSettingsDevelopment() => """
        {
          "Logging": {
            "LogLevel": {
              "Default": "Information",
              "Microsoft.AspNetCore": "Warning",
              "Microsoft.EntityFrameworkCore.Database.Command": "Information"
            }
          }
        }

        """;

    static string LaunchSettings() => """
        {
          "$schema": "https://json.schemastore.org/launchsettings.json",
          "profiles": {
            "http": {
              "commandName": "Project",
              "dotnetRunMessages": true,
              "launchBrowser": true,
              "launchUrl": "scalar",
              "applicationUrl": "http://localhost:5080",
              "environmentVariables": {
                "ASPNETCORE_ENVIRONMENT": "Development"
              }
            }
          }
        }

        """;
}
