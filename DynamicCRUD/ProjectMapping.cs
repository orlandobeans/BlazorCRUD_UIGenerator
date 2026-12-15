public class ProjectMapping
{
    public List<Project>? Projects { get; set; }
}

public class Project
{
    public string? DatabaseName { get; set; }
    public Namespaces? Namespaces { get; set; }
    public Folders? Folders { get; set; }
    public CleanArchitectureMapping? CleanArchitecture { get; set; }
}

/// <summary>Where the Clean Architecture Web API solution for this database lives.</summary>
public class CleanArchitectureMapping
{
    /// <summary>Root namespace and project-name prefix, e.g. "Crm" gives Crm.Domain, Crm.Application, ...</summary>
    public string? SolutionName { get; set; }
    /// <summary>Folder that holds the .slnx file and the src folder. Created if missing.</summary>
    public string? RootFolder { get; set; }
    public string? DbContextName { get; set; }
    /// <summary>Also generate the {SolutionName}.WebUI Blazor WebAssembly UI that calls the API. Defaults to true.</summary>
    public bool? IncludeBlazorUi { get; set; }
    /// <summary>
    /// The UI template the WebUI project is modelled on, e.g. C:\source\BlazorBlueprint (a solution folder with
    /// src\*.WebUI, or the WebUI project folder itself). Its theme, styles, icons and sidebar components are copied.
    /// </summary>
    public string? UiTemplateFolder { get; set; }
    /// <summary>
    /// Add sign-in: ASP.NET Core Identity on the AspNet* tables, JWT for the API, login and register pages in the UI,
    /// optional Google and Microsoft accounts and a seeded admin user. Defaults to false.
    /// </summary>
    public bool? IncludeAuth { get; set; }
}

public class Namespaces
{
    public string? RazorNamespace { get; set; }
    public string? DtoNamespace { get; set; }
    public string? DataServiceNamespace { get; set; }
    public string? RepositoryNamespace { get; set; }
}

public class Folders
{
    public string? RazorFolder { get; set; }
    public string? DtoFolder { get; set; }
    public string? DataServiceFolder { get; set; }
    public string? RepositoryFolder { get; set; }
}