namespace DynamicCRUD.CleanArchitecture;

/// <summary>
/// What a generated solution needs to run outside a development machine: health checks, JSON logs in Production, a
/// Dockerfile and a CI build. The files are solution files (written once); Program.cs is patched once to map the health
/// checks.
/// </summary>
public static class ProductionTemplates
{
    public const string DockerfilePath = "Dockerfile";
    public const string WorkflowPath = ".github/workflows/build.yml";

    public static string HealthCheckPath(string n) => $"src/{n}.WebApi/Infrastructure/DatabaseHealthCheck.cs";

    public static IEnumerable<(string Path, string Content)> All(string n, string dbContext)
    {
        yield return (DockerfilePath, Dockerfile(n));
        yield return (".dockerignore", DockerIgnore());
        yield return (WorkflowPath, Workflow(n));
        yield return ($"src/{n}.WebApi/appsettings.Production.json", AppSettingsProduction());
        yield return (HealthCheckPath(n), DatabaseHealthCheck(n, dbContext));
    }

    /// <summary>Present in the WebApi Program.cs once the health checks are mapped.</summary>
    public const string HealthChecksMarker = "MapHealthChecks";

    public const string HealthChecksRegistration =
        "// Health checks: /health/live answers while the app runs, /health/ready also needs the database (see README.md).\n" +
        "builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>(\"database\", tags: [\"ready\"]);";

    public const string HealthChecksEndpoints =
        "// Open to everyone, for load balancers and container orchestrators.\n" +
        "app.MapHealthChecks(\"/health/live\", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();\n" +
        "app.MapHealthChecks(\"/health/ready\", new HealthCheckOptions { Predicate = check => check.Tags.Contains(\"ready\") }).AllowAnonymous();";

    /// <summary>Edits to the WebApi Program.cs that register and map the health checks, as (anchor, replacement).</summary>
    public static IEnumerable<(string Anchor, string Replacement)> HealthChecksEdits() =>
    [
        ("using Scalar.AspNetCore;", "using Microsoft.AspNetCore.Diagnostics.HealthChecks;\nusing Scalar.AspNetCore;"),
        ("builder.Services.AddControllers();", "builder.Services.AddControllers();\n" + HealthChecksRegistration),
        ("app.Run();", HealthChecksEndpoints + "\n\napp.Run();"),
    ];

    static string DatabaseHealthCheck(string n, string dbContext) => $$"""
        using {{n}}.Infrastructure.Persistence;
        using Microsoft.Extensions.Diagnostics.HealthChecks;

        namespace {{n}}.WebApi.Infrastructure;

        /// <summary>Healthy when the database answers. Says nothing about why it doesn't: the endpoint is public.</summary>
        public sealed class DatabaseHealthCheck({{dbContext}} db) : IHealthCheck
        {
            public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
            {
                try
                {
                    return await db.Database.CanConnectAsync(cancellationToken)
                        ? HealthCheckResult.Healthy()
                        : HealthCheckResult.Unhealthy("The database can't be reached.");
                }
                catch (Exception exception)
                {
                    return HealthCheckResult.Unhealthy("The database can't be reached.", exception);
                }
            }
        }

        """;

    // One JSON object per log line, which log collectors (Docker, Kubernetes, Azure, Seq, ...) read as structured data.
    static string AppSettingsProduction() => """
        {
          "Logging": {
            "Console": {
              "FormatterName": "json",
              "FormatterOptions": {
                "IncludeScopes": true,
                "UseUtcTimestamp": true,
                "TimestampFormat": "yyyy-MM-ddTHH:mm:ss.fffZ"
              }
            }
          }
        }

        """;

    static string Dockerfile(string n) => $$"""
        # The API, which also serves the Blazor UI when the solution has one, in a small runtime image.
        # Settings come from environment variables; see "Running in production" in README.md.
        #
        #   docker build -t {{n.ToLowerInvariant()}} .
        #   docker run -p 8080:8080 -e ConnectionStrings__DefaultConnection="..." {{n.ToLowerInvariant()}}

        FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
        WORKDIR /source
        COPY . .
        RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages \
            dotnet publish src/{{n}}.WebApi/{{n}}.WebApi.csproj -c Release -o /app

        FROM mcr.microsoft.com/dotnet/aspnet:10.0
        WORKDIR /app
        COPY --from=build /app .
        # The image's non-root user; the app listens on port 8080.
        USER $APP_UID
        EXPOSE 8080
        ENTRYPOINT ["dotnet", "{{n}}.WebApi.dll"]

        """;

    static string DockerIgnore() => """
        **/bin/
        **/obj/
        **/.vs/
        **/*.user
        .git/
        .github/
        tests/
        Dockerfile
        .dockerignore
        **/*.env

        """;

    // GitHub Actions; Gitea and Forgejo Actions read .github/workflows too when there's no .gitea/workflows folder.
    static string Workflow(string n) => $$"""
        name: build

        on:
          push:
            branches: [main, master]
          pull_request:

        jobs:
          build:
            runs-on: ubuntu-latest
            steps:
              - uses: actions/checkout@v4
              - uses: actions/setup-dotnet@v4
                with:
                  dotnet-version: 10.0.x
              - run: dotnet restore {{n}}.slnx
              - run: dotnet build {{n}}.slnx -c Release --no-restore
              - run: dotnet test {{n}}.slnx -c Release --no-build

        """;

    public static string Readme(string n, bool includeAuth)
    {
        var image = n.ToLowerInvariant();
        var authRows = includeAuth
            ? "\n| `Jwt__Key` | Token signing key, base64, at least 32 bytes. Required. Use a new one, not the development key. |" +
              "\n| `Accounts__AdminEmail`, `Accounts__AdminPassword` | The first admin user, created on startup if missing. Remove them once it exists. |" +
              "\n| `Authentication__Google__ClientId`, `Authentication__Google__ClientSecret` (and `Microsoft`) | External sign-in, optional. |"
            : "";
        var keysNote = includeAuth
            ? "\nASP.NET Core keeps its data-protection keys (used by external sign-in) inside the container, so they change when" +
              "\nit is replaced, which only interrupts sign-ins in progress. Mount a volume at" +
              "\n`/home/app/.aspnet/DataProtection-Keys` to keep them."
            : "";
        return $$"""

            ## Running in production

            User secrets only exist on a development machine. Elsewhere, set the same keys as environment variables, with `__`
            in place of `:` (or in a key vault; `appsettings.Production.json` is for settings that aren't secret):

            | Environment variable | Purpose |
            |---|---|
            | `ConnectionStrings__DefaultConnection` | The database. Required. |{{authRows}}
            | `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | `true` behind a reverse proxy that terminates HTTPS, so the app sees the real scheme and client address. |

            The app stops at startup, saying which, when a required setting is missing. Outside Development the API reference
            (`/scalar`, `/openapi`) is off.

            **Health checks**, open to everyone: `/health/live` answers 200 while the app runs; `/health/ready` answers 200 only
            when the database can be reached, else 503. Point liveness probes at the first, and readiness probes or
            load-balancer checks at the second.

            **Logs** go to the console. In Production (`appsettings.Production.json`) each line is one JSON object with a UTC
            timestamp, level, category, message and the message's named values, ready for a log collector.

            **Docker:** the `Dockerfile` builds the API (and the Blazor UI it serves, when there is one) into the ASP.NET runtime
            image, which runs as a non-root user on port 8080:

            ```bash
            docker build -t {{image}} .
            docker run -p 8080:8080 --env-file production.env {{image}}
            ```

            `production.env` holds the variables above, one `NAME=value` per line; keep it out of source control. From a
            container, SQL Server is reached over TCP (`Server=host.docker.internal,1433;...` for one on the host) with SQL or
            Entra authentication: LocalDB and Windows authentication don't work there.{{keysNote}}

            **CI:** `.github/workflows/build.yml` restores, builds and runs the tests on every push to `main` or `master` and on
            pull requests (GitHub Actions; Gitea and Forgejo Actions read it too).

            """;
    }
}
