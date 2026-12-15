namespace DynamicCRUD.CleanArchitecture;

/// <summary>
/// The Blazor WebAssembly project (for example BlazorBlueprint's BlazorBluePrint.WebUI) whose look the generated UI copies.
/// Its theme, stylesheets, icons and sidebar components are copied into the generated {Name}.WebUI project as they are;
/// pages, layout and API clients are generated to match its conventions (MudBlazor list page plus add/edit dialog).
/// </summary>
public sealed class UiTemplate
{
    /// <summary>Files copied from the template project, relative to its folder.</summary>
    public static readonly IReadOnlyList<string> CopiedFiles =
    [
        "wwwroot/css/tailwind.generated.css",
        "wwwroot/css/app.css",
        "wwwroot/css/site.css",
        "wwwroot/css/metronic.css",
        "wwwroot/lib/keenicons/keenicons-filled.css",
        "wwwroot/lib/keenicons/fonts/keenicons-filled.ttf",
        "wwwroot/lib/keenicons/fonts/keenicons-filled.woff",
        "wwwroot/favicon.ico",
        "wwwroot/toggle-logo.png",
        "Shared/CustomTheme.cs",
        "Shared/Components/SidebarLink.razor",
        "Shared/Components/SidebarGroup.razor",
    ];

    UiTemplate(string projectFolder, string projectName)
    {
        ProjectFolder = projectFolder;
        ProjectName = projectName;
    }

    /// <summary>Folder that holds the template's .WebUI.csproj.</summary>
    public string ProjectFolder { get; }

    /// <summary>The template project's name, which is also its root namespace, for example BlazorBluePrint.WebUI.</summary>
    public string ProjectName { get; }

    /// <summary>
    /// Finds the template's WebUI project. <paramref name="folder"/> may be the project folder itself or a solution folder
    /// with the project under src/. Returns null and an error message when it is missing or incomplete.
    /// </summary>
    public static UiTemplate? Load(string? folder, out string? error)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder))
        {
            error = "UI template folder must be a full path, for example C:\\source\\BlazorBlueprint.";
            return null;
        }
        if (!Directory.Exists(folder))
        {
            error = $"UI template folder {folder} does not exist.";
            return null;
        }

        var project = FindProject(folder);
        if (project is null)
        {
            error = $"No *.WebUI.csproj found in {folder} or its src folder.";
            return null;
        }

        var projectFolder = Path.GetDirectoryName(project)!;
        var missing = CopiedFiles.Where(f => !File.Exists(Path.Combine(projectFolder, f))).ToList();
        if (missing.Count > 0)
        {
            error = $"The UI template {projectFolder} is missing: {string.Join(", ", missing)}.";
            return null;
        }

        error = null;
        return new UiTemplate(projectFolder, Path.GetFileNameWithoutExtension(project));
    }

    static string? FindProject(string folder)
    {
        var candidates = Directory.GetFiles(folder, "*.WebUI.csproj")
            .Concat(Directory.Exists(Path.Combine(folder, "src"))
                ? Directory.GetDirectories(Path.Combine(folder, "src")).SelectMany(d => Directory.GetFiles(d, "*.WebUI.csproj"))
                : []);
        return candidates.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
    }

    /// <summary>
    /// Copies the template files into the generated project. Existing files are kept, like the other solution files.
    /// Returns (relative path, created) for each file.
    /// </summary>
    public IEnumerable<(string Path, bool Created)> CopyTo(string rootFolder, string solutionName)
    {
        var targetProject = $"src/{solutionName}.WebUI";
        foreach (var file in CopiedFiles)
        {
            var relative = $"{targetProject}/{file}";
            var target = Path.Combine(rootFolder, relative);
            if (File.Exists(target))
            {
                yield return (relative, false);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var source = Path.Combine(ProjectFolder, file);
            if (file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
            {
                // Code files carry the template's namespace; point them at the generated project instead.
                var text = File.ReadAllText(source).Replace(ProjectName, $"{solutionName}.WebUI");
                File.WriteAllText(target, text);
            }
            else
            {
                File.Copy(source, target);
            }
            yield return (relative, true);
        }
    }
}
