using System.Text.Json;
using System.Text.RegularExpressions;

namespace DynamicCRUD.CleanArchitecture;

public sealed record GenerationResult(
    IReadOnlyList<string> Created,
    IReadOnlyList<string> Overwritten,
    IReadOnlyList<string> KeptExisting,
    string? UserSecretsPath,
    IReadOnlyList<string> Warnings);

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

    static IEnumerable<(string Path, string Content)> FeatureFiles(string solutionName, EntityDefinition entity, bool includeUi) =>
        includeUi
            ? FeatureTemplates.All(solutionName, entity).Concat(UiFeatureTemplates.All(solutionName, entity))
            : FeatureTemplates.All(solutionName, entity);

    /// <param name="uiTemplateFolder">
    /// Required when <paramref name="includeUi"/> is true: the UI template (for example C:\source\BlazorBlueprint) whose
    /// theme, stylesheets, icons and sidebar components are copied into the WebUI project.
    /// </param>
    public static GenerationResult Generate(
        string solutionName, string rootFolder, string dbContextName, EntityDefinition entity, string? connectionString,
        bool includeUi = false, string? uiTemplateFolder = null)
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
        string? secretsPath = null;

        var webApiProject = Path.Combine(rootFolder, "src", $"{solutionName}.WebApi", $"{solutionName}.WebApi.csproj");
        var isNewWebApi = !File.Exists(webApiProject);
        var userSecretsId = Guid.NewGuid().ToString();

        var solutionFiles = SolutionTemplates.All(solutionName, dbContextName, userSecretsId, includeUi);
        if (includeUi)
        {
            solutionFiles = solutionFiles.Concat(UiSolutionTemplates.All(solutionName));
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
                AppendToReadme(rootFolder, SolutionTemplates.ReadmeUi(solutionName));
            }

            foreach (var path in HostUiInWebApi(rootFolder, solutionName, warnings))
            {
                MarkChanged(path);
            }
        }

        if (isNewWebApi && !string.IsNullOrWhiteSpace(connectionString))
        {
            secretsPath = WriteUserSecret(userSecretsId, "ConnectionStrings:DefaultConnection", connectionString);
        }

        foreach (var (path, content) in FeatureFiles(solutionName, entity, includeUi))
        {
            var fullPath = Path.Combine(rootFolder, path);
            (File.Exists(fullPath) ? overwritten : created).Add(path);
            Write(fullPath, content);
        }

        return new GenerationResult(created, overwritten, kept, secretsPath, warnings);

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
            const string anchor = "app.MapControllers();";
            var at = program.IndexOf(anchor, StringComparison.Ordinal);
            if (at < 0)
            {
                warnings.Add($"{programPath}: add app.UseBlazorFrameworkFiles(), app.UseStaticFiles() and " +
                    "app.MapFallbackToFile(\"index.html\") so the API serves the UI.");
            }
            else
            {
                program = program.Remove(at, anchor.Length).Insert(at, SolutionTemplates.WebApiUiHostingPipeline().TrimEnd());
                File.WriteAllText(programFile, program.ReplaceLineEndings());
                changed.Add(programPath);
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

    static void AppendToReadme(string rootFolder, string section)
    {
        var readmePath = Path.Combine(rootFolder, "README.md");
        if (File.Exists(readmePath) && !File.ReadAllText(readmePath).Contains("## Blazor UI"))
        {
            File.AppendAllText(readmePath, section.ReplaceLineEndings());
        }
    }

    static void Write(string fullPath, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content.ReplaceLineEndings());
    }

    /// <summary>Stores a value where `dotnet user-secrets` keeps it, so the connection string stays out of the generated source.</summary>
    static string WriteUserSecret(string userSecretsId, string key, string value)
    {
        var folder = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "UserSecrets", userSecretsId)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".microsoft", "usersecrets", userSecretsId);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "secrets.json");
        var json = JsonSerializer.Serialize(new Dictionary<string, string> { [key] = value }, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
        return path;
    }
}
