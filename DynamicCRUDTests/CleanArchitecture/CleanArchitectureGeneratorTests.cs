using DynamicCRUD.CleanArchitecture;
using DynamicCRUD.Services;

namespace DynamicCRUDTests.CleanArchitecture;

public sealed class CleanArchitectureGeneratorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DynamicCRUDTests", Guid.NewGuid().ToString("N"));
    private readonly string _template = Path.Combine(Path.GetTempPath(), "DynamicCRUDTests", Guid.NewGuid().ToString("N") + "-template");
    private readonly string _secrets = Path.Combine(Path.GetTempPath(), "DynamicCRUDTests", Guid.NewGuid().ToString("N") + "-secrets");

    // Keeps generated user secrets (JWT key, admin password) out of the real user profile.
    public CleanArchitectureGeneratorTests() => CleanArchitectureGenerator.UserSecretsRoot = _secrets;

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        if (Directory.Exists(_template)) Directory.Delete(_template, recursive: true);
        if (Directory.Exists(_secrets)) Directory.Delete(_secrets, recursive: true);
        CleanArchitectureGenerator.UserSecretsRoot = null;
    }

    private static ClientDatabaseColumn Column(string name, string type, int size = 4, bool required = false,
        bool key = false, bool identity = false, bool filter = false, bool sort = false, bool foreignKey = false) => new()
        {
            ColumnName = name,
            OriginalColumnName = name,
            PropertyName = StringHelperService.RemoveUnsupportedCharacters(name),
            DataType = type,
            ColumnSize = size,
            Required = required,
            IsKey = key,
            IsIdentity = identity,
            IsAutoIncrement = identity,
            Filter = filter,
            Sort = sort,
            ForeignKey = foreignKey,
            NumericPrecision = type == "decimal" ? (short)18 : null,
            NumericScale = type == "decimal" ? (short)2 : null,
        };

    private static List<ClientDatabaseColumn> ContactColumns() =>
    [
        Column("Id", "int", required: true, key: true, identity: true),
        Column("FirstName", "nvarchar", 50, required: true, filter: true, sort: true),
        Column("Email Address", "nvarchar", 2147483647, filter: true),
        Column("Code", "varchar", 20),
        Column("AccountId", "int", foreignKey: true),
        Column("Revenue", "decimal", 17),
        Column("CreatedOn", "datetime", 8, required: true, sort: true),
    ];

    private static EntityDefinition Contact()
    {
        var entity = EntityDefinition.FromColumns(ContactColumns(), "Contact", "Contacts", "dbo.Contact", "dbo", out var error);
        Assert.Null(error);
        return entity!;
    }

    private string Read(string relativePath) => File.ReadAllText(Path.Combine(_root, relativePath));

    [Fact]
    public void FromColumns_WithoutKey_ReturnsError()
    {
        var columns = new List<ClientDatabaseColumn> { Column("Name", "nvarchar", 50) };

        var entity = EntityDefinition.FromColumns(columns, "Thing", "Things", "dbo.Thing", "dbo", out var error);

        Assert.Null(entity);
        Assert.Contains("no primary key", error);
    }

    [Fact]
    public void FromColumns_WithCompositeKey_KeepsEveryKeyColumn()
    {
        var columns = new List<ClientDatabaseColumn> { Column("A", "int", key: true), Column("B", "nvarchar", 10, key: true), Column("C", "int") };

        var entity = EntityDefinition.FromColumns(columns, "Link", "Links", "dbo.Link", "dbo", out var error);

        Assert.Null(error);
        Assert.True(entity!.HasCompositeKey);
        Assert.Equal(["A", "B"], entity.Keys.Select(k => k.Name));
        Assert.Equal("LinkKey", entity.KeyTypeName);
        Assert.Throws<InvalidOperationException>(() => entity.Key);
    }

    [Fact]
    public void FromColumns_CompositeKeyWithUnsupportedColumn_ReturnsError()
    {
        var columns = new List<ClientDatabaseColumn> { Column("A", "int", key: true), Column("B", "datetime2", 8, key: true) };

        var entity = EntityDefinition.FromColumns(columns, "Link", "Links", "dbo.Link", "dbo", out var error);

        Assert.Null(entity);
        Assert.Contains("'B'", error);
    }

    [Fact]
    public void FromColumns_PkOverride_WinsOverReportedKey()
    {
        var columns = new List<ClientDatabaseColumn> { Column("Id", "int", key: true), Column("Code", "nvarchar", 10) };
        columns[1].PrimaryKeyOverride = true;

        var entity = EntityDefinition.FromColumns(columns, "Thing", "Things", "dbo.Thing", "dbo", out _);

        Assert.Equal("Code", entity!.Key.Name);
        Assert.Equal("string", entity.Key.ClrType);
    }

    [Fact]
    public void FromColumns_UnsupportedType_ReturnsError()
    {
        var columns = new List<ClientDatabaseColumn> { Column("Id", "int", key: true), Column("Shape", "geography") };

        var entity = EntityDefinition.FromColumns(columns, "Place", "Places", "dbo.Place", "dbo", out var error);

        Assert.Null(entity);
        Assert.Contains("geography", error);
    }

    [Theory]
    [InlineData("nvarchar", "string")]
    [InlineData("bigint", "long")]
    [InlineData("bit", "bool")]
    [InlineData("money", "decimal")]
    [InlineData("datetime2", "DateTime")]
    [InlineData("datetimeoffset", "DateTimeOffset")]
    [InlineData("uniqueidentifier", "Guid")]
    [InlineData("varbinary", "byte[]")]
    [InlineData("geography", null)]
    public void SqlTypeMapper_MapsTypes(string sqlType, string? expected) =>
        Assert.Equal(expected, SqlTypeMapper.ToClrType(sqlType));

    [Fact]
    public void Generate_FirstRun_CreatesSolutionAndFeatureFiles()
    {
        var result = CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Contact(), connectionString: null);

        Assert.Empty(result.Overwritten);
        Assert.Empty(result.KeptExisting);
        Assert.Null(result.UserSecretsPath);
        Assert.Contains("Crm.slnx", result.Created);
        Assert.Contains("src/Crm.Infrastructure/Persistence/CrmDbContext.cs", result.Created);
        Assert.Contains("src/Crm.Domain/Entities/Contact.cs", result.Created);
        Assert.Contains("src/Crm.Application/Features/Contacts/Commands/CreateContactCommand.cs", result.Created);
        Assert.Contains("src/Crm.WebApi/Controllers/ContactsController.cs", result.Created);
        Assert.All(result.Created, path => Assert.True(File.Exists(Path.Combine(_root, path)), path));
    }

    [Fact]
    public void Generate_SecondRun_KeepsSolutionFilesAndOverwritesFeatureFiles()
    {
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Contact(), null);
        File.WriteAllText(Path.Combine(_root, "src/Crm.WebApi/Program.cs"), "// customised");

        var result = CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Contact(), null);

        Assert.Empty(result.Created);
        Assert.Contains("src/Crm.WebApi/Program.cs", result.KeptExisting);
        Assert.Equal("// customised", Read("src/Crm.WebApi/Program.cs"));
        Assert.Contains("src/Crm.Domain/Entities/Contact.cs", result.Overwritten);
    }

    [Fact]
    public void ExistingFeatureFiles_ListsOnlyThisTablesFiles()
    {
        Assert.Empty(CleanArchitectureGenerator.ExistingFeatureFiles("Crm", _root, Contact()));

        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Contact(), null);

        var existing = CleanArchitectureGenerator.ExistingFeatureFiles("Crm", _root, Contact());
        Assert.Equal(12, existing.Count); // including the table's test class
        Assert.DoesNotContain("src/Crm.WebApi/Program.cs", existing);
    }

    [Fact]
    public void Generate_Configuration_MapsColumnsAndTypes()
    {
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Contact(), null);

        var configuration = Read("src/Crm.Infrastructure/Persistence/Configurations/ContactConfiguration.cs");
        Assert.Contains("builder.ToTable(\"Contact\", \"dbo\");", configuration);
        Assert.Contains("builder.Property(e => e.Id).ValueGeneratedOnAdd();", configuration);
        Assert.Contains("builder.Property(e => e.FirstName).IsRequired().HasMaxLength(50);", configuration);
        Assert.Contains("builder.Property(e => e.EmailAddress).HasColumnName(\"Email Address\");", configuration);
        Assert.Contains("builder.Property(e => e.Code).HasMaxLength(20).HasColumnType(\"varchar(20)\");", configuration);
        Assert.Contains("builder.Property(e => e.Revenue).HasPrecision(18, 2);", configuration);
        Assert.Contains("builder.Property(e => e.CreatedOn).HasColumnType(\"datetime\");", configuration);
    }

    [Fact]
    public void Generate_Commands_ExcludeIdentityKeyFromCreateAndValidateLengths()
    {
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Contact(), null);

        var create = Read("src/Crm.Application/Features/Contacts/Commands/CreateContactCommand.cs");
        Assert.DoesNotContain("public int Id", create);
        Assert.Contains("public string FirstName { get; init; } = string.Empty;", create);
        Assert.Contains("RuleFor(x => x.FirstName).NotEmpty().MaximumLength(50);", create);
        Assert.Contains("IRequest<int>", create);

        var update = Read("src/Crm.Application/Features/Contacts/Commands/UpdateContactCommand.cs");
        Assert.Contains("public int Id { get; init; }", update);
        Assert.Contains("entity.FirstName = request.FirstName;", update);
    }

    [Fact]
    public void Generate_ListQuery_HasSearchSortAndForeignKeyFilter()
    {
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Contact(), null);

        var query = Read("src/Crm.Application/Features/Contacts/Queries/GetContactsQuery.cs");
        Assert.Contains("SortableProperties = [\"Id\", \"FirstName\", \"CreatedOn\"]", query);
        Assert.Contains("public int? AccountId { get; set; }", query);
        Assert.Contains("e.FirstName.Contains(search)", query);
        Assert.Contains("(e.EmailAddress != null && e.EmailAddress.Contains(search))", query);
        Assert.Contains("\"firstname\" => request.Descending", query);
    }

    [Fact]
    public void Generate_Controller_UsesTypedRouteConstraint()
    {
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Contact(), null);

        var controller = Read("src/Crm.WebApi/Controllers/ContactsController.cs");
        Assert.Contains("[Route(\"api/contacts\")]", controller);
        Assert.Contains("[HttpGet(\"{id:int}\")]", controller);
        Assert.Contains("public sealed class ContactsController(ISender sender) : ControllerBase", controller);
    }

    /// <summary>A minimal stand-in for BlazorBlueprint: a solution folder with src/Acme.WebUI and the files the generator copies.</summary>
    private string CreateUiTemplate()
    {
        var project = Path.Combine(_template, "src", "Acme.WebUI");
        Directory.CreateDirectory(project);
        File.WriteAllText(Path.Combine(project, "Acme.WebUI.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk.BlazorWebAssembly\" />");
        foreach (var file in UiTemplate.CopiedFiles)
        {
            var path = Path.Combine(project, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, file.EndsWith(".cs") ? "namespace Acme.WebUI.Shared;" : $"/* {file} */");
        }
        return _template;
    }

    private GenerationResult GenerateWithUi() =>
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Contact(), null, includeUi: true, uiTemplateFolder: CreateUiTemplate());

    [Fact]
    public void Generate_WithUi_CreatesWebUiProjectPagesAndHosting()
    {
        var result = GenerateWithUi();

        Assert.Contains("src/Crm.WebUI/Crm.WebUI.csproj", result.Created);
        Assert.Contains("src/Crm.WebUI/Pages/Layout/MainLayout.razor", result.Created);
        Assert.Contains("src/Crm.WebUI/Shared/Sidebar.razor", result.Created);
        Assert.Contains("src/Crm.WebUI/wwwroot/css/metronic.css", result.Created);
        Assert.Contains("src/Crm.WebUI/Models/ContactModel.cs", result.Created);
        Assert.Contains("src/Crm.WebUI/ApiClients/ContactApiClient.cs", result.Created);
        Assert.Contains("src/Crm.WebUI/Pages/Contacts/Index.razor", result.Created);
        Assert.Contains("src/Crm.WebUI/Pages/Contacts/ContactDialog.razor", result.Created);
        Assert.Empty(result.Warnings);

        Assert.Equal("namespace Crm.WebUI.Shared;", Read("src/Crm.WebUI/Shared/CustomTheme.cs"));
        Assert.Contains("src/Crm.WebUI/Crm.WebUI.csproj", Read("Crm.slnx"));
        Assert.Contains("## Blazor UI", Read("README.md"));
        Assert.Contains("<ProjectReference Include=\"..\\Crm.WebUI\\Crm.WebUI.csproj\" />", Read("src/Crm.WebApi/Crm.WebApi.csproj"));
        var program = Read("src/Crm.WebApi/Program.cs");
        Assert.Contains("app.UseBlazorFrameworkFiles();", program);
        Assert.Contains("app.MapFallbackToFile(\"index.html\");", program);
        Assert.Equal(16, CleanArchitectureGenerator.ExistingFeatureFiles("Crm", _root, Contact(), includeUi: true).Count);
    }

    [Fact]
    public void Generate_WithUi_OnExistingApiSolution_AddsWebUiOnce()
    {
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Contact(), null);
        Assert.DoesNotContain("Crm.WebUI", Read("Crm.slnx"));

        var first = GenerateWithUi();
        var second = GenerateWithUi();

        Assert.Contains("Crm.slnx", first.Overwritten);
        Assert.Contains("src/Crm.WebApi/Program.cs", first.Overwritten);
        Assert.Contains("src/Crm.WebApi/Crm.WebApi.csproj", first.Overwritten);
        Assert.Contains("Crm.slnx", second.KeptExisting);
        Assert.Contains("src/Crm.WebApi/Program.cs", second.KeptExisting);
        Assert.Contains("src/Crm.WebUI/wwwroot/css/metronic.css", second.KeptExisting);
        Assert.Equal(1, Read("Crm.slnx").Split("src/Crm.WebUI/Crm.WebUI.csproj").Length - 1);
        Assert.Equal(1, Read("src/Crm.WebApi/Program.cs").Split("UseBlazorFrameworkFiles").Length - 1);
        Assert.Equal(1, Read("src/Crm.WebApi/Crm.WebApi.csproj").Split("WebAssembly.Server").Length - 1);
        Assert.Equal(1, Read("README.md").Split("## Blazor UI").Length - 1);
    }

    [Fact]
    public void Generate_WithUi_WebUiCanRunOnItsOwn()
    {
        var result = GenerateWithUi();

        Assert.Contains("src/Crm.WebUI/ApiClients/ApiAddress.cs", result.Created);
        Assert.Contains("\"ApiBaseAddress\": \"\"", Read("src/Crm.WebUI/wwwroot/appsettings.json"));
        Assert.Contains("\"ApiBaseAddress\": \"http://localhost:5080/\"", Read("src/Crm.WebUI/wwwroot/appsettings.Development.json"));
        Assert.Contains("http://localhost:5090", Read("src/Crm.WebUI/Properties/launchSettings.json"));
        Assert.Contains("ApiAddress.From(builder.Configuration[\"ApiBaseAddress\"]", Read("src/Crm.WebUI/Program.cs"));
        Assert.Contains("@Api.Url(\"scalar\")", Read("src/Crm.WebUI/Shared/Sidebar.razor"));

        var program = Read("src/Crm.WebApi/Program.cs");
        Assert.Equal(1, Count(program, "builder.Services.AddCors("));
        Assert.Equal(1, Count(program, "app.UseCors(\"WebUiDev\");"));
        Assert.True(program.IndexOf("app.UseCors(") < program.IndexOf("app.UseBlazorFrameworkFiles();"));

        GenerateWithUi();
        Assert.Equal(1, Count(Read("src/Crm.WebApi/Program.cs"), "app.UseCors("));
    }

    [Fact]
    public void Generate_WithAuth_UpgradesProgramGeneratedBeforeApiAddress()
    {
        GenerateWithUi();
        var program = Path.Combine(_root, "src/Crm.WebUI/Program.cs");
        var legacy = File.ReadAllText(program).ReplaceLineEndings("\n").Replace(
            "// The API is on this app's own origin when the WebApi project serves it, or at ApiBaseAddress\n" +
            "// (wwwroot/appsettings.Development.json) when the WebUI project runs on its own.\n" +
            "var api = ApiAddress.From(builder.Configuration[\"ApiBaseAddress\"], builder.HostEnvironment.BaseAddress);\n" +
            "builder.Services.AddSingleton(api);\n" +
            "builder.Services.AddScoped(_ => new HttpClient { BaseAddress = api.BaseAddress });",
            "// The WebApi project serves this app, so the API is on the same origin.\n" +
            "builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });");
        Assert.DoesNotContain("ApiAddress", legacy);
        File.WriteAllText(program, legacy);

        // The header as generated before it used the UI template's markup exactly.
        var topbar = Path.Combine(_root, "src/Crm.WebUI/Shared/Topbar.razor");
        var legacyTopbar = File.ReadAllText(topbar).ReplaceLineEndings("\n")
            .Replace("\n        <a href=\"\" class=\"lg:hidden flex items-center\">\n            <img src=\"toggle-logo.png\" class=\"h-7 w-7\" alt=\"logo\" />\n        </a>", "")
            .Replace(
                "    <div class=\"flex items-center gap-1.5\">\n" +
                "        <button type=\"button\" class=\"mt-header-btn\" title=\"Toggle dark mode\" @onclick=\"Layout.ToggleDarkMode\">\n" +
                "            <i class=\"@($\"ki-filled {(Layout.IsDarkMode ? \"ki-sun\" : \"ki-moon\")}\")\"></i>\n" +
                "        </button>",
                "    <div class=\"flex items-center gap-2\">\n" +
                "        <MudTooltip Text=\"@(Layout.IsDarkMode ? \"Light mode\" : \"Dark mode\")\">\n" +
                "            <MudIconButton Class=\"mt-header-btn\" OnClick=\"Layout.ToggleDarkMode\" aria-label=\"Toggle dark mode\">\n" +
                "                <i class=\"@($\"ki-filled {(Layout.IsDarkMode ? \"ki-sun\" : \"ki-moon\")}\")\"></i>\n" +
                "            </MudIconButton>\n" +
                "        </MudTooltip>");
        var titleStart = legacyTopbar.IndexOf("    string CurrentTitle\n", StringComparison.Ordinal);
        var titleEnd = legacyTopbar.IndexOf("\n    protected override void OnInitialized()", StringComparison.Ordinal);
        legacyTopbar = legacyTopbar[..titleStart] +
            "    string CurrentTitle => EntityPages.ForPath(Navigation.ToBaseRelativePath(Navigation.Uri))?.Title ?? \"Home\";\n" +
            legacyTopbar[titleEnd..];
        Assert.Contains("MudTooltip", legacyTopbar);
        File.WriteAllText(topbar, legacyTopbar);

        var result = GenerateWithUiAndAuth();

        Assert.Contains("src/Crm.WebUI/Program.cs", result.Overwritten);
        Assert.Contains("src/Crm.WebUI/Shared/Topbar.razor", result.Overwritten);
        Assert.Empty(result.Warnings);
        Assert.Contains("AuthTokenHandler", File.ReadAllText(program));
        Assert.Contains("Sign In", File.ReadAllText(topbar));
    }

    [Fact]
    public void Generate_WithAuth_SignInPagesUseTheTemplatesLook()
    {
        GenerateWithUiAndAuth();

        var login = Read("src/Crm.WebUI/Pages/Account/Login.razor");
        Assert.DoesNotContain("@layout", login);
        Assert.Contains("<MudPaper Class=\"pa-4\" Elevation=\"3\" Style=\"max-width: 400px; margin: auto; margin-top: 50px;\">", login);
        Assert.Contains("Register here", login);
        Assert.Contains("#4285F4", login);
        Assert.Contains("max-width: 450px", Read("src/Crm.WebUI/Pages/Account/Register.razor"));
        Assert.False(File.Exists(Path.Combine(_root, "src/Crm.WebUI/Pages/Layout/AuthLayout.razor")));

        var topbar = Read("src/Crm.WebUI/Shared/Topbar.razor");
        Assert.Contains("<NotAuthorized>", topbar);
        Assert.Contains("TextInfo.ToTitleCase", topbar);
        Assert.DoesNotContain("MudTooltip", topbar);
    }

    [Fact]
    public void Generate_WithUi_ModelAndPagesFollowColumns()
    {
        GenerateWithUi();

        var model = Read("src/Crm.WebUI/Models/ContactModel.cs");
        Assert.Contains("[Required(ErrorMessage = \"First Name is required.\")]", model);
        Assert.Contains("[StringLength(50)]", model);
        // CreatedOn is an audit column: the API fills it, so the form doesn't require it.
        Assert.DoesNotContain("[Required(ErrorMessage = \"Created On is required.\")]", model);
        Assert.Contains("public DateTime? CreatedOn { get; set; } = DateTime.Today;", model);

        var client = Read("src/Crm.WebUI/ApiClients/ContactApiClient.cs");
        Assert.Contains("CrudApiClient<ContactModel, int>(http, \"api/contacts\")", client);

        var list = Read("src/Crm.WebUI/Pages/Contacts/Index.razor");
        Assert.Contains("@page \"/contacts\"", list);
        Assert.Contains("@attribute [EntityPage(\"Contacts\", \"contacts\")]", list);
        Assert.Contains("<MudTableSortLabel T=\"ContactModel\" SortLabel=\"FirstName\">First Name</MudTableSortLabel>", list);
        Assert.Contains("<MudTh>Email Address</MudTh>", list);
        Assert.Contains("<MudTd DataLabel=\"Created On\">@(context.CreatedOn?.ToString(\"g\"))</MudTd>", list);
        Assert.Contains("[SupplyParameterFromQuery] public int? AccountId { get; set; }", list);
        Assert.Contains("[\"accountId\"] = AccountId?.ToString(),", list);
        Assert.Contains("DialogService.ShowAsync<ContactDialog>", list);

        var dialog = Read("src/Crm.WebUI/Pages/Contacts/ContactDialog.razor");
        Assert.Contains("[Parameter] public int? Id { get; set; }", dialog);
        Assert.Contains("<MudTextField T=\"string\" @bind-Value=\"_model.FirstName\" For=\"@(() => _model.FirstName)\" Label=\"First Name\" MaxLength=\"50\" />", dialog);
        Assert.Contains("@bind-Value=\"_model.EmailAddress\"", dialog);
        Assert.Contains("Lines=\"3\"", dialog);
        Assert.Contains("<MudNumericField T=\"decimal?\" @bind-Value=\"_model.Revenue\"", dialog);
        Assert.DoesNotContain("_model.CreatedOn", dialog); // audit column, filled by the API
        Assert.DoesNotContain("@bind-Value=\"_model.Id\"", dialog);
    }

    [Fact]
    public void Generate_WithUi_WithoutTemplate_Throws()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Contact(), null, includeUi: true, uiTemplateFolder: null));

        Assert.Contains("UI template folder", exception.Message);
        Assert.False(Directory.Exists(_root));
    }

    [Fact]
    public void UiTemplate_Load_ReportsMissingFiles()
    {
        CreateUiTemplate();
        File.Delete(Path.Combine(_template, "src", "Acme.WebUI", "wwwroot", "css", "metronic.css"));

        var template = UiTemplate.Load(_template, out var error);

        Assert.Null(template);
        Assert.Contains("wwwroot/css/metronic.css", error);
    }

    private GenerationResult GenerateWithUiAndAuth() =>
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Contact(), null,
            includeUi: true, uiTemplateFolder: CreateUiTemplate(), includeAuth: true);

    private static int Count(string text, string value) => text.Split(value).Length - 1;

    private System.Text.Json.Nodes.JsonObject ReadSecrets() =>
        (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(
            File.ReadAllText(Directory.GetFiles(_secrets, "secrets.json", SearchOption.AllDirectories).Single()))!;

    [Fact]
    public void Generate_WithAuth_NewSolution_AddsIdentityJwtAndSignInPages()
    {
        var result = GenerateWithUiAndAuth();

        Assert.Empty(result.Warnings);
        Assert.Contains("src/Crm.Infrastructure/Identity/IdentityRegistration.cs", result.Created);
        Assert.Contains("src/Crm.Infrastructure/Identity/TokenService.cs", result.Created);
        Assert.Contains("src/Crm.WebApi/Controllers/AuthController.cs", result.Created);
        Assert.Contains("src/Crm.WebUI/Auth/AuthTokenHandler.cs", result.Created);
        Assert.Contains("src/Crm.WebUI/Pages/Account/Login.razor", result.Created);
        Assert.Contains("src/Crm.WebUI/Pages/Account/Register.razor", result.Created);

        var program = Read("src/Crm.WebApi/Program.cs");
        Assert.Contains("builder.Services.AddIdentityInfrastructure(builder.Configuration);", program);
        Assert.Contains("app.MapControllers().RequireAuthorization();", program);
        Assert.Contains("await app.InitializeIdentityAsync();", program);
        Assert.True(program.IndexOf("app.UseAuthentication();") < program.IndexOf("app.MapControllers()"));
        Assert.Contains("app.UseBlazorFrameworkFiles();", program);
        Assert.Contains("Microsoft.AspNetCore.Identity.EntityFrameworkCore", Read("src/Crm.Infrastructure/Crm.Infrastructure.csproj"));

        Assert.Contains("AuthTokenHandler", Read("src/Crm.WebUI/Program.cs"));
        Assert.Contains("<AuthorizeRouteView", Read("src/Crm.WebUI/App.razor"));
        Assert.Contains("SignOutAsync", Read("src/Crm.WebUI/Shared/Topbar.razor"));
        Assert.Contains("Microsoft.AspNetCore.Components.Authorization", Read("src/Crm.WebUI/Crm.WebUI.csproj"));
        Assert.Contains("@attribute [Authorize]", Read("src/Crm.WebUI/Pages/_Imports.razor"));
        Assert.Contains("## Authentication", Read("README.md"));

        var secrets = ReadSecrets();
        Assert.Equal(64, Convert.FromBase64String(secrets["Jwt:Key"]!.GetValue<string>()).Length);
        Assert.Equal("admin@crm.local", secrets["Accounts:AdminEmail"]!.GetValue<string>());
        Assert.Contains(result.Notes!, note => note.Contains("admin@crm.local"));
    }


    [Fact]
    public void Generate_WithAuth_GuardsChangesByRole()
    {
        var result = GenerateWithUiAndAuth();
        GenerateWithUiAndAuth();

        Assert.Contains("src/Crm.WebApi/Infrastructure/AppRoles.cs", result.Created);
        Assert.Contains("src/Crm.WebApi/Controllers/UserRolesController.cs", result.Created);
        Assert.Contains("src/Crm.WebUI/Auth/AppRoles.cs", result.Created);
        Assert.Contains("src/Crm.WebUI/Pages/Admin/UserRoles.razor", result.Created);

        var controller = Read("src/Crm.WebApi/Controllers/ContactsController.cs");
        Assert.Contains("[HttpPost]\n    [Authorize(Roles = AppRoles.Editors)]", controller.ReplaceLineEndings("\n"));
        Assert.Contains("[Authorize(Roles = AppRoles.Deleters)]", controller);
        Assert.Equal(2, Count(controller, "AppRoles.Editors"));
        Assert.DoesNotContain("[HttpGet]\n    [Authorize", controller.ReplaceLineEndings("\n"));

        var page = Read("src/Crm.WebUI/Pages/Contacts/Index.razor");
        Assert.Equal(2, Count(page, "<AuthorizeView Roles=\"@AppRoles.Editors\" Context=\"auth\">"));
        Assert.Equal(1, Count(page, "<AuthorizeView Roles=\"@AppRoles.Deleters\" Context=\"auth\">"));

        var sidebar = Read("src/Crm.WebUI/Shared/Sidebar.razor");
        Assert.Equal(1, Count(sidebar, "Href=\"admin/users\""));
        Assert.True(sidebar.IndexOf("admin/users") < sidebar.IndexOf("API reference"));
    }

    [Fact]
    public void Generate_WithAuth_OnlyUserManagersChangeTheUsersTable()
    {
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Member(), null,
            includeUi: true, uiTemplateFolder: CreateUiTemplate(), includeAuth: true);

        var controller = Read("src/Crm.WebApi/Controllers/MembersController.cs");
        Assert.Equal(3, Count(controller, "[Authorize(Roles = AppRoles.UserManagers)]"));
        Assert.DoesNotContain("AppRoles.Editors", controller);
        Assert.Equal(3, Count(Read("src/Crm.WebUI/Pages/Members/Index.razor"), "AppRoles.UserManagers"));
    }

    [Fact]
    public void Generate_WithoutAuth_HasNoRoleGuards()
    {
        GenerateWithUi();

        Assert.DoesNotContain("Authorize", Read("src/Crm.WebApi/Controllers/ContactsController.cs"));
        Assert.DoesNotContain("AuthorizeView", Read("src/Crm.WebUI/Pages/Contacts/Index.razor"));
        Assert.DoesNotContain("admin/users", Read("src/Crm.WebUI/Shared/Sidebar.razor"));
        Assert.False(File.Exists(Path.Combine(_root, "src/Crm.WebApi/Infrastructure/AppRoles.cs")));
    }
    [Fact]
    public void Generate_WithAuth_OnExistingUiSolution_UpgradesUnchangedFilesOnce()
    {
        GenerateWithUi();
        var topbar = Path.Combine(_root, "src/Crm.WebUI/Shared/Topbar.razor");
        File.AppendAllText(topbar, "@* edited by hand *@");

        var first = GenerateWithUiAndAuth();
        var key = ReadSecrets()["Jwt:Key"]!.GetValue<string>();
        var second = GenerateWithUiAndAuth();

        Assert.Contains("src/Crm.WebUI/Program.cs", first.Overwritten);
        Assert.Contains("src/Crm.WebUI/App.razor", first.Overwritten);
        Assert.Contains("src/Crm.WebUI/Crm.WebUI.csproj", first.Overwritten);
        Assert.Contains("src/Crm.WebApi/Program.cs", first.Overwritten);
        Assert.Contains("src/Crm.Infrastructure/Crm.Infrastructure.csproj", first.Overwritten);
        Assert.Contains(first.Warnings, w => w.Contains("Topbar.razor"));
        Assert.DoesNotContain("SignOutAsync", File.ReadAllText(topbar));

        Assert.Contains("src/Crm.WebApi/Program.cs", second.KeptExisting);
        Assert.Contains("src/Crm.WebUI/Program.cs", second.KeptExisting);
        Assert.Empty(second.Notes!);
        Assert.Equal(key, ReadSecrets()["Jwt:Key"]!.GetValue<string>());

        var program = Read("src/Crm.WebApi/Program.cs");
        Assert.Equal(1, Count(program, "AddIdentityInfrastructure"));
        Assert.Equal(1, Count(program, "RequireAuthorization"));
        Assert.Equal(1, Count(program, "UseAuthentication"));
        Assert.Equal(1, Count(Read("src/Crm.Infrastructure/Crm.Infrastructure.csproj"), "Identity.EntityFrameworkCore"));
        Assert.Equal(1, Count(Read("README.md"), "## Authentication"));
    }

    [Fact]
    public void Generate_AuthBeforeUi_UiHostingKeepsRequireAuthorization()
    {
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Contact(), null, includeAuth: true);

        var result = GenerateWithUiAndAuth();

        Assert.Empty(result.Warnings);
        var program = Read("src/Crm.WebApi/Program.cs");
        Assert.Contains("app.UseBlazorFrameworkFiles();", program);
        Assert.Equal(1, Count(program, "app.MapControllers().RequireAuthorization();"));
        Assert.True(program.IndexOf("app.MapControllers()") < program.IndexOf("app.MapFallbackToFile"));
        Assert.Contains("<AuthorizeRouteView", Read("src/Crm.WebUI/App.razor"));
    }

    [Fact]
    public void Generate_WithAuth_KeepsExistingSecrets()
    {
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Contact(), "Server=.;Database=Crm");
        var secretsFile = Directory.GetFiles(_secrets, "secrets.json", SearchOption.AllDirectories).Single();
        File.WriteAllText(secretsFile, """{ "ConnectionStrings:DefaultConnection": "Server=.;Database=Crm", "Jwt": { "Key": "mine" } }""");

        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Contact(), "Server=other", includeAuth: true);

        var secrets = ReadSecrets();
        Assert.Equal("Server=.;Database=Crm", secrets["ConnectionStrings:DefaultConnection"]!.GetValue<string>());
        Assert.Equal("mine", secrets["Jwt"]!["Key"]!.GetValue<string>());
        Assert.False(secrets.ContainsKey("Jwt:Key"));
        Assert.True(secrets.ContainsKey("Accounts:AdminPassword"));
    }

    private static ClientDatabaseColumn References(ClientDatabaseColumn column, string table)
    {
        column.ForeignKey = true;
        column.ReferencedTable = table;
        return column;
    }

    private static EntityDefinition Entity(string name, string plural, string table, List<ClientDatabaseColumn> columns)
    {
        var entity = EntityDefinition.FromColumns(columns, name, plural, table, "dbo", out var error);
        Assert.Null(error);
        return entity!;
    }

    [Fact]
    public void Generate_TableWithChangedOn_RefusesStaleUpdates()
    {
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Entity("Region", "Regions", "dbo.Region",
        [
            Column("Id", "int", required: true, key: true, identity: true),
            Column("Name", "nvarchar", 100, required: true),
            Column("ChangedOn", "datetime2", 8, required: true),
        ]), null);

        Assert.Contains("builder.Property(e => e.ChangedOn).IsConcurrencyToken();",
            Read("src/Crm.Infrastructure/Persistence/Configurations/RegionConfiguration.cs"));
        var update = Read("src/Crm.Application/Features/Regions/Commands/UpdateRegionCommand.cs");
        Assert.Contains("public DateTime? ChangedOn { get; init; }", update);
        Assert.Contains("RuleFor(x => x.ChangedOn).NotNull()", update);
        Assert.Contains("if (request.ChangedOn != entity.ChangedOn)", update);
        Assert.Contains("catch (DbUpdateConcurrencyException)", update);
        Assert.Equal(2, Count(update, "throw new ConflictException(nameof(Region), request.Id);"));
        Assert.Contains("using Microsoft.EntityFrameworkCore;", update);
        Assert.Contains("ConflictException conflict =>", Read("src/Crm.WebApi/Infrastructure/GlobalExceptionHandler.cs"));
        Assert.True(File.Exists(Path.Combine(_root, "src/Crm.Application/Common/Exceptions/ConflictException.cs")));
    }

    [Fact]
    public void Generate_TableWithRowVersion_ComparesTheBytes()
    {
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Entity("Note", "Notes", "dbo.Note",
        [
            Column("Id", "int", required: true, key: true, identity: true),
            Column("Title", "nvarchar", 100, required: true),
            Column("ChangedOn", "datetime2", 8, required: true),
            Column("Version", "timestamp", 8, required: true),
        ]), null);

        var configuration = Read("src/Crm.Infrastructure/Persistence/Configurations/NoteConfiguration.cs");
        Assert.Contains(".IsRowVersion()", configuration);
        Assert.DoesNotContain("IsConcurrencyToken", configuration);
        var update = Read("src/Crm.Application/Features/Notes/Commands/UpdateNoteCommand.cs");
        Assert.Contains("public byte[]? Version { get; init; }", update);
        Assert.Contains("if (!request.Version.AsSpan().SequenceEqual(entity.Version))", update);
        Assert.DoesNotContain("request.ChangedOn", update);
    }

    [Fact]
    public void Generate_TableWithoutVersionColumn_UpdatesAsBefore()
    {
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Account(), null);

        var update = Read("src/Crm.Application/Features/Accounts/Commands/UpdateAccountCommand.cs");
        Assert.DoesNotContain("ConflictException", update);
        Assert.Contains("    await context.SaveChangesAsync(cancellationToken);", update);
    }

    [Fact]
    public void Generate_ExistingExceptionHandler_GetsTheConflictCaseOnce()
    {
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Account(), null);
        var handlerFile = Path.Combine(_root, "src/Crm.WebApi/Infrastructure/GlobalExceptionHandler.cs");
        // As generated before conflicts were checked.
        var old = System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(handlerFile),
            @"[ ]*ConflictException conflict => new ProblemDetails\s*\{[^}]*\},\r?\n", "");
        File.WriteAllText(handlerFile, old);
        Assert.DoesNotContain("ConflictException", old);

        var region = Entity("Region", "Regions", "dbo.Region",
        [
            Column("Id", "int", required: true, key: true, identity: true),
            Column("ChangedOn", "datetime2", 8, required: true),
        ]);
        var first = CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", region, null);
        var second = CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", region, null);

        Assert.Contains("src/Crm.WebApi/Infrastructure/GlobalExceptionHandler.cs", first.Overwritten);
        Assert.DoesNotContain("src/Crm.WebApi/Infrastructure/GlobalExceptionHandler.cs", second.Overwritten);
        var handler = File.ReadAllText(handlerFile);
        Assert.Equal(1, Count(handler, "ConflictException conflict =>"));
        Assert.True(handler.IndexOf("ConflictException conflict") < handler.IndexOf("NotFoundException notFound"));
    }

    [Fact]
    public void Generate_NewSolution_HasATestsProjectWithEachTablesTests()
    {
        var result = CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Entity("Region", "Regions", "dbo.Region",
        [
            Column("Id", "int", required: true, key: true, identity: true),
            Column("Name", "nvarchar", 100, required: true),
            Column("ChangedOn", "datetime2", 8, required: true),
            Column("IsDeleted", "bit", 1, required: true),
        ]), null);

        Assert.Contains("tests/Crm.Application.Tests/Crm.Application.Tests.csproj", result.Created);
        Assert.Contains("<Project Path=\"tests/Crm.Application.Tests/Crm.Application.Tests.csproj\" />", Read("Crm.slnx"));
        Assert.Contains("services.AddDbContext<CrmDbContext>(options => options.UseInMemoryDatabase(database));",
            Read("tests/Crm.Application.Tests/Common/TestHost.cs"));

        var tests = Read("tests/Crm.Application.Tests/Features/Regions/RegionFeatureTests.cs");
        Assert.Contains("Name = TestValues.Text(\"Name\", i, 100),", tests);
        Assert.Contains("ChangedOn = read.ChangedOn,", tests);
        Assert.Contains("with { ChangedOn = new DateTime(2000, 1, 1) }", tests);
        Assert.Contains("Assert.ThrowsAsync<ConflictException>", tests);
        Assert.Contains("public async Task Create_without_Name_is_invalid()", tests);
        Assert.Contains("new string('x', 101)", tests);
        Assert.Contains("IgnoreQueryFilters().SingleAsync(x => x.Id == id)", tests);
        Assert.DoesNotContain("Delete_removes_the_record", tests);
    }

    [Fact]
    public void Generate_TableWithoutVersionOrSoftDelete_TestsAHardDelete()
    {
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Account(), null);

        var tests = Read("tests/Crm.Application.Tests/Features/Accounts/AccountFeatureTests.cs");
        Assert.Contains("public async Task Delete_removes_the_record()", tests);
        Assert.DoesNotContain("ConflictException>", tests);
    }

    private static ClientDatabaseColumn PartOf(ClientDatabaseColumn column, string table, string foreignKey, int position)
    {
        References(column, table);
        column.CompositeForeignKey = foreignKey;
        column.CompositeForeignKeyIsPrimaryKey = true;
        column.CompositeForeignKeyPosition = position;
        return column;
    }

    private static EntityDefinition Order() => Entity("Order", "Orders", "dbo.Order",
    [
        Column("Id", "int", required: true, key: true, identity: true),
        Column("Number", "nvarchar", 20, required: true, filter: true),
        Column("Attachment", "varbinary", int.MaxValue),
        Column("Stamp", "varbinary", 8, required: true),
    ]);

    private static EntityDefinition OrderLine() => Entity("OrderLine", "OrderLines", "dbo.OrderLine",
    [
        References(Column("OrderId", "int", required: true, key: true), "dbo.Order"),
        Column("LineNo", "int", required: true, key: true),
        Column("Product", "nvarchar", 100, required: true, filter: true),
        Column("ChangedOn", "datetime2", 8, required: true),
        Column("Photo", "varbinary", int.MaxValue),
    ]);

    private static EntityDefinition LineComment() => Entity("LineComment", "LineComments", "dbo.LineComment",
    [
        Column("Id", "int", required: true, key: true, identity: true),
        PartOf(Column("LineNo", "int", required: true), "dbo.OrderLine", "FK_LineComment_OrderLine", 1),
        PartOf(Column("OrderId", "int", required: true), "dbo.OrderLine", "FK_LineComment_OrderLine", 0),
        Column("Text", "nvarchar", 200, required: true, filter: true),
    ]);

    [Fact]
    public void Generate_CompositeKey_AddressesRecordsByEveryKeyColumn()
    {
        var result = CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", OrderLine(), null);

        Assert.Contains("builder.HasKey(e => new { e.OrderId, e.LineNo });",
            Read("src/Crm.Infrastructure/Persistence/Configurations/OrderLineConfiguration.cs"));
        Assert.Contains("public sealed record OrderLineKey(int OrderId, int LineNo);",
            Read("src/Crm.Application/Features/OrderLines/OrderLineKey.cs"));
        Assert.DoesNotContain("src/Crm.Application/Features/OrderLines/Queries/GetOrderLinesLookupQuery.cs", result.Created);

        var byId = Read("src/Crm.Application/Features/OrderLines/Queries/GetOrderLineByIdQuery.cs");
        Assert.Contains("public sealed record GetOrderLineByIdQuery(int OrderId, int LineNo) : IRequest<OrderLineDto>;", byId);
        Assert.Contains(".Where(e => e.OrderId == request.OrderId && e.LineNo == request.LineNo)", byId);
        Assert.Contains("new NotFoundException(nameof(OrderLine), $\"{request.OrderId}/{request.LineNo}\")", byId);
        Assert.Contains("return new OrderLineKey(entity.OrderId, entity.LineNo);",
            Read("src/Crm.Application/Features/OrderLines/Commands/CreateOrderLineCommand.cs"));
        Assert.Contains("FindAsync([request.OrderId, request.LineNo], cancellationToken)",
            Read("src/Crm.Application/Features/OrderLines/Commands/UpdateOrderLineCommand.cs"));
        Assert.Contains("public sealed record DeleteOrderLineCommand(int OrderId, int LineNo) : IRequest;",
            Read("src/Crm.Application/Features/OrderLines/Commands/DeleteOrderLineCommand.cs"));
        var list = Read("src/Crm.Application/Features/OrderLines/Queries/GetOrderLinesQuery.cs");
        Assert.Contains("_ => request.Descending ? query.OrderByDescending(e => e.OrderId).ThenByDescending(e => e.LineNo) : query.OrderBy(e => e.OrderId).ThenBy(e => e.LineNo),", list);
        Assert.Contains("public int? OrderId { get; set; }", list); // a key column that is a foreign key still filters

        var controller = Read("src/Crm.WebApi/Controllers/OrderLinesController.cs");
        Assert.Contains("[HttpGet(\"{orderId:int}/{lineNo:int}\")]", controller);
        Assert.Contains("return CreatedAtAction(nameof(GetById), new { orderId = key.OrderId, lineNo = key.LineNo }, key);", controller);
        Assert.Contains("if (orderId != command.OrderId || lineNo != command.LineNo)", controller);
        Assert.DoesNotContain("lookup", controller);

        var tests = Read("tests/Crm.Application.Tests/Features/OrderLines/OrderLineFeatureTests.cs");
        Assert.Contains("Assert.Equal(id, new OrderLineKey(item.OrderId, item.LineNo));", tests);
        Assert.Contains("new GetOrderLineByIdQuery(-1, -1)", tests);
    }

    [Fact]
    public void Generate_CompositeKeyWithUi_UsesAKeyRecordAndDropdownsForKeyForeignKeys()
    {
        GenerateWithUi(Order());
        var result = GenerateWithUi(OrderLine());

        Assert.Contains("public sealed record OrderLineKey(int OrderId, int LineNo) : IKeyPath",
            Read("src/Crm.WebUI/Models/OrderLineModel.cs"));
        Assert.Contains("CrudApiClient<OrderLineModel, OrderLineKey>", Read("src/Crm.WebUI/ApiClients/OrderLineApiClient.cs"));
        var index = Read("src/Crm.WebUI/Pages/OrderLines/Index.razor");
        Assert.Contains("await Api.DeleteAsync(OrderLineKey.Of(item));", index);
        Assert.Contains("@attribute [RelatedList(\"Order\", \"Order Lines\", \"orderlines\", \"orderId\")]", index);
        var dialog = Read("src/Crm.WebUI/Pages/OrderLines/OrderLineDialog.razor");
        Assert.Contains("[Parameter] public OrderLineKey? Id { get; set; }", dialog);
        Assert.Contains("SearchLookupAsync<int>(\"api/orders\"", dialog);
        Assert.Contains("<RelatedRecords Entity=\"OrderLine\" Key=\"@(Id!.ToPath())\"", dialog);
        Assert.Contains("IKeyPath", Read("src/Crm.WebUI/ApiClients/CrudApiClient.cs"));
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Generate_BinaryColumns_AreFilesWithTheirOwnEndpoints()
    {
        var result = GenerateWithUi(Order());

        var dto = Read("src/Crm.Application/Features/Orders/OrderDto.cs");
        Assert.DoesNotContain("byte[]", dto);
        Assert.Contains("public int? AttachmentSize { get; init; }", dto);
        Assert.Contains("AttachmentSize = entity.Attachment != null && entity.Attachment.Length > 0 ? entity.Attachment.Length : null,",
            Read("src/Crm.Application/Features/Orders/OrderMappings.cs"));
        Assert.DoesNotContain("Attachment", Read("src/Crm.Application/Features/Orders/Commands/CreateOrderCommand.cs"));
        Assert.DoesNotContain("Stamp", Read("src/Crm.Application/Features/Orders/Commands/UpdateOrderCommand.cs"));

        var set = Read("src/Crm.Application/Features/Orders/Commands/SetOrderStampCommand.cs");
        Assert.Contains("public sealed record SetOrderStampCommand(int Id, byte[]? Content) : IRequest;", set);
        Assert.Contains("RuleFor(x => x.Content).NotNull()", set);
        Assert.Contains("RuleFor(x => x.Content!.Length).LessThanOrEqualTo(8)", set);
        Assert.Contains("entity.Stamp = request.Content!;", set);
        Assert.Contains("return found.Attachment is { Length: > 0 } content ? content : null;",
            Read("src/Crm.Application/Features/Orders/Queries/GetOrderAttachmentQuery.cs"));

        var controller = Read("src/Crm.WebApi/Controllers/OrdersController.cs");
        Assert.Contains("[HttpGet(\"{id:int}/attachment\")]", controller);
        Assert.Contains("[HttpPut(\"{id:int}/stamp\")]", controller);
        Assert.Contains("public async Task<IActionResult> ClearAttachment(int id, CancellationToken cancellationToken)", controller);
        Assert.DoesNotContain("ClearStamp", controller); // it can't be empty
        Assert.Contains("src/Crm.WebApi/Infrastructure/FileContent.cs", result.Created);

        var dialog = Read("src/Crm.WebUI/Pages/Orders/OrderDialog.razor");
        Assert.Contains("<FileField Label=\"Attachment\" Size=\"@_model.AttachmentSize\" Disabled=\"IsNew\"", dialog);
        Assert.Contains("<FileField Label=\"Stamp\" Size=\"@_model.StampSize\" MaxSize=\"8\" Disabled=\"IsNew\"", dialog);
        Assert.Contains("Clear=\"@(() => ClearFileAsync(\"attachment\"))\"", dialog);
        Assert.Contains("src/Crm.WebUI/Shared/Components/FileField.razor", result.Created);
        Assert.Contains("src/Crm.WebUI/wwwroot/js/files.js", result.Created);

        var tests = Read("tests/Crm.Application.Tests/Features/Orders/OrderFeatureTests.cs");
        Assert.Contains("Stamp_larger_than_the_column_is_invalid", tests);
        Assert.Contains("Attachment_can_be_cleared", tests);
    }

    [Fact]
    public void Generate_CompositeForeignKey_LinksFromTheReferencedRecord()
    {
        GenerateWithUi(Order());
        var before = GenerateWithUi(LineComment()); // OrderLine isn't generated yet
        GenerateWithUi(OrderLine());
        var after = GenerateWithUi(LineComment());

        Assert.Contains(before.Notes!, n => n.Contains("(OrderId, LineNo) refers to dbo.OrderLine, which isn't generated yet"));
        var index = Read("src/Crm.WebUI/Pages/LineComments/Index.razor");
        Assert.Contains("@attribute [RelatedList(\"OrderLine\", \"Line Comments\", \"linecomments\", \"orderId,lineNo\")]", index);
        Assert.DoesNotContain("MudAutocomplete", Read("src/Crm.WebUI/Pages/LineComments/LineCommentDialog.razor"));
        Assert.DoesNotContain(after.Notes!, n => n.Contains("dropdown"));
        Assert.Contains("QueryFor", Read("src/Crm.WebUI/Common/RelatedListAttribute.cs"));
    }

    [Fact]
    public void Generate_FileFieldWithCodeBlock_IsSplitIntoCodeBehind()
    {
        GenerateWithUi();
        var markup = Path.Combine(_root, "src/Crm.WebUI/Shared/Components/FileField.razor");
        Assert.DoesNotContain("@code", File.ReadAllText(markup));
        Assert.Contains("public partial class FileField", Read("src/Crm.WebUI/Shared/Components/FileField.razor.cs"));
        File.WriteAllText(markup, File.ReadAllText(markup) + "\n@code {\n    bool _busy;\n}\n"); // as generated before

        var result = GenerateWithUi(Order());

        Assert.Contains("src/Crm.WebUI/Shared/Components/FileField.razor", result.Overwritten);
        Assert.DoesNotContain("@code", File.ReadAllText(markup));
    }

    [Fact]
    public void Generate_UiFromBeforeCompositeKeys_IsPatchedOnce()
    {
        GenerateWithUi();
        // As generated before: single-key addresses only.
        var clientPath = Path.Combine(_root, "src/Crm.WebUI/ApiClients/CrudApiClient.cs");
        File.WriteAllText(clientPath, File.ReadAllText(clientPath).ReplaceLineEndings("\n")
            .Replace(UiSolutionTemplates.ItemUrlAndFileMethods.ReplaceLineEndings("\n"), UiSolutionTemplates.OldItemUrl));
        var relatedPath = Path.Combine(_root, "src/Crm.WebUI/Common/RelatedListAttribute.cs");
        File.WriteAllText(relatedPath, File.ReadAllText(relatedPath).ReplaceLineEndings("\n")
            .Replace(UiSolutionTemplates.RelatedListAddresses.ReplaceLineEndings("\n"), UiSolutionTemplates.OldRelatedListAddresses.ReplaceLineEndings("\n")));
        Assert.DoesNotContain("IKeyPath", File.ReadAllText(clientPath));
        Assert.DoesNotContain("QueryFor", File.ReadAllText(relatedPath));

        var first = GenerateWithUi(OrderLine());
        var second = GenerateWithUi(OrderLine());

        Assert.Contains("src/Crm.WebUI/ApiClients/CrudApiClient.cs", first.Overwritten);
        Assert.Contains("src/Crm.WebUI/Common/RelatedListAttribute.cs", first.Overwritten);
        Assert.DoesNotContain("src/Crm.WebUI/ApiClients/CrudApiClient.cs", second.Overwritten);
        Assert.Equal(1, Count(File.ReadAllText(clientPath), "string ItemUrl(TKey id)"));
        Assert.Contains("id is IKeyPath path", File.ReadAllText(clientPath));
        Assert.Contains("string QueryFor(string key)", File.ReadAllText(relatedPath));
        Assert.Empty(first.Warnings);
    }

    [Fact]
    public void Generate_NewSolution_IsReadyForProduction()
    {
        var result = GenerateWithUiAndAuth();

        foreach (var path in new[] { "Dockerfile", ".dockerignore", ".github/workflows/build.yml",
                     "src/Crm.WebApi/appsettings.Production.json", "src/Crm.WebApi/Infrastructure/DatabaseHealthCheck.cs" })
        {
            Assert.Contains(path, result.Created);
        }
        Assert.Contains("dotnet publish src/Crm.WebApi/Crm.WebApi.csproj -c Release -o /app", Read("Dockerfile"));
        Assert.Contains("ENTRYPOINT [\"dotnet\", \"Crm.WebApi.dll\"]", Read("Dockerfile"));
        Assert.Contains("**/*.env", Read(".dockerignore"));
        Assert.Contains("run: dotnet test Crm.slnx -c Release --no-build", Read(".github/workflows/build.yml"));
        Assert.Contains("\"FormatterName\": \"json\"", Read("src/Crm.WebApi/appsettings.Production.json"));
        Assert.Contains("public sealed class DatabaseHealthCheck(CrmDbContext db) : IHealthCheck",
            Read("src/Crm.WebApi/Infrastructure/DatabaseHealthCheck.cs"));

        var program = Read("src/Crm.WebApi/Program.cs");
        Assert.Contains("using Microsoft.AspNetCore.Diagnostics.HealthChecks;", program);
        Assert.Contains("AddCheck<DatabaseHealthCheck>(\"database\", tags: [\"ready\"]);", program);
        Assert.Contains("app.MapHealthChecks(\"/health/ready\"", program);
        Assert.True(program.IndexOf("MapHealthChecks", StringComparison.Ordinal) < program.IndexOf("app.Run();", StringComparison.Ordinal));
        Assert.Contains(UiSolutionTemplates.BuildCompression, Read(UiSolutionTemplates.ProjectPath("Crm")));
        Assert.Contains("*.env", Read(".gitignore"));

        var readme = Read("README.md");
        Assert.Equal(1, Count(readme, "## Running in production"));
        Assert.Contains("`Jwt__Key`", readme);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Generate_ApiOnlySolution_DocumentsOnlyItsOwnSettings()
    {
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Account(), null);

        var readme = Read("README.md");
        Assert.Contains("`ConnectionStrings__DefaultConnection`", readme);
        Assert.DoesNotContain("Jwt__Key", readme);
        Assert.Contains("MapHealthChecks", Read("src/Crm.WebApi/Program.cs"));
    }

    [Fact]
    public void Generate_SolutionFromBeforeProductionSupport_IsUpgradedOnce()
    {
        GenerateWithUiAndAuth();
        // As generated before: no health checks, no README section or *.env rule, the old WebUI compression setting.
        var programPath = Path.Combine(_root, "src/Crm.WebApi/Program.cs");
        var program = File.ReadAllText(programPath);
        foreach (var line in ProductionTemplates.HealthChecksRegistration.Split('\n')
                     .Concat(ProductionTemplates.HealthChecksEndpoints.Split('\n'))
                     .Append("using Microsoft.AspNetCore.Diagnostics.HealthChecks;"))
        {
            program = program.Replace(line + Environment.NewLine, "");
        }
        File.WriteAllText(programPath, program);
        Assert.DoesNotContain(ProductionTemplates.HealthChecksMarker, program);
        var readmePath = Path.Combine(_root, "README.md");
        var readme = File.ReadAllText(readmePath);
        File.WriteAllText(readmePath, readme[..readme.IndexOf("\n## Running in production", StringComparison.Ordinal)]);
        File.WriteAllText(Path.Combine(_root, ".gitignore"), "bin/\nobj/\n");
        var uiProjectPath = Path.Combine(_root, UiSolutionTemplates.ProjectPath("Crm"));
        File.WriteAllText(uiProjectPath, File.ReadAllText(uiProjectPath)
            .Replace(UiSolutionTemplates.BuildCompression, UiSolutionTemplates.OldBuildCompression));

        var first = GenerateWithUiAndAuth();
        var second = GenerateWithUiAndAuth();

        foreach (var path in new[] { "src/Crm.WebApi/Program.cs", "README.md", ".gitignore", UiSolutionTemplates.ProjectPath("Crm") })
        {
            Assert.Contains(path, first.Overwritten);
            Assert.DoesNotContain(path, second.Overwritten);
        }
        Assert.Equal(2, Count(Read("src/Crm.WebApi/Program.cs"), "app.MapHealthChecks("));
        Assert.Equal(1, Count(Read("README.md"), "## Running in production"));
        Assert.Equal(1, Count(Read(".gitignore"), "*.env"));
        Assert.DoesNotContain(UiSolutionTemplates.OldBuildCompression, Read(UiSolutionTemplates.ProjectPath("Crm")));
        Assert.Empty(first.Warnings);
    }

    [Fact]
    public void Generate_ProgramWithoutTheUsualLines_WarnsInsteadOfGuessing()
    {
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Account(), null);
        File.WriteAllText(Path.Combine(_root, "src/Crm.WebApi/Program.cs"), "var app = WebApplication.Create(args);\nawait app.RunAsync();\n");

        var result = CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Account(), null);

        Assert.Contains(result.Warnings, w => w.Contains("add the health checks") && w.Contains("MapHealthChecks(\"/health/live\""));
        Assert.DoesNotContain("src/Crm.WebApi/Program.cs", result.Overwritten);
    }

    [Fact]
    public void Generate_SolutionWithoutTestsProject_ListsItOnce()
    {
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Account(), null);
        var slnx = Path.Combine(_root, "Crm.slnx");
        // As generated before there was a tests project.
        File.WriteAllText(slnx, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(slnx),
            @"  <Folder Name=""/tests/"">[\s\S]*?</Folder>\r?\n", ""));

        var first = CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Account(), null);
        var second = CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Account(), null);

        Assert.Contains("Crm.slnx", first.Overwritten);
        Assert.DoesNotContain("Crm.slnx", second.Overwritten);
        Assert.Equal(1, Count(Read("Crm.slnx"), "Crm.Application.Tests.csproj"));
    }

    private static EntityDefinition Account() => Entity("Account", "Accounts", "dbo.Account",
    [
        Column("Id", "int", required: true, key: true, identity: true),
        Column("Name", "nvarchar", 100, required: true, filter: true),
    ]);

    // A person: Title is a job title, so the name shown elsewhere is FirstName + LastName.
    private static EntityDefinition Person() => Entity("Person", "People", "dbo.Person",
    [
        Column("Id", "int", required: true, key: true, identity: true),
        Column("Title", "nvarchar", 50),
        Column("FirstName", "nvarchar", 50, required: true, filter: true),
        Column("LastName", "nvarchar", 50, filter: true),
        References(Column("AccountId", "int", required: true), "dbo.Account"),
        References(Column("BackupAccountId", "int"), "dbo.Account"),
        References(Column("OwnerId", "int"), "dbo.User"),
        References(Column("ManagerId", "int"), "dbo.Person"),
    ]);

    private GenerationResult GenerateWithUi(EntityDefinition entity) =>
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", entity, null, includeUi: true, uiTemplateFolder: CreateUiTemplate());

    [Fact]
    public void Generate_LookupEndpoint_UsesTheRecordsName()
    {
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Person(), null);

        var query = Read("src/Crm.Application/Features/People/Queries/GetPeopleLookupQuery.cs");
        Assert.Contains("e.FirstName + \" \" + (e.LastName ?? \"\")", query);
        Assert.Contains("query.Where(e => e.FirstName.Contains(search) || (e.LastName != null && e.LastName.Contains(search)))", query);
        Assert.Contains("query = query.Where(e => ids.Contains(e.Id));", query);
        Assert.DoesNotContain("e.Title", query);
        Assert.Contains("[HttpGet(\"lookup\")]", Read("src/Crm.WebApi/Controllers/PeopleController.cs"));
        Assert.Contains("public sealed record LookupItem<TKey>(TKey Id, string Name);", Read("src/Crm.Application/Common/Models/LookupItem.cs"));
    }

    [Fact]
    public void Generate_ForeignKeys_GetDropdownsWhenTheirTableIsGenerated()
    {
        GenerateWithUi(Account());
        var result = GenerateWithUi(Person());

        var dialog = Read("src/Crm.WebUI/Pages/People/PersonDialog.razor");
        Assert.Contains("<MudAutocomplete T=\"LookupItem<int>\" @bind-Value=\"_accountId\" Label=\"Account\"", dialog);
        Assert.Contains("SearchLookupAsync<int>(\"api/accounts\", text, token)", dialog);
        Assert.Contains("Required=\"true\" RequiredError=\"Account is required.\"", dialog);
        Assert.Contains("_model.AccountId = _accountId!.Id;", dialog);
        Assert.Contains("_model.BackupAccountId = _backupAccountId?.Id;", dialog);
        Assert.Contains("SearchLookupAsync<int>(\"api/people\", text, token)", dialog); // ManagerId refers to its own table
        Assert.Contains("<MudNumericField T=\"int?\" @bind-Value=\"_model.OwnerId\"", dialog); // dbo.User isn't generated

        var list = Read("src/Crm.WebUI/Pages/People/Index.razor");
        Assert.Contains("_accountIdNames = await LookupApi.NamesAsync(Http, \"api/accounts\"", list);
        Assert.Contains("_accountIdNames.GetValueOrDefault(context.AccountId, context.AccountId.ToString()!)", list);
        Assert.Contains("<MudTh>Account</MudTh>", list);

        Assert.Contains(result.Notes!, note => note.Contains("OwnerId refers to dbo.User"));
        Assert.DoesNotContain(result.Notes!, note => note.Contains("Regenerate Account"));
        Assert.Contains("public static class LookupApi", Read("src/Crm.WebUI/ApiClients/Lookup.cs"));
    }

    [Fact]
    public void Generate_ListPage_ShowsForeignKeyNamesEvenWhenColumnsAreFull()
    {
        GenerateWithUi(Account());
        List<ClientDatabaseColumn> columns = [Column("Id", "int", required: true, key: true, identity: true)];
        columns.AddRange(Enumerable.Range(1, 6).Select(i => Column($"Text{i}", "nvarchar", 50, filter: true)));
        columns.Add(References(Column("AccountId", "int", filter: true), "dbo.Account")); // picked, but 7th of 9
        columns.AddRange(Enumerable.Range(7, 2).Select(i => Column($"Text{i}", "nvarchar", 50, filter: true)));
        columns.Add(References(Column("OtherAccountId", "int"), "dbo.Account")); // not picked at all

        GenerateWithUi(Entity("Deal", "Deals", "dbo.Deal", columns));

        var list = Read("src/Crm.WebUI/Pages/Deals/Index.razor");
        Assert.Contains("<MudTh>Account</MudTh>", list);
        Assert.Contains("<MudTh>Other Account</MudTh>", list);
        Assert.Equal(8, System.Text.RegularExpressions.Regex.Matches(list, "<MudTd DataLabel=").Count);
    }

    [Fact]
    public void Generate_ForeignKeyToTableWithoutLookupEndpoint_SaysToRegenerateIt()
    {
        GenerateWithUi(Account());
        var controller = Path.Combine(_root, "src/Crm.WebApi/Controllers/AccountsController.cs");
        File.WriteAllText(controller, File.ReadAllText(controller).Replace("[HttpGet(\"lookup\")]", "")); // as generated before

        var result = GenerateWithUi(Person());

        Assert.Contains(result.Notes!, note => note.Contains("Regenerate Account"));
        Assert.Contains("@bind-Value=\"_accountId\"", Read("src/Crm.WebUI/Pages/People/PersonDialog.razor"));
    }

    // Like the Crm tables: audit columns (CreatedBy is an int, so it can't hold the user) and soft delete.
    private static EntityDefinition Region() => Entity("Region", "Regions", "dbo.Region",
    [
        Column("Id", "int", required: true, key: true, identity: true),
        Column("Name", "nvarchar", 100, required: true, filter: true, sort: true),
        Column("CreatedDate", "datetime2", 8), // a business date, not an audit column
        Column("CreatedOn", "datetime2", 8, required: true, sort: true),
        Column("CreatedBy", "int"),
        Column("ChangedOn", "datetimeoffset", 10, required: true),
        Column("ChangedBy", "nvarchar", 20, required: true),
        Column("IsDeleted", "bit", 1, required: true, filter: true),
        Column("DeletedOn", "datetime2", 8),
        Column("DeletedBy", "nvarchar", 256),
    ]);

    [Fact]
    public void FromColumns_RecognisesAuditAndSoftDeleteColumns()
    {
        var region = Region();
        AuditRole Role(string name) => region.Properties.Single(p => p.Name == name).Audit;

        Assert.Equal(AuditRole.None, Role("CreatedDate"));
        Assert.Equal(AuditRole.CreatedOn, Role("CreatedOn"));
        Assert.Equal(AuditRole.CreatedBy, Role("CreatedBy"));
        Assert.Equal(AuditRole.ChangedOn, Role("ChangedOn"));
        Assert.Equal(AuditRole.IsDeleted, Role("IsDeleted"));
        Assert.True(region.IsSoftDelete);
        Assert.Equal(["Name", "CreatedDate"], region.UpdateProperties.Select(p => p.Name));
        Assert.Equal(["CreatedBy"], region.UnfilledUserColumns.Select(p => p.Name));

        // Without IsDeleted, DeletedOn is an ordinary column; a required non-text "who" column stays an input.
        var plain = Entity("Note", "Notes", "dbo.Note",
        [
            Column("Id", "int", required: true, key: true, identity: true),
            Column("DeletedOn", "datetime2", 8),
            Column("CreatedBy", "int", required: true),
        ]);
        Assert.False(plain.IsSoftDelete);
        Assert.False(plain.HasAuditColumns);
    }

    [Fact]
    public void Generate_AuditColumns_AreFilledByTheHandlers()
    {
        var result = CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Region(), null);

        var create = Read("src/Crm.Application/Features/Regions/Commands/CreateRegionCommand.cs");
        Assert.Contains("CreateRegionCommandHandler(IApplicationDbContext context, ICurrentUser currentUser, TimeProvider clock)", create);
        Assert.Contains("var now = clock.GetUtcNow();", create);
        Assert.Contains("CreatedOn = now.UtcDateTime,", create);
        Assert.Contains("ChangedOn = now,", create); // DateTimeOffset
        Assert.Contains("ChangedBy = currentUser.AuditName(20) ?? \"system\",", create);
        Assert.DoesNotContain("CreatedBy", create);
        Assert.DoesNotContain("public bool IsDeleted", create);
        Assert.Contains("public DateTime? CreatedDate { get; init; }", create);

        var update = Read("src/Crm.Application/Features/Regions/Commands/UpdateRegionCommand.cs");
        Assert.Contains("entity.ChangedOn = now;", update);
        Assert.DoesNotContain("CreatedOn", update);

        Assert.Contains("builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();", Read("src/Crm.WebApi/Program.cs"));
        Assert.Contains("public string? UserName =>", Read("src/Crm.WebApi/Infrastructure/HttpCurrentUser.cs"));
        Assert.Contains("public static string? AuditName(", Read("src/Crm.Application/Common/Interfaces/ICurrentUser.cs"));
        Assert.Contains(result.Notes!, note => note.StartsWith("CreatedBy isn't text"));
    }

    [Theory]
    [InlineData("(getdate())", null, true)]
    [InlineData("(sysutcdatetime())", true, false)] // the table's own default wins
    [InlineData(null, true, true)]                  // no default: follow the rest of the database
    [InlineData(null, null, false)]                 // nothing to go on: UTC
    public void FromColumns_AuditTimesFollowTheDatabaseDefaults(string? createdOnDefault, bool? databaseUsesLocalTime, bool local)
    {
        var columns = new List<ClientDatabaseColumn>
        {
            Column("Id", "int", required: true, key: true, identity: true),
            Column("CreatedOn", "datetime2", 8, required: true),
        };
        columns[1].DefaultValue = createdOnDefault;
        columns.ForEach(c => c.DatabaseUsesLocalTime = databaseUsesLocalTime);
        var entity = Entity("Tag", "Tags", "dbo.Tag", columns);
        Assert.Equal(local, entity.UsesLocalTime);

        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", entity, null);
        var create = Read("src/Crm.Application/Features/Tags/Commands/CreateTagCommand.cs");
        Assert.Contains(local ? "var now = clock.GetLocalNow();" : "var now = clock.GetUtcNow();", create);
        Assert.Contains(local ? "CreatedOn = now.DateTime," : "CreatedOn = now.UtcDateTime,", create);
    }

    [Fact]
    public void Generate_SoftDelete_MarksRowsInsteadOfRemovingThem()
    {
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Region(), null);

        var delete = Read("src/Crm.Application/Features/Regions/Commands/DeleteRegionCommand.cs");
        Assert.Contains("entity.IsDeleted = true;", delete);
        Assert.Contains("entity.DeletedOn = now.UtcDateTime;", delete);
        Assert.Contains("entity.DeletedBy = currentUser.AuditName(256);", delete);
        Assert.DoesNotContain(".Remove(entity)", delete);
        Assert.Contains("builder.HasQueryFilter(e => !e.IsDeleted);",
            Read("src/Crm.Infrastructure/Persistence/Configurations/RegionConfiguration.cs"));

        // Tables without IsDeleted still delete the row, and their handlers need nothing extra.
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Contact(), null);
        var contactDelete = Read("src/Crm.Application/Features/Contacts/Commands/DeleteContactCommand.cs");
        Assert.Contains("context.Set<Contact>().Remove(entity);", contactDelete);
        Assert.Contains("DeleteContactCommandHandler(IApplicationDbContext context)\n", contactDelete.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Generate_WithUi_HidesAuditColumnsFromTheForm()
    {
        GenerateWithUi(Region());

        var dialog = Read("src/Crm.WebUI/Pages/Regions/RegionDialog.razor");
        Assert.Contains("_model.Name", dialog);
        Assert.Contains("_model.CreatedDate", dialog);
        Assert.Contains("InputType=\"InputType.DateTimeLocal\"", dialog);
        foreach (var hidden in new[] { "CreatedOn", "ChangedBy", "IsDeleted", "DeletedOn" })
        {
            Assert.DoesNotContain($"_model.{hidden}", dialog);
        }

        var model = Read("src/Crm.WebUI/Models/RegionModel.cs").ReplaceLineEndings("\n");
        Assert.DoesNotContain("[Required(ErrorMessage = \"Changed By is required.\")]", model);
        Assert.Contains("[Required(ErrorMessage = \"Name is required.\")]", model);

        var list = Read("src/Crm.WebUI/Pages/Regions/Index.razor");
        Assert.Contains("DataLabel=\"Created On\"", list);
        Assert.DoesNotContain("DataLabel=\"Is Deleted\"", list);
    }

    // Like Crm's dbo.User: linked to the sign-in accounts by IdentityId, with secrets that must not leave the database.
    private static EntityDefinition Member() => Entity("Member", "Members", "dbo.Member",
    [
        Column("Id", "int", required: true, key: true, identity: true),
        Column("FirstName", "nvarchar", 100, required: true, filter: true),
        Column("LastName", "nvarchar", 100, required: true, filter: true),
        Column("Email", "nvarchar", 200, required: true),
        Column("IdentityId", "nvarchar", 100),
        Column("AppSecret", "nvarchar", 200, filter: true),
        Column("ResetCode", "nvarchar", 60),
        Column("CreatedBy", "int"),
    ]);

    // Owned by a member; its "who" columns hold member ids.
    private static EntityDefinition Deal() => Entity("Deal", "Deals", "dbo.Deal",
    [
        Column("Id", "int", required: true, key: true, identity: true),
        Column("Name", "nvarchar", 100, required: true, filter: true),
        References(Column("OwnerId", "int", required: true), "dbo.Member"),
        References(Column("ReviewerId", "int"), "dbo.Member"), // a member, but not the owner
        Column("CreatedBy", "int"),
        Column("ChangedBy", "int"),
    ]);

    [Fact]
    public void Generate_SecretColumns_NeverReachTheApiOrUi()
    {
        var result = GenerateWithUi(Member());

        foreach (var path in new[]
                 {
                     "src/Crm.Application/Features/Members/MemberDto.cs",
                     "src/Crm.Application/Features/Members/MemberMappings.cs",
                     "src/Crm.Application/Features/Members/Commands/CreateMemberCommand.cs",
                     "src/Crm.Application/Features/Members/Commands/UpdateMemberCommand.cs",
                     "src/Crm.Application/Features/Members/Queries/GetMembersQuery.cs",
                     "src/Crm.WebUI/Models/MemberModel.cs",
                     "src/Crm.WebUI/Pages/Members/Index.razor",
                     "src/Crm.WebUI/Pages/Members/MemberDialog.razor",
                 })
        {
            var text = Read(path);
            Assert.DoesNotContain("AppSecret", text);
            Assert.DoesNotContain("ResetCode", text);
        }
        // Still mapped, so EF keeps them when it saves a member.
        Assert.Contains("public string? AppSecret { get; set; }", Read("src/Crm.Domain/Entities/Member.cs"));
        Assert.Contains(result.Notes!, note => note.StartsWith("AppSecret, ResetCode look like secrets"));
    }

    [Fact]
    public void Generate_UserTable_HasAMeEndpointAndFillsItsOwnCreatedBy()
    {
        var result = CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Member(), null);

        var query = Read("src/Crm.Application/Features/Members/Queries/GetCurrentMemberQuery.cs");
        Assert.Contains(".Where(e => e.IdentityId == identityId)", query);
        Assert.Contains("new LookupItem<int>(e.Id, e.FirstName + \" \" + e.LastName)", query);
        var controller = Read("src/Crm.WebApi/Controllers/MembersController.cs");
        Assert.Contains("[HttpGet(\"me\")]", controller);
        Assert.Contains("is { } me ? Ok(me) : NoContent();", controller);
        Assert.Contains("CreatedBy = userRecordId,", Read("src/Crm.Application/Features/Members/Commands/CreateMemberCommand.cs"));
        Assert.Contains("builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();", Read("src/Crm.WebApi/Program.cs"));
        Assert.Contains(result.Notes!, note => note.StartsWith("Member is the users table"));
        Assert.Equal(13, CleanArchitectureGenerator.ExistingFeatureFiles("Crm", _root, Member()).Count); // 12 + GetCurrentMemberQuery
    }


    [Fact]
    public void Generate_ForeignKeys_ListTheChildRecordsOnTheParent()
    {
        GenerateWithUi(Account());
        GenerateWithUi(Person());

        var people = Read("src/Crm.WebUI/Pages/People/Index.razor");
        Assert.Contains("@attribute [RelatedList(\"Account\", \"People (Account)\", \"people\", \"accountId\")]", people);
        Assert.Contains("@attribute [RelatedList(\"Account\", \"People (Backup Account)\", \"people\", \"backupAccountId\")]", people);
        Assert.Contains("@attribute [RelatedList(\"Person\", \"People\", \"people\", \"managerId\")]", people);
        Assert.DoesNotContain("RelatedList(\"User\"", people); // dbo.User isn't generated
        Assert.Contains("Showing people for Account @(_accountIdNames.GetValueOrDefault(AccountId.Value, AccountId.ToString()!)).", people);

        // Every dialog shows whatever lists refer to its table, so the parent needs no regenerating.
        var accountDialog = Read("src/Crm.WebUI/Pages/Accounts/AccountDialog.razor");
        Assert.Contains("<RelatedRecords Entity=\"Account\" Key=\"@(Id!.Value.ToString())\" OnOpen=\"Cancel\" />", accountDialog);
        Assert.Contains("public static IReadOnlyList<RelatedListAttribute> For(string parentEntity)",
            Read("src/Crm.WebUI/Common/RelatedListAttribute.cs"));
        Assert.Contains("list.CountRequestFor(Key)", Read("src/Crm.WebUI/Shared/Components/RelatedRecords.razor"));
    }

    [Fact]
    public void OrderForGeneration_PutsTheUsersTableAndReferencedTablesFirst()
    {
        var order = CleanArchitectureGenerator.OrderForGeneration([Deal(), Person(), Account(), Member()]);

        Assert.Equal(["Member", "Deal", "Account", "Person"], order.Select(e => e.Name));
    }

    [Fact]
    public void OrderForGeneration_BreaksACycleOfForeignKeys()
    {
        var team = Entity("Team", "Teams", "dbo.Team",
        [
            Column("Id", "int", required: true, key: true, identity: true),
            References(Column("CaptainId", "int"), "dbo.Player"),
        ]);
        var player = Entity("Player", "Players", "dbo.Player",
        [
            Column("Id", "int", required: true, key: true, identity: true),
            References(Column("TeamId", "int"), "dbo.Team"),
        ]);

        Assert.Equal(["Player", "Team"], CleanArchitectureGenerator.OrderForGeneration([team, player]).Select(e => e.Name));
    }

    [Fact]
    public void Generate_SeveralTablesInOrder_GivesEveryForeignKeyItsDropdown()
    {
        var results = CleanArchitectureGenerator.OrderForGeneration([Person(), Account()]).Select(GenerateWithUi).ToList();

        Assert.DoesNotContain(results.SelectMany(r => r.Notes ?? []), note => note.Contains("refers to dbo.Account"));
        Assert.Contains("SearchLookupAsync<int>(\"api/accounts\", text, token)", Read("src/Crm.WebUI/Pages/People/PersonDialog.razor"));
    }
    [Fact]
    public void Generate_OwnerColumns_StartWithTheSignedInUser()
    {
        var before = GenerateWithUi(Deal());
        Assert.Contains(before.Notes!, note => note.StartsWith("CreatedBy, ChangedBy aren't text") && note.Contains("users table"));
        Assert.DoesNotContain("userRecordId", Read("src/Crm.Application/Features/Deals/Commands/CreateDealCommand.cs"));

        GenerateWithUi(Member());
        var after = GenerateWithUi(Deal());

        var create = Read("src/Crm.Application/Features/Deals/Commands/CreateDealCommand.cs");
        Assert.Contains("using Microsoft.EntityFrameworkCore;", create);
        Assert.Contains("context.Set<Member>().Where(u => u.IdentityId == identityId).Select(u => (int?)u.Id)", create);
        Assert.Contains("CreatedBy = userRecordId,", create);
        Assert.Contains("ChangedBy = userRecordId,", create);
        Assert.Contains("entity.ChangedBy = userRecordId;", Read("src/Crm.Application/Features/Deals/Commands/UpdateDealCommand.cs"));
        Assert.DoesNotContain(after.Notes!, note => note.Contains("aren't text"));

        var dialog = Read("src/Crm.WebUI/Pages/Deals/DealDialog.razor").ReplaceLineEndings("\n");
        Assert.Contains("if (IsNew)\n        {\n            _ownerId = await CurrentLookupAsync<int>(\"api/members\");\n        }\n        else\n        {", dialog);
        Assert.DoesNotContain("_reviewerId = await CurrentLookupAsync", dialog);
        Assert.Contains("async Task<LookupItem<TKey>?> CurrentLookupAsync<TKey>(string resource)", dialog);
    }

    [Fact]
    public void Generate_OwnerColumns_AskToRegenerateAUserTableWithoutMeEndpoint()
    {
        GenerateWithUi(Member());
        var controller = Path.Combine(_root, "src/Crm.WebApi/Controllers/MembersController.cs");
        File.WriteAllText(controller, File.ReadAllText(controller).Replace("[HttpGet(\"me\")]", "")); // as generated before

        var result = GenerateWithUi(Deal());

        Assert.Contains(result.Notes!, note => note.StartsWith("OwnerId starts with the signed-in user once Member is regenerated"));
    }

    [Fact]
    public void Generate_AuditColumns_RegisterServicesInAnExistingProgram()
    {
        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Contact(), null);
        var programFile = Path.Combine(_root, "src/Crm.WebApi/Program.cs");
        var before = File.ReadAllText(programFile).ReplaceLineEndings("\n")
            .Replace("using Crm.Application.Common.Interfaces;\n", "")
            .Replace(SolutionTemplates.AuditServices + "\n", "");
        File.WriteAllText(programFile, before); // as generated before audit columns were supported
        Assert.DoesNotContain("HttpCurrentUser", before);

        var result = CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Region(), null);

        var program = File.ReadAllText(programFile);
        Assert.Contains("using Crm.Application.Common.Interfaces;", program);
        Assert.Contains("builder.Services.AddSingleton(TimeProvider.System);", program);
        Assert.Contains("src/Crm.WebApi/Program.cs", result.Overwritten);
        Assert.Empty(result.Warnings);

        CleanArchitectureGenerator.Generate("Crm", _root, "CrmDbContext", Region(), null);
        Assert.Equal(program, File.ReadAllText(programFile)); // added once
    }


    [Theory]
    [InlineData("", "C:\\x", "Db", "Solution name")]
    [InlineData("1Crm", "C:\\x", "Db", "Solution name")]
    [InlineData("Crm", "relative\\path", "Db", "Root folder")]
    [InlineData("Crm", "C:\\x", "My.Db", "DbContext name")]
    public void Validate_RejectsBadSettings(string name, string root, string dbContext, string expected)
    {
        if (!OperatingSystem.IsWindows() && root.StartsWith("C:")) return;
        Assert.Contains(expected, CleanArchitectureGenerator.Validate(name, root, dbContext));
    }
}
