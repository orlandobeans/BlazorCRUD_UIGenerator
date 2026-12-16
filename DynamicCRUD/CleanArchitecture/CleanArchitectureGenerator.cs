using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DynamicCRUD.CleanArchitecture;

public sealed record GenerationResult(
    IReadOnlyList<string> Created,
    IReadOnlyList<string> Overwritten,
    IReadOnlyList<string> KeptExisting,
    string? UserSecretsPath,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string>? Notes = null);

/// <summary>
/// Writes a Clean Architecture Web API (Domain, Application, Infrastructure, WebApi) for a table, and optionally a
/// Blazor WebAssembly UI (WebUI) modelled on a UI template project. Solution-level files are created only when missing;
/// the table's own files are always rewritten.
/// </summary>
public static partial class CleanArchitectureGenerator
{
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*$")]
    private static partial Regex NamespacePattern();

    const string HostingMarker = "UseBlazorFrameworkFiles";

    /// <summary>Where user secrets are stored. Null means the user's profile, as `dotnet user-secrets` does; tests set a temp folder.</summary>
    public static string? UserSecretsRoot { get; set; }

    public static string? Validate(string? solutionName, string? rootFolder, string? dbContextName)
    {
        if (string.IsNullOrWhiteSpace(solutionName) || !NamespacePattern().IsMatch(solutionName))
            return "Solution name must be a valid C# namespace, for example Crm or Contoso.Crm.";
        if (string.IsNullOrWhiteSpace(rootFolder) || !Path.IsPathFullyQualified(rootFolder))
            return "Root folder must be a full path, for example C:\\source\\CrmApi.";
        if (string.IsNullOrWhiteSpace(dbContextName) || !NamespacePattern().IsMatch(dbContextName) || dbContextName.Contains('.'))
            return "DbContext name must be a valid C# class name.";
        return null;
    }

    /// <summary>Paths (relative to the root folder) of this table's files that already exist and would be overwritten.</summary>
    public static IReadOnlyList<string> ExistingFeatureFiles(
        string solutionName, string rootFolder, EntityDefinition entity, bool includeUi = false) =>
        FeatureFiles(solutionName, entity, includeUi)
            .Select(f => f.Path)
            .Where(p => File.Exists(Path.Combine(rootFolder, p)))
            .ToList();

    static IEnumerable<(string Path, string Content)> FeatureFiles(
        string solutionName, EntityDefinition entity, bool includeUi, IReadOnlyList<ForeignKeyLookup>? lookups = null,
        UserTable? users = null, bool apiRoles = false, bool uiRoles = false, IReadOnlyList<CompositeRelation>? relations = null) =>
        (includeUi
            ? FeatureTemplates.All(solutionName, entity, users, apiRoles)
                .Concat(UiFeatureTemplates.All(solutionName, entity, lookups ?? [], uiRoles, relations))
            : FeatureTemplates.All(solutionName, entity, users, apiRoles))
        .Append((TestTemplates.FeatureTestsPath(solutionName, entity), TestTemplates.FeatureTests(solutionName, entity)));

    /// <summary>
    /// For each foreign key read from the database, finds the generated table it refers to (by the ToTable call in its
    /// EF configuration), so the UI can offer a dropdown. A key whose table isn't generated yet keeps a plain input,
    /// and a note says what to do.
    /// </summary>
    static List<ForeignKeyLookup> ResolveLookups(
        string rootFolder, string solutionName, EntityDefinition entity, UserTable? users, List<string> notes)
    {
        var lookups = new List<ForeignKeyLookup>();
        var configurations = Path.Combine(rootFolder, "src", $"{solutionName}.Infrastructure", "Persistence", "Configurations");
        // Foreign keys of several columns can't be a dropdown: ResolveRelations links them instead.
        foreach (var property in entity.ForeignKeyFilters.Where(p => p.ReferencedTable is not null && p.CompositeForeignKey is null))
        {
            var (schema, table) = SplitTableName(property.ReferencedTable!);
            string? name = null, plural = null;
            if (string.Equals(schema, entity.Schema, StringComparison.OrdinalIgnoreCase)
                && string.Equals(table, entity.TableName, StringComparison.OrdinalIgnoreCase))
            {
                (name, plural) = (entity.Name, entity.PluralName); // refers to its own table, e.g. ParentId
            }
            else if (FindGeneratedEntity(configurations, schema, table) is { } found
                     && FindPluralName(rootFolder, solutionName, found) is { } foundPlural)
            {
                (name, plural) = (found, foundPlural);
                var controller = Path.Combine(rootFolder, "src", $"{solutionName}.WebApi", "Controllers", $"{foundPlural}Controller.cs");
                if (!HasCompositeKey(configurations, found) && (!File.Exists(controller) || !File.ReadAllText(controller).Contains("[HttpGet(\"lookup\")]", StringComparison.Ordinal)))
                {
                    notes.Add($"{property.Name} has a dropdown of {found} records. Regenerate {found} too: its API needs the " +
                        "lookup endpoint that this version of the generator adds.");
                }
            }

            if (name is null || plural is null)
            {
                notes.Add($"{property.Name} refers to {property.ReferencedTable}, which isn't generated yet, so it is a plain input. " +
                    $"Generate that table, then regenerate {entity.Name}, to get a dropdown.");
                continue;
            }
            if (name == entity.Name ? entity.HasCompositeKey : HasCompositeKey(configurations, name))
            {
                continue; // a single column can't hold a composite key, so there is no dropdown to show
            }
            var ownedByUser = users is not null && name == users.EntityName && UserTables.IsOwnerColumn(property.Name);
            if (ownedByUser && name != entity.Name && !ControllerHas(rootFolder, solutionName, plural, "[HttpGet(\"me\")]"))
            {
                notes.Add($"{property.Name} starts with the signed-in user once {name} is regenerated: its API needs the " +
                    "\"me\" endpoint that this version of the generator adds.");
            }
            lookups.Add(new ForeignKeyLookup(property, name, $"api/{plural.ToLowerInvariant()}", LookupLabel(property.Label), ownedByUser));
        }
        return lookups;
    }

    /// <summary>
    /// For each foreign key of several columns that refers to a generated table's whole primary key, the related list it
    /// gives that table's records (its UI links to this table's matching records). Others stay plain filters.
    /// </summary>
    static List<CompositeRelation> ResolveRelations(string rootFolder, string solutionName, EntityDefinition entity, List<string> notes)
    {
        var relations = new List<CompositeRelation>();
        var configurations = Path.Combine(rootFolder, "src", $"{solutionName}.Infrastructure", "Persistence", "Configurations");
        foreach (var foreignKey in entity.CompositeForeignKeys)
        {
            var columns = string.Join(", ", foreignKey.Properties.Select(p => p.Name));
            if (!foreignKey.ReferencesPrimaryKey)
            {
                notes.Add($"({columns}) refers to {foreignKey.ReferencedTable} by columns other than its primary key, so they are plain inputs and list filters.");
                continue;
            }
            var (schema, table) = SplitTableName(foreignKey.ReferencedTable);
            var name = string.Equals(schema, entity.Schema, StringComparison.OrdinalIgnoreCase)
                       && string.Equals(table, entity.TableName, StringComparison.OrdinalIgnoreCase)
                ? entity.Name
                : FindGeneratedEntity(configurations, schema, table);
            if (name is null)
            {
                notes.Add($"({columns}) refers to {foreignKey.ReferencedTable}, which isn't generated yet. Generate it, then " +
                    $"regenerate {entity.Name}, so its records link to their {DynamicCRUD.Services.StringHelperService.AddSpacesToSentence(entity.PluralName).ToLowerInvariant()}.");
                continue;
            }
            relations.Add(new CompositeRelation(name, string.Join(" ", foreignKey.Properties.Select(p => p.Label)), foreignKey.Properties));
        }
        return relations;
    }

    /// <summary>The entity's EF configuration gives it a key of several columns (HasKey(e => new { ... })).</summary>
    static bool HasCompositeKey(string configurationsFolder, string entityName)
    {
        var configuration = Path.Combine(configurationsFolder, $"{entityName}Configuration.cs");
        return File.Exists(configuration) && File.ReadAllText(configuration).Contains("builder.HasKey(e => new {", StringComparison.Ordinal);
    }

    static bool ControllerHas(string rootFolder, string solutionName, string plural, string text)
    {
        var controller = Path.Combine(rootFolder, "src", $"{solutionName}.WebApi", "Controllers", $"{plural}Controller.cs");
        return File.Exists(controller) && File.ReadAllText(controller).Contains(text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The solution's user table: the entity being generated when it has a link to the sign-in accounts (IdentityId...),
    /// else a generated entity with such a property. Null when there is none.
    /// </summary>
    static UserTable? FindUserTable(string rootFolder, string solutionName, EntityDefinition entity)
    {
        if (UserTable.From(entity) is { } own) return own;

        var entities = Path.Combine(rootFolder, "src", $"{solutionName}.Domain", "Entities");
        if (!Directory.Exists(entities)) return null;
        var links = string.Join("|", UserTables.IdentityLinkNames);
        foreach (var file in Directory.EnumerateFiles(entities, "*.cs").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (name == entity.Name) continue; // regenerating a table that used to be the user table: it no longer is
            var text = File.ReadAllText(file);
            var link = Regex.Match(text, $@"public string\??\s+(?<name>{links})\s*\{{", RegexOptions.IgnoreCase);
            if (!link.Success) continue;

            var configuration = Path.Combine(rootFolder, "src", $"{solutionName}.Infrastructure", "Persistence",
                "Configurations", $"{name}Configuration.cs");
            var key = File.Exists(configuration)
                ? Regex.Match(File.ReadAllText(configuration), @"builder\.HasKey\(e => e\.(?<key>\w+)\)")
                : Match.Empty;
            if (!key.Success) continue;
            var keyType = Regex.Match(text, $@"public (?<type>[\w\[\]]+)\??\s+{key.Groups["key"].Value}\s*\{{");
            if (!keyType.Success || FindPluralName(rootFolder, solutionName, name) is not { } plural) continue;

            return new UserTable(name, plural, key.Groups["key"].Value, keyType.Groups["type"].Value, link.Groups["name"].Value);
        }
        return null;
    }

    /// <summary>
    /// The order to generate several tables in, so that each table's dropdowns, owners and audit users find the tables
    /// they point at: the users table first (other tables' owners and audit columns refer to it), then every table after the tables its
    /// foreign keys point at, otherwise keeping the given order. A cycle of foreign keys is broken where it is found:
    /// that table's dropdown back into the cycle stays a plain input, and its note says to regenerate it.
    /// </summary>
    public static IReadOnlyList<EntityDefinition> OrderForGeneration(IEnumerable<EntityDefinition> entities)
    {
        var all = entities.ToList();
        var byTable = new Dictionary<(string, string), EntityDefinition>();
        foreach (var e in all) byTable.TryAdd((e.Schema.ToLowerInvariant(), e.TableName.ToLowerInvariant()), e);

        var ordered = new List<EntityDefinition>();
        var visiting = new HashSet<EntityDefinition>();
        var done = new HashSet<EntityDefinition>();
        void Visit(EntityDefinition e)
        {
            if (done.Contains(e) || !visiting.Add(e)) return; // already placed, or a cycle
            foreach (var property in e.Properties.Where(p => p.ReferencedTable is not null))
            {
                var (schema, table) = SplitTableName(property.ReferencedTable!);
                if (byTable.TryGetValue((schema.ToLowerInvariant(), table.ToLowerInvariant()), out var parent) && parent != e)
                {
                    Visit(parent);
                }
            }
            visiting.Remove(e);
            done.Add(e);
            ordered.Add(e);
        }

        foreach (var e in all.Where(e => e.IdentityLinkProperty is not null).Concat(all))
        {
            Visit(e);
        }
        return ordered;
    }

    static (string Schema, string Table) SplitTableName(string qualified)
    {
        var dot = qualified.IndexOf('.');
        return dot < 0 ? ("dbo", qualified) : (qualified[..dot], qualified[(dot + 1)..]);
    }

    /// <summary>The entity whose EF configuration maps to the table, e.g. "Account" for ToTable("Account", "dbo").</summary>
    static string? FindGeneratedEntity(string configurationsFolder, string schema, string table)
    {
        if (!Directory.Exists(configurationsFolder)) return null;
        foreach (var file in Directory.EnumerateFiles(configurationsFolder, "*Configuration.cs"))
        {
            var text = File.ReadAllText(file);
            var toTable = Regex.Match(text, "builder\\.ToTable\\(\"(?<table>(?:[^\"\\\\]|\\\\.)*)\", \"(?<schema>(?:[^\"\\\\]|\\\\.)*)\"\\)");
            if (!toTable.Success
                || !string.Equals(Regex.Unescape(toTable.Groups["table"].Value), table, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(Regex.Unescape(toTable.Groups["schema"].Value), schema, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var entity = Regex.Match(text, @"IEntityTypeConfiguration<(?<name>\w+)>");
            if (entity.Success) return entity.Groups["name"].Value;
        }
        return null;
    }

    /// <summary>The feature folder holding {Entity}Dto.cs, which is named after the plural, e.g. "Accounts".</summary>
    static string? FindPluralName(string rootFolder, string solutionName, string entityName)
    {
        var features = Path.Combine(rootFolder, "src", $"{solutionName}.Application", "Features");
        if (!Directory.Exists(features)) return null;
        return Directory.EnumerateDirectories(features)
            .FirstOrDefault(d => File.Exists(Path.Combine(d, $"{entityName}Dto.cs"))) is { } folder
            ? Path.GetFileName(folder)
            : null;
    }

    /// <summary>"Account Id" → "Account": the dropdown picks an account, not an id.</summary>
    static string LookupLabel(string label)
    {
        var trimmed = Regex.Replace(label, @"\s*\bI[Dd]$", "").Trim();
        return trimmed.Length == 0 ? label : trimmed;
    }

    /// <param name="uiTemplateFolder">
    /// Required when <paramref name="includeUi"/> is true: the UI template (for example C:\source\BlazorBlueprint) whose
    /// theme, stylesheets, icons and sidebar components are copied into the WebUI project.
    /// </param>
    /// <param name="includeAuth">
    /// Adds sign-in (ASP.NET Core Identity, JWT, Google and Microsoft accounts, a seeded admin) to the API, and to the UI
    /// when it is generated. Can be turned on for an existing solution.
    /// </param>
    public static GenerationResult Generate(
        string solutionName, string rootFolder, string dbContextName, EntityDefinition entity, string? connectionString,
        bool includeUi = false, string? uiTemplateFolder = null, bool includeAuth = false)
    {
        var error = Validate(solutionName, rootFolder, dbContextName);
        if (error is not null) throw new ArgumentException(error);

        UiTemplate? uiTemplate = null;
        if (includeUi)
        {
            uiTemplate = UiTemplate.Load(uiTemplateFolder, out var templateError)
                ?? throw new ArgumentException(templateError);
        }

        var created = new List<string>();
        var overwritten = new List<string>();
        var kept = new List<string>();
        var warnings = new List<string>();
        var notes = new List<string>();
        string? secretsPath = null;

        var webApiProject = Path.Combine(rootFolder, "src", $"{solutionName}.WebApi", $"{solutionName}.WebApi.csproj");
        var isNewWebApi = !File.Exists(webApiProject);
        var userSecretsId = Guid.NewGuid().ToString();
        var isNewUi = !File.Exists(Path.Combine(rootFolder, UiSolutionTemplates.ProjectPath(solutionName)));

        var solutionFiles = SolutionTemplates.All(solutionName, dbContextName, userSecretsId, includeUi)
            .Concat(TestTemplates.SolutionFiles(solutionName, dbContextName))
            .Concat(ProductionTemplates.All(solutionName, dbContextName));
        if (includeUi)
        {
            // A new UI is written with sign-in already in place; an existing one is upgraded below.
            solutionFiles = solutionFiles.Concat(UiSolutionTemplates.All(solutionName, includeAuth && isNewUi));
        }
        if (includeAuth)
        {
            solutionFiles = solutionFiles.Concat(AuthTemplates.All(solutionName));
            if (includeUi)
            {
                solutionFiles = solutionFiles.Concat(UiAuthTemplates.All(solutionName));
            }
        }
        foreach (var (path, content) in solutionFiles)
        {
            var fullPath = Path.Combine(rootFolder, path);
            if (File.Exists(fullPath))
            {
                kept.Add(path);
                continue;
            }
            Write(fullPath, content);
            created.Add(path);
        }

        if (AddTestsToSolution(rootFolder, solutionName))
        {
            MarkChanged($"{solutionName}.slnx"); // the solution existed before it had a tests project
            if (AppendToReadme(rootFolder, "## Tests", SolutionTemplates.ReadmeTests(solutionName)))
            {
                MarkChanged("README.md");
            }
        }

        if (uiTemplate is not null)
        {
            foreach (var (path, wasCreated) in uiTemplate.CopyTo(rootFolder, solutionName))
            {
                (wasCreated ? created : kept).Add(path);
            }

            if (AddProjectToSolution(rootFolder, solutionName, UiSolutionTemplates.ProjectPath(solutionName)))
            {
                // The solution existed before the UI was first generated: it now lists the WebUI project too.
                MarkChanged($"{solutionName}.slnx");
                if (AppendToReadme(rootFolder, "## Blazor UI", SolutionTemplates.ReadmeUi(solutionName)))
                {
                    MarkChanged("README.md");
                }
            }

            foreach (var path in HostUiInWebApi(rootFolder, solutionName, warnings))
            {
                MarkChanged(path);
            }
        }

        if (includeAuth)
        {
            foreach (var path in AddAuthToWebApi(rootFolder, solutionName, warnings))
            {
                MarkChanged(path);
            }

            if (includeUi && !isNewUi)
            {
                foreach (var path in AddAuthToExistingUi(rootFolder, solutionName, warnings))
                {
                    MarkChanged(path);
                }
            }

            if (AppendToReadme(rootFolder, "## Authentication", AuthTemplates.Readme(solutionName)))
            {
                MarkChanged("README.md");
            }

            if (includeUi && AddUserRolesLink(rootFolder, solutionName, warnings) is { } sidebar)
            {
                MarkChanged(sidebar);
            }
        }

        foreach (var path in AddProductionPieces(rootFolder, solutionName, warnings))
        {
            MarkChanged(path);
        }

        if (includeUi)
        {
            foreach (var path in UpgradeUiForKeysAndFiles(rootFolder, solutionName, entity, warnings))
            {
                MarkChanged(path);
            }
        }

        var secrets = new Dictionary<string, string>();
        if (isNewWebApi && !string.IsNullOrWhiteSpace(connectionString))
        {
            secrets["ConnectionStrings:DefaultConnection"] = connectionString;
        }
        if (includeAuth)
        {
            // Only added when missing, so regenerating never changes a key or the admin password.
            secrets["Jwt:Key"] = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(64));
            secrets["Accounts:AdminEmail"] = $"admin@{solutionName.ToLowerInvariant()}.local";
            secrets["Accounts:AdminPassword"] = GeneratePassword();
        }
        if (secrets.Count > 0)
        {
            var secretsId = isNewWebApi ? userSecretsId : ReadUserSecretsId(webApiProject);
            if (secretsId is null)
            {
                warnings.Add($"src/{solutionName}.WebApi/{solutionName}.WebApi.csproj has no <UserSecretsId>, so these settings " +
                    $"were not stored: {string.Join(", ", secrets.Keys)}.");
            }
            else
            {
                var (path, added) = AddUserSecrets(secretsId, secrets, overwrite: isNewWebApi ? ["ConnectionStrings:DefaultConnection"] : []);
                if (added.Count > 0) secretsPath = path;
                if (added.Contains("Accounts:AdminEmail"))
                {
                    notes.Add($"An admin user ({secrets["Accounts:AdminEmail"]}) is created when the API first starts. Its password " +
                        $"is in user secrets (Accounts:AdminPassword): dotnet user-secrets list --project src/{solutionName}.WebApi");
                }
            }
        }

        if (entity.ConcurrencyProperty is not null && AddConflictHandling(rootFolder, solutionName, warnings) is { } handler)
        {
            MarkChanged(handler);
        }

        var users = FindUserTable(rootFolder, solutionName, entity);
        if (entity.HasAuditColumns || entity.IdentityLinkProperty is not null)
        {
            foreach (var path in AddAuditServices(rootFolder, solutionName, warnings))
            {
                MarkChanged(path);
            }
            // "Who" columns that are neither text nor the user table's key type can't hold the signed-in user.
            var unfilled = entity.UnfilledUserColumns
                .Where(p => users is null || p.ClrType != users.KeyType)
                .Select(p => p.Name)
                .ToList();
            if (unfilled.Count > 0)
            {
                var hint = users is null
                    ? " Generate your users table (one with an IdentityId column linking it to the sign-in accounts), then " +
                      $"regenerate {entity.Name}, to fill them with the user's record."
                    : "";
                notes.Add((unfilled.Count == 1
                    ? $"{unfilled[0]} isn't text, so it can't hold the signed-in user and isn't filled."
                    : $"{string.Join(", ", unfilled)} aren't text, so they can't hold the signed-in user and aren't filled.") + hint);
            }
        }

        var secretColumns = entity.SensitiveProperties.Select(p => p.Name).ToList();
        if (secretColumns.Count > 0)
        {
            notes.Add($"{string.Join(", ", secretColumns)} look{(secretColumns.Count == 1 ? "s" : "")} like secrets: kept in the table, " +
                "but the API never sends or accepts them.");
            var required = entity.SensitiveProperties.Where(p => !p.IsNullable && !p.IsDatabaseGenerated).Select(p => p.Name).ToList();
            if (required.Count > 0)
            {
                warnings.Add($"{string.Join(", ", required)} can't be empty and the API doesn't set them, so creating a " +
                    $"{entity.Name} fails unless the database gives them a default.");
            }
        }
        if (entity.IdentityLinkProperty is { } identityLink)
        {
            notes.Add($"{entity.Name} is the users table ({identityLink.Name} links it to the sign-in accounts). Regenerate " +
                "tables with owner columns, or CreatedBy-style columns that hold its key, so they use the signed-in user's record.");
        }

        var lookups = includeUi ? ResolveLookups(rootFolder, solutionName, entity, users, notes) : [];
        var relations = includeUi ? ResolveRelations(rootFolder, solutionName, entity, notes) : [];
        // Roles guard the API (and the UI hides what they don't allow) once their AppRoles files exist: generated with
        // authentication, so also in solutions that had it before roles.
        var apiRoles = File.Exists(Path.Combine(rootFolder, AuthTemplates.AppRolesPath(solutionName)));
        var uiRoles = includeUi && File.Exists(Path.Combine(rootFolder, UiAuthTemplates.AppRolesPath(solutionName)));
        foreach (var (path, content) in FeatureFiles(solutionName, entity, includeUi, lookups, users, apiRoles, uiRoles, relations))
        {
            var fullPath = Path.Combine(rootFolder, path);
            (File.Exists(fullPath) ? overwritten : created).Add(path);
            Write(fullPath, content);
        }

        return new GenerationResult(created, overwritten, kept, secretsPath, warnings, notes);

        // A kept solution file that was edited counts as overwritten; one created in this run stays "created".
        void MarkChanged(string path)
        {
            if (kept.Remove(path))
            {
                overwritten.Add(path);
            }
        }
    }

    /// <summary>
    /// Adds the Users and roles link (admins only) to the sidebar, in front of the API reference link. Returns the
    /// sidebar's path when it changed.
    /// </summary>
    static string? AddUserRolesLink(string rootFolder, string solutionName, List<string> warnings)
    {
        var sidebarPath = $"{UiSolutionTemplates.ProjectFolder(solutionName)}/Shared/Sidebar.razor";
        var sidebarFile = Path.Combine(rootFolder, sidebarPath);
        if (!File.Exists(sidebarFile)) return null;
        var sidebar = File.ReadAllText(sidebarFile);
        if (sidebar.Contains(UiAuthTemplates.SidebarRolesMarker, StringComparison.Ordinal)) return null;

        var at = sidebar.IndexOf(UiAuthTemplates.SidebarRolesAnchor, StringComparison.Ordinal);
        if (at < 0)
        {
            warnings.Add($"{sidebarPath}: add a link to admin/users (the Users and roles page) for admins.");
            return null;
        }
        var lineStart = sidebar.LastIndexOf('\n', at) + 1;
        var indent = sidebar[lineStart..at];
        if (indent.Any(c => !char.IsWhiteSpace(c))) indent = "";
        sidebar = sidebar.Insert(lineStart, UiAuthTemplates.SidebarRolesLink(solutionName, indent));
        File.WriteAllText(sidebarFile, sidebar.ReplaceLineEndings());
        return sidebarPath;
    }

    /// <summary>
    /// Makes GlobalExceptionHandler answer 409 for a ConflictException (an update of a record that changed after the
    /// client read it). Solutions generated before update conflicts were checked lack it. Returns the path when it changed.
    /// </summary>
    static string? AddConflictHandling(string rootFolder, string solutionName, List<string> warnings)
    {
        var handlerPath = $"src/{solutionName}.WebApi/Infrastructure/GlobalExceptionHandler.cs";
        var handlerFile = Path.Combine(rootFolder, handlerPath);
        if (!File.Exists(handlerFile)) return null;
        var handler = File.ReadAllText(handlerFile);
        if (handler.Contains(SolutionTemplates.ConflictHandlingMarker, StringComparison.Ordinal)) return null;

        var at = handler.IndexOf(SolutionTemplates.ConflictHandlingAnchor, StringComparison.Ordinal);
        var lineStart = at < 0 ? -1 : handler.LastIndexOf('\n', at) + 1;
        if (at < 0 || handler[lineStart..at].Any(c => !char.IsWhiteSpace(c)))
        {
            warnings.Add($"{handlerPath}: answer 409 for ConflictException (records changed by someone else since they were read).");
            return null;
        }
        handler = handler.Insert(lineStart, SolutionTemplates.ConflictHandlingCase(handler[lineStart..at]));
        File.WriteAllText(handlerFile, handler.ReplaceLineEndings());
        return handlerPath;
    }

    /// <summary>
    /// Registers the signed-in user and the clock in the WebApi Program.cs, which handlers of tables with audit columns
    /// need. Solutions generated before audit columns were supported lack them. Returns the files it changed.
    /// </summary>
    static List<string> AddAuditServices(string rootFolder, string solutionName, List<string> warnings)
    {
        var programPath = $"src/{solutionName}.WebApi/Program.cs";
        var programFile = Path.Combine(rootFolder, programPath);
        var program = File.Exists(programFile) ? File.ReadAllText(programFile) : null;
        if (program is null || program.Contains(SolutionTemplates.AuditServicesMarker, StringComparison.Ordinal)) return [];

        var edited = program;
        foreach (var (anchor, replacement) in SolutionTemplates.AuditServicesEdits(solutionName))
        {
            var at = edited.IndexOf(anchor, StringComparison.Ordinal);
            if (at < 0)
            {
                warnings.Add($"{programPath}: register the services that fill audit columns:\n{SolutionTemplates.AuditServices}");
                return [];
            }
            edited = edited.Remove(at, anchor.Length).Insert(at, replacement);
        }
        File.WriteAllText(programFile, edited.ReplaceLineEndings());
        return [programPath];
    }

    /// <summary>
    /// Makes the WebApi project serve the Blazor WebAssembly UI, as the UI template's API does: a reference to the WebUI
    /// project plus UseBlazorFrameworkFiles, UseStaticFiles and an index.html fallback. Does nothing when already done.
    /// Returns the files it changed.
    /// </summary>
    static IEnumerable<string> HostUiInWebApi(string rootFolder, string solutionName, List<string> warnings)
    {
        var projectPath = $"src/{solutionName}.WebApi/{solutionName}.WebApi.csproj";
        var programPath = $"src/{solutionName}.WebApi/Program.cs";
        var changed = new List<string>();

        var projectFile = Path.Combine(rootFolder, projectPath);
        var project = File.ReadAllText(projectFile);
        if (!project.Contains("Microsoft.AspNetCore.Components.WebAssembly.Server", StringComparison.Ordinal))
        {
            var end = project.LastIndexOf("</Project>", StringComparison.Ordinal);
            if (end < 0)
            {
                warnings.Add($"{projectPath}: add a reference to {UiSolutionTemplates.ProjectPath(solutionName)} and the " +
                    "Microsoft.AspNetCore.Components.WebAssembly.Server package so the API serves the UI.");
            }
            else
            {
                File.WriteAllText(projectFile, project.Insert(end, SolutionTemplates.WebApiUiHostingItems(solutionName).ReplaceLineEndings()));
                changed.Add(projectPath);
            }
        }

        var programFile = Path.Combine(rootFolder, programPath);
        var program = File.ReadAllText(programFile);
        if (!program.Contains(HostingMarker, StringComparison.Ordinal))
        {
            // The API may already require sign-in on its controllers (authentication added before the UI).
            var anchor = new[] { "app.MapControllers();", "app.MapControllers().RequireAuthorization();" }
                .FirstOrDefault(a => program.Contains(a, StringComparison.Ordinal));
            if (anchor is null)
            {
                warnings.Add($"{programPath}: add app.UseBlazorFrameworkFiles(), app.UseStaticFiles() and " +
                    "app.MapFallbackToFile(\"index.html\") so the API serves the UI.");
            }
            else
            {
                var at = program.IndexOf(anchor, StringComparison.Ordinal);
                var pipeline = SolutionTemplates.WebApiUiHostingPipeline().TrimEnd().Replace("app.MapControllers();", anchor);
                program = program.Remove(at, anchor.Length).Insert(at, pipeline);
                File.WriteAllText(programFile, program.ReplaceLineEndings());
                changed.Add(programPath);
            }
        }

        // Once: let the WebUI project call the API from its own dev port.
        program = File.ReadAllText(programFile);
        if (!program.Contains(SolutionTemplates.WebUiDevCorsMarker, StringComparison.Ordinal))
        {
            var edited = program;
            foreach (var (anchor, replacement) in SolutionTemplates.WebUiDevCorsEdits())
            {
                var at = edited.IndexOf(anchor, StringComparison.Ordinal);
                if (at < 0)
                {
                    edited = null;
                    break;
                }
                edited = edited.Remove(at, anchor.Length).Insert(at, replacement);
            }

            if (edited is null)
            {
                warnings.Add($"{programPath}: to run {solutionName}.WebUI on its own, add a CORS policy for localhost origins " +
                    "(builder.Services.AddCors) and app.UseCors in Development.");
            }
            else
            {
                File.WriteAllText(programFile, edited.ReplaceLineEndings());
                if (!changed.Contains(programPath)) changed.Add(programPath);
            }
        }

        return changed;
    }

    /// <summary>
    /// Adds sign-in to the API, once: the Identity, JWT bearer and external provider packages in the Infrastructure project,
    /// and the registration, middleware, RequireAuthorization and startup seeding in Program.cs. Returns the files it changed.
    /// </summary>
    static IEnumerable<string> AddAuthToWebApi(string rootFolder, string solutionName, List<string> warnings)
    {
        var changed = new List<string>();

        var projectPath = $"src/{solutionName}.Infrastructure/{solutionName}.Infrastructure.csproj";
        var projectFile = Path.Combine(rootFolder, projectPath);
        var project = File.ReadAllText(projectFile);
        if (!project.Contains(AuthTemplates.InfrastructureMarker, StringComparison.Ordinal))
        {
            var end = project.LastIndexOf("</Project>", StringComparison.Ordinal);
            if (end < 0)
            {
                warnings.Add($"{projectPath}: add the Microsoft.AspNetCore.App framework reference and the Identity, JWT bearer, " +
                    "Google and MicrosoftAccount packages.");
            }
            else
            {
                File.WriteAllText(projectFile, project.Insert(end, AuthTemplates.InfrastructureItems()).ReplaceLineEndings());
                changed.Add(projectPath);
            }
        }

        var programPath = $"src/{solutionName}.WebApi/Program.cs";
        var programFile = Path.Combine(rootFolder, programPath);
        var program = File.ReadAllText(programFile);
        if (!program.Contains(AuthTemplates.ProgramMarker, StringComparison.Ordinal))
        {
            foreach (var (anchor, replacement, manual) in AuthTemplates.ProgramEdits(solutionName))
            {
                var at = program.IndexOf(anchor, StringComparison.Ordinal);
                if (at < 0)
                {
                    warnings.Add($"{programPath}: {manual}.");
                    continue;
                }
                program = program.Remove(at, anchor.Length).Insert(at, replacement);
            }
            File.WriteAllText(programFile, program.ReplaceLineEndings());
            changed.Add(programPath);
        }

        return changed;
    }

    /// <summary>
    /// Switches an existing WebUI to sign-in: each shell file (project, Program.cs, App.razor, Topbar.razor) that still
    /// matches what the generator wrote without sign-in is replaced by its sign-in version. Edited files are reported, not
    /// touched. Returns the files it changed.
    /// </summary>
    static IEnumerable<string> AddAuthToExistingUi(string rootFolder, string solutionName, List<string> warnings)
    {
        var changed = new List<string>();
        // A file can have several earlier no-auth versions (templates change over time); any of them is upgraded.
        foreach (var variants in UiSolutionTemplates.AuthVariants(solutionName).GroupBy(v => v.Path))
        {
            var path = variants.Key;
            var withAuth = variants.First().WithAuth;
            var fullPath = Path.Combine(rootFolder, path);
            if (!File.Exists(fullPath)) continue;

            var current = File.ReadAllText(fullPath).ReplaceLineEndings("\n");
            // Already has sign-in, possibly from an earlier version of the templates: every sign-in variant mentions
            // Authorization and none of the variants without it does.
            if (current == withAuth.ReplaceLineEndings("\n") || current.Contains("Authorization", StringComparison.Ordinal)) continue;
            if (variants.Any(v => current == v.WithoutAuth.ReplaceLineEndings("\n")))
            {
                Write(fullPath, withAuth);
                changed.Add(path);
            }
            else
            {
                warnings.Add($"{path} was edited after it was generated, so sign-in was not added to it. Compare it with a " +
                    "freshly generated solution that has authentication on.");
            }
        }
        return changed;
    }

    /// <summary>Adds a project to the .slnx if it is not listed yet. Returns true when the file was changed.</summary>
    static bool AddProjectToSolution(string rootFolder, string solutionName, string projectPath)
    {
        var solutionPath = Path.Combine(rootFolder, $"{solutionName}.slnx");
        if (!File.Exists(solutionPath)) return false;
        var solution = File.ReadAllText(solutionPath);
        if (solution.Contains($"\"{projectPath}\"", StringComparison.OrdinalIgnoreCase)) return false;

        var line = "    " + SolutionTemplates.SolutionProjectLine(projectPath) + Environment.NewLine;
        var insertAt = solution.IndexOf("  </Folder>", StringComparison.Ordinal);
        if (insertAt < 0) insertAt = solution.IndexOf("</Solution>", StringComparison.Ordinal);
        if (insertAt < 0) return false;
        File.WriteAllText(solutionPath, solution.Insert(insertAt, line));
        return true;
    }

    /// <summary>
    /// UI projects generated before composite keys and file columns: CrudApiClient gets file methods and composite-key
    /// addresses, and RelatedListAttribute takes composite-key parents; each once. A file edited too much to patch gets a
    /// warning, but only when this table needs the change. Returns the files it changed.
    /// </summary>
    static List<string> UpgradeUiForKeysAndFiles(string rootFolder, string solutionName, EntityDefinition entity, List<string> warnings)
    {
        var changed = new List<string>();
        var web = UiSolutionTemplates.ProjectFolder(solutionName);
        var patches = new[]
        {
            ($"{web}/ApiClients/CrudApiClient.cs", "IKeyPath", UiSolutionTemplates.OldItemUrl, UiSolutionTemplates.ItemUrlAndFileMethods,
                entity.HasCompositeKey || entity.BinaryProperties.Any()),
            ($"{web}/Common/RelatedListAttribute.cs", "QueryFor", UiSolutionTemplates.OldRelatedListAddresses, UiSolutionTemplates.RelatedListAddresses,
                entity.CompositeForeignKeys.Any()),
        };
        foreach (var (path, marker, oldText, newText, needed) in patches)
        {
            var file = Path.Combine(rootFolder, path);
            if (!File.Exists(file)) continue;
            var text = File.ReadAllText(file).ReplaceLineEndings("\n");
            if (text.Contains(marker, StringComparison.Ordinal)) continue;
            var old = oldText.ReplaceLineEndings("\n");
            if (!text.Contains(old, StringComparison.Ordinal))
            {
                if (needed)
                {
                    warnings.Add($"{path}: replace\n{old}\nwith\n{newText.ReplaceLineEndings("\n")}");
                }
                continue;
            }
            File.WriteAllText(file, text.Replace(old, newText.ReplaceLineEndings("\n"), StringComparison.Ordinal).ReplaceLineEndings());
            changed.Add(path);
        }

        // The first FileField.razor kept its C# in an @code block, which Visual Studio's Razor editor misread; that
        // C# now lives in FileField.razor.cs, so the old markup would define everything twice.
        var fileFieldPath = $"{web}/Shared/Components/FileField.razor";
        var fileField = Path.Combine(rootFolder, fileFieldPath);
        if (File.Exists(fileField) && File.Exists(fileField + ".cs")
            && File.ReadAllText(fileField).Contains("@code", StringComparison.Ordinal))
        {
            File.WriteAllText(fileField, UiSolutionTemplates.FileField().ReplaceLineEndings());
            changed.Add(fileFieldPath);
        }
        return changed;
    }

    /// <summary>
    /// Maps the health checks in the WebApi Program.cs, keeps env files out of git, and adds the README's production
    /// section; each only once. Solutions generated before had none of these. Returns the files it changed.
    /// </summary>
    static List<string> AddProductionPieces(string rootFolder, string solutionName, List<string> warnings)
    {
        var changed = new List<string>();
        var programPath = $"src/{solutionName}.WebApi/Program.cs";
        var programFile = Path.Combine(rootFolder, programPath);
        var program = File.Exists(programFile) ? File.ReadAllText(programFile) : null;
        if (program is not null && !program.Contains(ProductionTemplates.HealthChecksMarker, StringComparison.Ordinal))
        {
            var edited = program;
            foreach (var (anchor, replacement) in ProductionTemplates.HealthChecksEdits())
            {
                var at = edited.IndexOf(anchor, StringComparison.Ordinal);
                if (at < 0)
                {
                    edited = null;
                    break;
                }
                edited = edited.Remove(at, anchor.Length).Insert(at, replacement);
            }
            if (edited is null)
            {
                warnings.Add($"{programPath}: add the health checks (with using Microsoft.AspNetCore.Diagnostics.HealthChecks;):\n" +
                    $"{ProductionTemplates.HealthChecksRegistration}\n\n{ProductionTemplates.HealthChecksEndpoints}");
            }
            else
            {
                File.WriteAllText(programFile, edited.ReplaceLineEndings());
                changed.Add(programPath);
            }
        }

        // WebUI projects generated before could not be published (see UiSolutionTemplates.BuildCompression).
        var uiProjectPath = UiSolutionTemplates.ProjectPath(solutionName);
        var uiProjectFile = Path.Combine(rootFolder, uiProjectPath);
        if (File.Exists(uiProjectFile))
        {
            var uiProject = File.ReadAllText(uiProjectFile);
            if (uiProject.Contains(UiSolutionTemplates.OldBuildCompression, StringComparison.Ordinal))
            {
                File.WriteAllText(uiProjectFile, uiProject
                    .Replace("<!-- Incremental builds can leave", "<!-- Debug only. Incremental builds can leave", StringComparison.Ordinal)
                    .Replace(UiSolutionTemplates.OldBuildCompression, UiSolutionTemplates.BuildCompression, StringComparison.Ordinal)
                    .ReplaceLineEndings());
                changed.Add(uiProjectPath);
            }
        }

        var gitIgnoreFile = Path.Combine(rootFolder, ".gitignore");
        if (File.Exists(gitIgnoreFile))
        {
            var gitIgnore = File.ReadAllText(gitIgnoreFile);
            if (!gitIgnore.Split('\n').Any(line => line.Trim() == "*.env"))
            {
                File.WriteAllText(gitIgnoreFile, (gitIgnore.TrimEnd() + "\n*.env\n").ReplaceLineEndings());
                changed.Add(".gitignore");
            }
        }

        var hasAuth = program?.Contains(AuthTemplates.ProgramMarker, StringComparison.Ordinal) == true;
        if (AppendToReadme(rootFolder, "## Running in production", ProductionTemplates.Readme(solutionName, hasAuth)))
        {
            changed.Add("README.md");
        }
        return changed;
    }

    /// <summary>
    /// Lists the tests project in the .slnx, in a /tests/ folder, if it is not listed yet (solutions generated before
    /// there was one). Returns true when the file was changed.
    /// </summary>
    static bool AddTestsToSolution(string rootFolder, string solutionName)
    {
        var solutionPath = Path.Combine(rootFolder, $"{solutionName}.slnx");
        if (!File.Exists(solutionPath)) return false;
        var solution = File.ReadAllText(solutionPath);
        var projectPath = TestTemplates.ProjectPath(solutionName);
        if (solution.Contains($"\"{projectPath}\"", StringComparison.OrdinalIgnoreCase)) return false;

        var end = solution.LastIndexOf("</Solution>", StringComparison.Ordinal);
        if (end < 0) return false;
        var folder = "  <Folder Name=\"/tests/\">\n" +
                     $"    {SolutionTemplates.SolutionProjectLine(projectPath)}\n" +
                     "  </Folder>\n";
        File.WriteAllText(solutionPath, solution.Insert(end, folder).ReplaceLineEndings());
        return true;
    }

    /// <summary>Appends a section to the README unless its heading is already there. Returns true when the file changed.</summary>
    static bool AppendToReadme(string rootFolder, string heading, string section)
    {
        var readmePath = Path.Combine(rootFolder, "README.md");
        if (!File.Exists(readmePath) || File.ReadAllText(readmePath).Contains(heading)) return false;
        File.AppendAllText(readmePath, section.ReplaceLineEndings());
        return true;
    }

    static void Write(string fullPath, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content.ReplaceLineEndings());
    }

    /// <summary>
    /// Stores values where `dotnet user-secrets` keeps them, so secrets stay out of the generated source. Existing values are
    /// kept unless their key is in <paramref name="overwrite"/>. Returns the file and the keys it wrote.
    /// </summary>
    static (string Path, IReadOnlyList<string> Added) AddUserSecrets(
        string userSecretsId, IReadOnlyDictionary<string, string> values, IReadOnlyCollection<string> overwrite)
    {
        var folder = UserSecretsRoot is not null
            ? Path.Combine(UserSecretsRoot, userSecretsId)
            : OperatingSystem.IsWindows()
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "UserSecrets", userSecretsId)
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".microsoft", "usersecrets", userSecretsId);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "secrets.json");

        var secrets = File.Exists(path)
            ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? new JsonObject()
            : new JsonObject();

        var added = new List<string>();
        foreach (var (key, value) in values)
        {
            if (!overwrite.Contains(key) && HasSecret(secrets, key)) continue;
            secrets[key] = value;
            added.Add(key);
        }

        if (added.Count > 0)
        {
            File.WriteAllText(path, secrets.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        return (path, added);
    }

    /// <summary>A key is set either flat ("Jwt:Key", as dotnet user-secrets writes it) or nested ({"Jwt": {"Key": ...}}).</summary>
    static bool HasSecret(JsonObject secrets, string key)
    {
        if (secrets.ContainsKey(key)) return true;
        JsonNode? node = secrets;
        foreach (var part in key.Split(':'))
        {
            node = node is JsonObject obj && obj.TryGetPropertyValue(part, out var child) ? child : null;
            if (node is null) return false;
        }
        return true;
    }

    static string? ReadUserSecretsId(string projectFile) =>
        File.Exists(projectFile) ? UserSecretsIdPattern().Match(File.ReadAllText(projectFile)) is { Success: true } m ? m.Groups[1].Value.Trim() : null : null;

    [GeneratedRegex(@"<UserSecretsId>([^<]+)</UserSecretsId>")]
    private static partial Regex UserSecretsIdPattern();

    /// <summary>A random password that meets ASP.NET Core Identity's default rules (upper, lower, digit, symbol, 6+ chars).</summary>
    static string GeneratePassword() =>
        Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(15))
            .Replace('+', 'x').Replace('/', 'y') + "aA1!";
}
