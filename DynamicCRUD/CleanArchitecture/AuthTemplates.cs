namespace DynamicCRUD.CleanArchitecture;

/// <summary>
/// Sign-in for the generated Web API: ASP.NET Core Identity on the database's AspNet* tables (created when missing), JWT
/// access tokens with rotating refresh tokens, optional Google and Microsoft accounts, and a seeded admin user.
/// Files are written once; the Infrastructure project and Program.cs are patched once (see the generator).
/// </summary>
public static class AuthTemplates
{
    /// <summary>Present in Program.cs once authentication has been added.</summary>
    public const string ProgramMarker = "AddIdentityInfrastructure";

    /// <summary>Present in the Infrastructure project once its sign-in packages have been added.</summary>
    public const string InfrastructureMarker = "Microsoft.AspNetCore.Identity.EntityFrameworkCore";

    public const string AdminRole = "Admin";

    public static IEnumerable<(string Path, string Content)> All(string n)
    {
        var identity = $"src/{n}.Infrastructure/Identity";
        yield return ($"{identity}/ApplicationUser.cs", ApplicationUser(n));
        yield return ($"{identity}/AuthDbContext.cs", AuthDbContext(n));
        yield return ($"{identity}/AuthOptions.cs", AuthOptions(n));
        yield return ($"{identity}/TokenService.cs", TokenService(n));
        yield return ($"{identity}/ExternalLoginCodes.cs", ExternalLoginCodes(n));
        yield return ($"{identity}/IdentityRegistration.cs", IdentityRegistration(n));

        yield return ($"src/{n}.WebApi/Controllers/AuthController.cs", AuthController(n));
        yield return ($"src/{n}.WebApi/Infrastructure/BearerSecuritySchemeTransformer.cs", BearerSecuritySchemeTransformer(n));
        yield return (AppRolesPath(n), AppRoles(n));
        yield return ($"src/{n}.WebApi/Controllers/UserRolesController.cs", UserRolesController(n));
    }

    /// <summary>Present once roles guard the API; generated controllers then use its constants.</summary>
    public static string AppRolesPath(string n) => $"src/{n}.WebApi/Infrastructure/AppRoles.cs";

    static string AppRoles(string n) => $$"""
        namespace {{n}}.WebApi.Infrastructure;

        /// <summary>
        /// Who may change what. Reading needs only a signed-in user (Program.cs); the generated controllers use these lists
        /// on their add, edit and delete endpoints. Change them here, and in the WebUI's Auth/AppRoles.cs, which hides
        /// the buttons the API would refuse. A list is roles separated by commas.
        /// </summary>
        public static class AppRoles
        {
            public const string Admin = "{{AdminRole}}";
            public const string Editor = "Editor";

            /// <summary>May add and edit records.</summary>
            public const string Editors = Admin + "," + Editor;

            /// <summary>May delete records.</summary>
            public const string Deleters = Admin;

            /// <summary>May change the users table and assign roles (the Users and roles page).</summary>
            public const string UserManagers = Admin;

            /// <summary>Roles offered on the Users and roles page. Other roles a user has are left alone.</summary>
            public static readonly IReadOnlyList<string> Assignable = [Admin, Editor];
        }

        """;

    static string UserRolesController(string n) => $$"""
        using System.Security.Claims;
        using {{n}}.Infrastructure.Identity;
        using {{n}}.WebApi.Infrastructure;
        using Microsoft.AspNetCore.Authorization;
        using Microsoft.AspNetCore.Identity;
        using Microsoft.AspNetCore.Mvc;
        using Microsoft.EntityFrameworkCore;

        namespace {{n}}.WebApi.Controllers;

        /// <summary>Lists sign-in accounts and assigns their roles. Admins only (AppRoles.UserManagers).</summary>
        [ApiController]
        [Route("api/admin/users")]
        [Authorize(Roles = AppRoles.UserManagers)]
        public sealed class UserRolesController(UserManager<ApplicationUser> users, RoleManager<IdentityRole> roles) : ControllerBase
        {
            public sealed record UserRoles(string Id, string? UserName, string? Email, IReadOnlyList<string> Roles);
            public sealed record RolesUpdate(IReadOnlyList<string> Roles);

            /// <summary>The roles that can be assigned.</summary>
            [HttpGet("roles")]
            public IReadOnlyList<string> Assignable() => AppRoles.Assignable;

            /// <summary>Accounts (up to 200, by email) with their roles; ?search= matches the email or user name.</summary>
            [HttpGet]
            public async Task<IReadOnlyList<UserRoles>> GetAll(string? search, CancellationToken cancellationToken)
            {
                var query = users.Users.AsNoTracking();
                if (!string.IsNullOrWhiteSpace(search))
                {
                    var text = search.Trim();
                    query = query.Where(u => (u.Email != null && u.Email.Contains(text)) || (u.UserName != null && u.UserName.Contains(text)));
                }

                var accounts = await query.OrderBy(u => u.Email).ThenBy(u => u.UserName).Take(200).ToListAsync(cancellationToken);
                var result = new List<UserRoles>(accounts.Count);
                foreach (var account in accounts)
                {
                    var assigned = await users.GetRolesAsync(account);
                    result.Add(new UserRoles(account.Id, account.UserName, account.Email, assigned.Order().ToList()));
                }
                return result;
            }

            /// <summary>
            /// Sets which of the assignable roles an account has. Takes effect when its access token is next refreshed
            /// (within 15 minutes) or at its next sign-in.
            /// </summary>
            [HttpPut("{id}/roles")]
            [ProducesResponseType(StatusCodes.Status204NoContent)]
            [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
            [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
            public async Task<IActionResult> SetRoles(string id, RolesUpdate update)
            {
                var account = await users.FindByIdAsync(id);
                if (account is null)
                {
                    return Problem(statusCode: StatusCodes.Status404NotFound, title: "There is no such account.");
                }

                var unknown = update.Roles.Where(r => !AppRoles.Assignable.Contains(r, StringComparer.OrdinalIgnoreCase)).ToList();
                if (unknown.Count > 0)
                {
                    return Problem(statusCode: StatusCodes.Status400BadRequest, title: $"Unknown role: {string.Join(", ", unknown)}.");
                }
                var wanted = AppRoles.Assignable.Where(r => update.Roles.Contains(r, StringComparer.OrdinalIgnoreCase)).ToList();

                var signedInId = User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
                if (account.Id == signedInId && !wanted.Contains(AppRoles.Admin))
                {
                    return Problem(statusCode: StatusCodes.Status400BadRequest,
                        title: "You can't remove your own Admin role. Ask another admin to do it.");
                }

                foreach (var role in wanted)
                {
                    if (!await roles.RoleExistsAsync(role))
                    {
                        await roles.CreateAsync(new IdentityRole(role));
                    }
                }

                var current = await users.GetRolesAsync(account);
                var remove = current.Where(r => AppRoles.Assignable.Contains(r) && !wanted.Contains(r)).ToList();
                var add = wanted.Where(r => !current.Contains(r)).ToList();
                var result = IdentityResult.Success;
                if (remove.Count > 0)
                {
                    result = await users.RemoveFromRolesAsync(account, remove);
                }
                if (result.Succeeded && add.Count > 0)
                {
                    result = await users.AddToRolesAsync(account, add);
                }
                return result.Succeeded
                    ? NoContent()
                    : Problem(statusCode: StatusCodes.Status400BadRequest, title: string.Join(" ", result.Errors.Select(e => e.Description)));
            }
        }

        """;

    /// <summary>Items added to the Infrastructure project for Identity, JWT bearer and the external providers.</summary>
    public static string InfrastructureItems() => $"""
          <ItemGroup>
            <!-- Sign-in: ASP.NET Core Identity on EF Core, JWT bearer tokens, and Google and Microsoft accounts. -->
            <FrameworkReference Include="Microsoft.AspNetCore.App" />
            <PackageReference Include="Microsoft.AspNetCore.Identity.EntityFrameworkCore" Version="{SolutionTemplates.AspNetCoreVersion}" />
            <PackageReference Include="Microsoft.AspNetCore.Authentication.JwtBearer" Version="{SolutionTemplates.AspNetCoreVersion}" />
            <PackageReference Include="Microsoft.AspNetCore.Authentication.Google" Version="{SolutionTemplates.AspNetCoreVersion}" />
            <PackageReference Include="Microsoft.AspNetCore.Authentication.MicrosoftAccount" Version="{SolutionTemplates.AspNetCoreVersion}" />
            <!-- JwtBearer brings Microsoft.IdentityModel 8.x, which would resolve Microsoft.Bcl.Cryptography 10.0.2
                 (CVE-2026-128145, fixed in 10.0.16). -->
            <PackageReference Include="Microsoft.Bcl.Cryptography" Version="{SolutionTemplates.AspNetCoreVersion}" />
          </ItemGroup>


        """;

    /// <summary>
    /// Edits to the WebApi Program.cs, as (anchor, replacement, what to do by hand when the anchor is missing).
    /// Applied in order, each once.
    /// </summary>
    public static IEnumerable<(string Anchor, string Replacement, string Manual)> ProgramEdits(string n) =>
    [
        ($"using {n}.Infrastructure;",
         $"using {n}.Infrastructure;\nusing {n}.Infrastructure.Identity;",
         $"add using {n}.Infrastructure.Identity;"),
        ("builder.Services.AddInfrastructure(builder.Configuration);",
         "builder.Services.AddInfrastructure(builder.Configuration);\nbuilder.Services.AddIdentityInfrastructure(builder.Configuration);",
         "call builder.Services.AddIdentityInfrastructure(builder.Configuration);"),
        ("builder.Services.AddOpenApi();",
         "// Scalar shows an Authorize button for pasting an access token.\nbuilder.Services.AddOpenApi(options => options.AddDocumentTransformer<BearerSecuritySchemeTransformer>());",
         "register BearerSecuritySchemeTransformer with AddOpenApi so Scalar can send a token"),
        ("app.MapControllers();",
         "app.UseAuthentication();\napp.UseAuthorization();\n\n" +
         "// Every API endpoint needs a signed-in user unless it is marked [AllowAnonymous] (see AuthController).\n" +
         "app.MapControllers().RequireAuthorization();",
         "add app.UseAuthentication(), app.UseAuthorization() and .RequireAuthorization() on app.MapControllers() — until then the API is open to anyone"),
        ("app.Run();",
         "// Creates the Identity tables when the database has none, and the admin user from configuration.\nawait app.InitializeIdentityAsync();\n\napp.Run();",
         "call await app.InitializeIdentityAsync(); before app.Run()"),
    ];

    public static string Readme(string n) => $$"""

        ## Authentication

        The API uses ASP.NET Core Identity on the database's `AspNet*` tables (they are created on startup when the database
        has none) and issues JWT access tokens (15 minutes) with refresh tokens (14 days). Every endpoint needs a signed-in
        user; `AuthController` (`/api/auth`) has the anonymous ones: `login`, `register`, `refresh`, `logout`, `options` and
        the external sign-in routes. The Blazor UI signs in at `/login` and refreshes tokens on its own.

        Settings (user secrets for anything secret):

        | Key | Purpose |
        |---|---|
        | `Jwt:Key` | Signing key, base64, at least 32 bytes. Generated into user secrets. |
        | `Jwt:Issuer`, `Jwt:Audience`, `Jwt:AccessTokenMinutes`, `Jwt:RefreshTokenDays` | Optional overrides. |
        | `Accounts:AllowRegistration` | `false` turns off self-registration (default `true`). |
        | `Accounts:AdminEmail`, `Accounts:AdminPassword` | Admin user created on startup if missing, in the `Admin` role. Generated into user secrets. |
        | `Authentication:Google:ClientId`, `Authentication:Google:ClientSecret` | Turns on "Continue with Google". |
        | `Authentication:Microsoft:ClientId`, `Authentication:Microsoft:ClientSecret` | Turns on "Continue with Microsoft". |

        ```bash
        dotnet user-secrets list --project src/{{n}}.WebApi
        dotnet user-secrets set "Authentication:Google:ClientId" "<client id>" --project src/{{n}}.WebApi
        ```

        The external providers' redirect URIs are `http://localhost:5080/signin-google` and
        `http://localhost:5080/signin-microsoft` (use your real host in production). A Google or Microsoft account whose email
        already belongs to a local account is not linked automatically; that user signs in with their password.

        ### Roles

        Anyone signed in can view. `src/{{n}}.WebApi/Infrastructure/AppRoles.cs` decides who may change things, and the
        generated controllers use it on their add, edit and delete endpoints:

        | Role | May |
        |---|---|
        | (none) | View everything. New and existing accounts start here. |
        | `Editor` | Also add and edit records. |
        | `Admin` | Also delete records, change the users table and assign roles. |

        Admins assign roles on the UI's *Users and roles* page (`/admin/users`, `api/admin/users`); nobody gets one
        automatically. A change applies when that person's access token is next refreshed. The UI hides buttons the API would
        refuse using `src/{{n}}.WebUI/Auth/AppRoles.cs`; keep the two files in step when you change them.

        Notes:

        - Refresh tokens are kept hashed in `AspNetUserTokens`, one per user, so signing in on a second device ends the first
          device's session when its access token expires.
        - External sign-in hands the UI a one-minute, one-time code held in memory, so it needs a single API instance (or a
          shared cache) behind a load balancer.
        - Failed passwords lock an account for 15 minutes after 5 attempts.

        """;

    static string ApplicationUser(string n) => $$"""
        using Microsoft.AspNetCore.Identity;

        namespace {{n}}.Infrastructure.Identity;

        /// <summary>A user in AspNetUsers. Add properties here only together with matching columns.</summary>
        public class ApplicationUser : IdentityUser;

        """;

    static string AuthDbContext(string n) => $$"""
        using Microsoft.AspNetCore.Identity;
        using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
        using Microsoft.EntityFrameworkCore;

        namespace {{n}}.Infrastructure.Identity;

        /// <summary>
        /// The Identity tables (AspNetUsers, AspNetRoles, ...). Kept apart from the application's DbContext, so sign-in never
        /// mixes with the generated table features.
        /// </summary>
        public class AuthDbContext(DbContextOptions<AuthDbContext> options) : IdentityDbContext<ApplicationUser>(options);

        """;

    static string AuthOptions(string n) => $$"""
        using Microsoft.IdentityModel.Tokens;

        namespace {{n}}.Infrastructure.Identity;

        /// <summary>The "Jwt" configuration section.</summary>
        public sealed class JwtOptions
        {
            public const string SectionName = "Jwt";

            public string Issuer { get; set; } = "{{n}}";
            public string Audience { get; set; } = "{{n}}";

            /// <summary>Base64 signing key of at least 32 bytes. Kept in user secrets, never in appsettings.json.</summary>
            public string Key { get; set; } = "";

            public int AccessTokenMinutes { get; set; } = 15;
            public int RefreshTokenDays { get; set; } = 14;

            public SymmetricSecurityKey SigningKey()
            {
                byte[] bytes;
                try
                {
                    bytes = Convert.FromBase64String(Key);
                }
                catch (FormatException)
                {
                    bytes = [];
                }

                if (bytes.Length < 32)
                {
                    throw new InvalidOperationException(
                        "Jwt:Key must be a base64 key of at least 32 bytes. Set it with dotnet user-secrets (see README.md).");
                }
                return new SymmetricSecurityKey(bytes);
            }
        }

        /// <summary>The "Accounts" configuration section.</summary>
        public sealed class AccountOptions
        {
            public const string SectionName = "Accounts";

            /// <summary>Lets anyone create an account on the register page or with Google or Microsoft.</summary>
            public bool AllowRegistration { get; set; } = true;

            /// <summary>Created on startup in the Admin role when both are set and no user has this email.</summary>
            public string? AdminEmail { get; set; }
            public string? AdminPassword { get; set; }
        }

        """;

    static string TokenService(string n) => $$"""
        using System.Security.Cryptography;
        using System.Text;
        using Microsoft.AspNetCore.Identity;
        using Microsoft.Extensions.Options;
        using Microsoft.IdentityModel.JsonWebTokens;
        using Microsoft.IdentityModel.Tokens;

        namespace {{n}}.Infrastructure.Identity;

        /// <summary>What the API returns after signing in or refreshing.</summary>
        public sealed record AuthTokens(string AccessToken, DateTimeOffset AccessTokenExpiresAt, string RefreshToken);

        /// <summary>
        /// Issues JWT access tokens and refresh tokens. A refresh token is "{userId}.{secret}"; only a SHA-256 hash of the
        /// secret and its expiry are stored, in AspNetUserTokens. Each refresh replaces it, so a used token can't be replayed.
        /// </summary>
        public sealed class TokenService(UserManager<ApplicationUser> users, IOptions<JwtOptions> options, TimeProvider time)
        {
            const string RefreshTokenName = "RefreshToken";

            readonly JwtOptions _jwt = options.Value;

            public async Task<AuthTokens> IssueAsync(ApplicationUser user)
            {
                var now = time.GetUtcNow();
                var expires = now.AddMinutes(_jwt.AccessTokenMinutes);

                var claims = new Dictionary<string, object>
                {
                    [JwtRegisteredClaimNames.Sub] = user.Id,
                    [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString(),
                    ["name"] = user.UserName ?? user.Email ?? user.Id,
                };
                if (!string.IsNullOrEmpty(user.Email))
                {
                    claims[JwtRegisteredClaimNames.Email] = user.Email;
                }
                var roles = await users.GetRolesAsync(user);
                if (roles.Count > 0)
                {
                    claims["role"] = roles.ToArray();
                }

                var accessToken = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
                {
                    Issuer = _jwt.Issuer,
                    Audience = _jwt.Audience,
                    IssuedAt = now.UtcDateTime,
                    NotBefore = now.UtcDateTime,
                    Expires = expires.UtcDateTime,
                    Claims = claims,
                    SigningCredentials = new SigningCredentials(_jwt.SigningKey(), SecurityAlgorithms.HmacSha256),
                });

                var secret = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
                var refreshExpires = now.AddDays(_jwt.RefreshTokenDays);
                await users.SetAuthenticationTokenAsync(
                    user, _jwt.Issuer, RefreshTokenName, $"{Hash(secret)}|{refreshExpires.ToUnixTimeSeconds()}");

                return new AuthTokens(accessToken, expires, $"{user.Id}.{secret}");
            }

            /// <summary>The user a refresh token belongs to, when it is that user's current, unexpired token.</summary>
            public async Task<ApplicationUser?> FindUserAsync(string? refreshToken)
            {
                var separator = refreshToken?.LastIndexOf('.') ?? -1;
                if (separator <= 0) return null;

                var user = await users.FindByIdAsync(refreshToken![..separator]);
                if (user is null) return null;

                var stored = (await users.GetAuthenticationTokenAsync(user, _jwt.Issuer, RefreshTokenName))?.Split('|');
                if (stored is not { Length: 2 } || !long.TryParse(stored[1], out var expiresAt)) return null;
                if (DateTimeOffset.FromUnixTimeSeconds(expiresAt) <= time.GetUtcNow()) return null;

                var matches = CryptographicOperations.FixedTimeEquals(
                    Encoding.ASCII.GetBytes(Hash(refreshToken[(separator + 1)..])), Encoding.ASCII.GetBytes(stored[0]));
                return matches && !await users.IsLockedOutAsync(user) ? user : null;
            }

            public Task RevokeAsync(ApplicationUser user) =>
                users.RemoveAuthenticationTokenAsync(user, _jwt.Issuer, RefreshTokenName);

            static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
        }

        """;

    static string ExternalLoginCodes(string n) => $$"""
        using System.Security.Cryptography;
        using Microsoft.Extensions.Caching.Memory;
        using Microsoft.IdentityModel.Tokens;

        namespace {{n}}.Infrastructure.Identity;

        /// <summary>
        /// One-time codes that hand an external sign-in (Google, Microsoft) to the Blazor UI: the API redirects to the UI with
        /// a code, and the UI swaps it for tokens. Codes last a minute and work once. Held in memory, so one API instance only.
        /// </summary>
        public sealed class ExternalLoginCodes(IMemoryCache cache)
        {
            static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);

            public string Create(string userId)
            {
                var code = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
                cache.Set(CacheKey(code), userId, Lifetime);
                return code;
            }

            /// <summary>The user id for a code, or null when it is unknown, expired or already used.</summary>
            public string? Redeem(string? code)
            {
                if (string.IsNullOrEmpty(code) || !cache.TryGetValue(CacheKey(code), out string? userId)) return null;
                cache.Remove(CacheKey(code));
                return userId;
            }

            static string CacheKey(string code) => $"external-login:{code}";
        }

        """;

    static string IdentityRegistration(string n) => $$"""
        using Microsoft.AspNetCore.Authentication.JwtBearer;
        using Microsoft.AspNetCore.Identity;
        using Microsoft.EntityFrameworkCore;
        using Microsoft.EntityFrameworkCore.Infrastructure;
        using Microsoft.EntityFrameworkCore.Storage;
        using Microsoft.Extensions.Configuration;
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Extensions.Hosting;
        using Microsoft.Extensions.Logging;
        using Microsoft.Extensions.Options;
        using Microsoft.IdentityModel.Tokens;

        namespace {{n}}.Infrastructure.Identity;

        public static class IdentityRegistration
        {
            public const string AdminRole = "{{AdminRole}}";

            public static IServiceCollection AddIdentityInfrastructure(this IServiceCollection services, IConfiguration configuration)
            {
                var connectionString = configuration.GetConnectionString("DefaultConnection")
                    ?? throw new InvalidOperationException(
                        "Connection string 'DefaultConnection' is missing. Set it with dotnet user-secrets (see README.md).");
                services.AddDbContext<AuthDbContext>(options => options.UseSqlServer(connectionString));

                services.AddIdentityCore<ApplicationUser>(options =>
                    {
                        options.User.RequireUniqueEmail = true;
                        options.Lockout.MaxFailedAccessAttempts = 5;
                        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                        // The schema of tables made by earlier ASP.NET Core Identity versions (no passkeys table).
                        options.Stores.SchemaVersion = IdentitySchemaVersions.Version1;
                    })
                    .AddRoles<IdentityRole>()
                    .AddEntityFrameworkStores<AuthDbContext>()
                    .AddSignInManager()
                    .AddDefaultTokenProviders();

                var jwtSection = configuration.GetSection(JwtOptions.SectionName);
                services.Configure<JwtOptions>(jwtSection);
                services.Configure<AccountOptions>(configuration.GetSection(AccountOptions.SectionName));
                var jwt = jwtSection.Get<JwtOptions>() ?? new JwtOptions();
                var signingKey = jwt.SigningKey(); // fails at startup, with a clear message, when Jwt:Key is missing

                var authentication = services
                    .AddAuthentication(options =>
                    {
                        options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
                        options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
                    })
                    .AddJwtBearer(options =>
                    {
                        options.MapInboundClaims = false;
                        options.TokenValidationParameters = new TokenValidationParameters
                        {
                            ValidIssuer = jwt.Issuer,
                            ValidAudience = jwt.Audience,
                            IssuerSigningKey = signingKey,
                            ValidateIssuer = true,
                            ValidateAudience = true,
                            ValidateLifetime = true,
                            ValidateIssuerSigningKey = true,
                            ClockSkew = TimeSpan.FromSeconds(30),
                            NameClaimType = "name",
                            RoleClaimType = "role",
                        };
                    })
                    // Holds a Google or Microsoft sign-in between their redirect back and the hand-over to the UI.
                    .AddCookie(IdentityConstants.ExternalScheme, options =>
                    {
                        options.Cookie.Name = "{{n}}.External";
                        options.ExpireTimeSpan = TimeSpan.FromMinutes(10);
                    });

                // External providers are on only when their client id and secret are configured (user secrets).
                var google = configuration.GetSection("Authentication:Google");
                if (!string.IsNullOrEmpty(google["ClientId"]) && !string.IsNullOrEmpty(google["ClientSecret"]))
                {
                    authentication.AddGoogle(options =>
                    {
                        options.ClientId = google["ClientId"]!;
                        options.ClientSecret = google["ClientSecret"]!;
                        options.SignInScheme = IdentityConstants.ExternalScheme;
                    });
                }

                var microsoft = configuration.GetSection("Authentication:Microsoft");
                if (!string.IsNullOrEmpty(microsoft["ClientId"]) && !string.IsNullOrEmpty(microsoft["ClientSecret"]))
                {
                    authentication.AddMicrosoftAccount(options =>
                    {
                        options.ClientId = microsoft["ClientId"]!;
                        options.ClientSecret = microsoft["ClientSecret"]!;
                        options.SignInScheme = IdentityConstants.ExternalScheme;
                    });
                }

                services.AddAuthorization();
                services.AddMemoryCache();
                services.AddSingleton(TimeProvider.System);
                services.AddSingleton<ExternalLoginCodes>();
                services.AddScoped<TokenService>();
                return services;
            }

            /// <summary>
            /// Creates the Identity tables when the database has none, then the admin user (in the Admin role) when
            /// Accounts:AdminEmail and Accounts:AdminPassword are set and no user has that email yet.
            /// </summary>
            public static async Task InitializeIdentityAsync(this IHost host)
            {
                using var scope = host.Services.CreateScope();
                var services = scope.ServiceProvider;
                var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(IdentityRegistration));

                var db = services.GetRequiredService<AuthDbContext>();
                var tableCount = await db.Database
                    .SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_NAME = 'AspNetUsers'")
                    .SingleAsync();
                if (tableCount == 0)
                {
                    await db.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
                    logger.LogInformation("Created the ASP.NET Core Identity tables.");
                }

                var accounts = services.GetRequiredService<IOptions<AccountOptions>>().Value;
                if (string.IsNullOrWhiteSpace(accounts.AdminEmail) || string.IsNullOrWhiteSpace(accounts.AdminPassword)) return;

                var users = services.GetRequiredService<UserManager<ApplicationUser>>();
                if (await users.FindByEmailAsync(accounts.AdminEmail) is not null) return;

                var roles = services.GetRequiredService<RoleManager<IdentityRole>>();
                if (!await roles.RoleExistsAsync(AdminRole))
                {
                    await roles.CreateAsync(new IdentityRole(AdminRole));
                }

                var admin = new ApplicationUser { UserName = accounts.AdminEmail, Email = accounts.AdminEmail, EmailConfirmed = true };
                var created = await users.CreateAsync(admin, accounts.AdminPassword);
                if (created.Succeeded)
                {
                    created = await users.AddToRoleAsync(admin, AdminRole);
                }

                if (created.Succeeded)
                {
                    logger.LogInformation("Created the admin user {Email}.", accounts.AdminEmail);
                }
                else
                {
                    logger.LogWarning("Could not create the admin user {Email}: {Errors}",
                        accounts.AdminEmail, string.Join(" ", created.Errors.Select(e => e.Description)));
                }
            }
        }

        """;

    static string AuthController(string n) => $$"""
        using System.Security.Claims;
        using {{n}}.Infrastructure.Identity;
        using Microsoft.AspNetCore.Authentication;
        using Microsoft.AspNetCore.Authorization;
        using Microsoft.AspNetCore.Identity;
        using Microsoft.AspNetCore.Mvc;
        using Microsoft.Extensions.Options;

        namespace {{n}}.WebApi.Controllers;

        /// <summary>
        /// Sign-in for the API and the Blazor UI. Everything here is anonymous except "me"; all other controllers need a
        /// signed-in user (Program.cs calls RequireAuthorization on MapControllers).
        /// </summary>
        [ApiController]
        [Route("api/auth")]
        public sealed class AuthController(
            UserManager<ApplicationUser> users,
            SignInManager<ApplicationUser> signIn,
            TokenService tokens,
            ExternalLoginCodes externalCodes,
            IOptions<AccountOptions> accountOptions) : ControllerBase
        {
            public sealed record LoginRequest(string UserName, string Password);
            public sealed record RegisterRequest(string Email, string Password);
            public sealed record RefreshRequest(string RefreshToken);
            public sealed record ExchangeRequest(string Code);
            public sealed record ExternalProvider(string Name, string DisplayName);
            public sealed record AuthOptionsResponse(bool AllowRegistration, IReadOnlyList<ExternalProvider> ExternalProviders);
            public sealed record CurrentUser(string? Id, string? Name, string? Email, IReadOnlyList<string> Roles);

            /// <summary>What the sign-in page offers: self-registration and the configured external providers.</summary>
            [HttpGet("options")]
            [AllowAnonymous]
            public async Task<AuthOptionsResponse> GetOptions()
            {
                var schemes = await signIn.GetExternalAuthenticationSchemesAsync();
                return new AuthOptionsResponse(
                    accountOptions.Value.AllowRegistration,
                    schemes.Select(s => new ExternalProvider(s.Name, s.DisplayName ?? s.Name)).ToList());
            }

            /// <summary>Signs in with an email address or user name and a password.</summary>
            [HttpPost("login")]
            [AllowAnonymous]
            public async Task<ActionResult<AuthTokens>> Login(LoginRequest request)
            {
                var user = await users.FindByEmailAsync(request.UserName) ?? await users.FindByNameAsync(request.UserName);
                if (user is null) return SignInFailed();

                var result = await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
                if (result.IsLockedOut)
                {
                    return Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Sign-in failed",
                        detail: "This account is locked after too many failed attempts. Try again later.");
                }
                return result.Succeeded ? await tokens.IssueAsync(user) : SignInFailed();
            }

            [HttpPost("register")]
            [AllowAnonymous]
            public async Task<ActionResult<AuthTokens>> Register(RegisterRequest request)
            {
                if (!accountOptions.Value.AllowRegistration)
                {
                    return Problem(statusCode: StatusCodes.Status403Forbidden, title: "Registration is turned off",
                        detail: "Ask an administrator for an account.");
                }

                var user = new ApplicationUser { UserName = request.Email, Email = request.Email };
                var result = await users.CreateAsync(user, request.Password);
                if (!result.Succeeded)
                {
                    foreach (var error in result.Errors)
                    {
                        ModelState.AddModelError(error.Code.StartsWith("Password") ? "Password" : "Email", error.Description);
                    }
                    return ValidationProblem(ModelState);
                }
                return await tokens.IssueAsync(user);
            }

            /// <summary>Swaps a refresh token for new tokens. The old refresh token stops working.</summary>
            [HttpPost("refresh")]
            [AllowAnonymous]
            public async Task<ActionResult<AuthTokens>> Refresh(RefreshRequest request)
            {
                var user = await tokens.FindUserAsync(request.RefreshToken);
                return user is null
                    ? Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Session expired", detail: "Please sign in again.")
                    : await tokens.IssueAsync(user);
            }

            /// <summary>Revokes the refresh token. The access token stays valid until it expires (minutes).</summary>
            [HttpPost("logout")]
            [AllowAnonymous]
            public async Task<IActionResult> Logout(RefreshRequest request)
            {
                var user = await tokens.FindUserAsync(request.RefreshToken);
                if (user is not null)
                {
                    await tokens.RevokeAsync(user);
                }
                return NoContent();
            }

            [HttpGet("me")]
            public CurrentUser Me() => new(
                User.FindFirstValue("sub"),
                User.Identity?.Name,
                User.FindFirstValue("email"),
                User.FindAll("role").Select(c => c.Value).ToList());

            /// <summary>Starts a Google or Microsoft sign-in. The browser comes back to ExternalCallback.</summary>
            [HttpGet("external/{provider}")]
            [AllowAnonymous]
            public async Task<IActionResult> External(string provider, string? returnUrl)
            {
                var schemes = await signIn.GetExternalAuthenticationSchemesAsync();
                if (!schemes.Any(s => s.Name == provider)) return NotFound();

                var redirectUrl = Url.Action(nameof(ExternalCallback), new { returnUrl = SafeReturnUrl(returnUrl) });
                return Challenge(signIn.ConfigureExternalAuthenticationProperties(provider, redirectUrl), provider);
            }

            [HttpGet("external/callback")]
            [AllowAnonymous]
            public async Task<IActionResult> ExternalCallback(string? returnUrl)
            {
                var info = await signIn.GetExternalLoginInfoAsync();
                await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                if (info is null) return RedirectToLogin("The external sign-in failed. Please try again.");

                var user = await users.FindByLoginAsync(info.LoginProvider, info.ProviderKey);
                if (user is null)
                {
                    var email = info.Principal.FindFirstValue(ClaimTypes.Email);
                    if (string.IsNullOrEmpty(email))
                    {
                        return RedirectToLogin($"{info.ProviderDisplayName} did not share an email address.");
                    }
                    if (await users.FindByEmailAsync(email) is not null)
                    {
                        // Never link to an existing account without its password, so an outside account can't take it over.
                        return RedirectToLogin($"An account for {email} already exists. Sign in with its password.");
                    }
                    if (!accountOptions.Value.AllowRegistration)
                    {
                        return RedirectToLogin("Registration is turned off. Ask an administrator for an account.");
                    }

                    user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true };
                    var created = await users.CreateAsync(user);
                    if (created.Succeeded)
                    {
                        created = await users.AddLoginAsync(user, info);
                    }
                    if (!created.Succeeded)
                    {
                        return RedirectToLogin(string.Join(" ", created.Errors.Select(e => e.Description)));
                    }
                }

                if (await users.IsLockedOutAsync(user)) return RedirectToLogin("This account is locked. Try again later.");

                // The code goes in the fragment, which browsers don't send to servers or write to logs.
                var code = externalCodes.Create(user.Id);
                return LocalRedirect($"~/login/external?returnUrl={Uri.EscapeDataString(SafeReturnUrl(returnUrl))}#code={code}");
            }

            /// <summary>Swaps the one-time code from an external sign-in for tokens.</summary>
            [HttpPost("external/exchange")]
            [AllowAnonymous]
            public async Task<ActionResult<AuthTokens>> ExchangeExternalCode(ExchangeRequest request)
            {
                var userId = externalCodes.Redeem(request.Code);
                var user = userId is null ? null : await users.FindByIdAsync(userId);
                return user is null
                    ? Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Sign-in failed",
                        detail: "The sign-in code expired. Please sign in again.")
                    : await tokens.IssueAsync(user);
            }

            ObjectResult SignInFailed() => Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Sign-in failed",
                detail: "The user name or password is incorrect.");

            IActionResult RedirectToLogin(string error) => LocalRedirect($"~/login?error={Uri.EscapeDataString(error)}");

            // Only paths inside the UI, never another site.
            static string SafeReturnUrl(string? returnUrl) =>
                string.IsNullOrWhiteSpace(returnUrl) || returnUrl.Contains("://") || returnUrl.StartsWith('/') || returnUrl.StartsWith('\\')
                    ? ""
                    : returnUrl;
        }

        """;

    static string BearerSecuritySchemeTransformer(string n) => $$"""
        using Microsoft.AspNetCore.OpenApi;
        using Microsoft.OpenApi;

        namespace {{n}}.WebApi.Infrastructure;

        /// <summary>Describes the JWT bearer scheme in the OpenAPI document, so Scalar offers to send a token.</summary>
        internal sealed class BearerSecuritySchemeTransformer : IOpenApiDocumentTransformer
        {
            const string SchemeName = "Bearer";

            public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
            {
                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
                document.Components.SecuritySchemes[SchemeName] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    BearerFormat = "JWT",
                    Description = "An access token from POST /api/auth/login.",
                };

                document.Security ??= [];
                document.Security.Add(new OpenApiSecurityRequirement
                {
                    [new OpenApiSecuritySchemeReference(SchemeName, document)] = [],
                });
                return Task.CompletedTask;
            }
        }

        """;
}
