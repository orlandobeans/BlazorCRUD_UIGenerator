using DynamicCRUD.CleanArchitecture;
using DynamicCRUD.Services;

namespace DynamicCRUDTests.CleanArchitecture;

public sealed class CleanArchitectureGeneratorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DynamicCRUDTests", Guid.NewGuid().ToString("N"));
    private readonly string _template = Path.Combine(Path.GetTempPath(), "DynamicCRUDTests", Guid.NewGuid().ToString("N") + "-template");

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        if (Directory.Exists(_template)) Directory.Delete(_template, recursive: true);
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
    public void FromColumns_WithCompositeKey_ReturnsError()
    {
        var columns = new List<ClientDatabaseColumn> { Column("A", "int", key: true), Column("B", "int", key: true) };

        var entity = EntityDefinition.FromColumns(columns, "Link", "Links", "dbo.Link", "dbo", out var error);

        Assert.Null(entity);
        Assert.Contains("Composite", error);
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
        Assert.Equal(10, existing.Count);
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
        Assert.Equal(14, CleanArchitectureGenerator.ExistingFeatureFiles("Crm", _root, Contact(), includeUi: true).Count);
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
    public void Generate_WithUi_ModelAndPagesFollowColumns()
    {
        GenerateWithUi();

        var model = Read("src/Crm.WebUI/Models/ContactModel.cs");
        Assert.Contains("[Required(ErrorMessage = \"First Name is required.\")]", model);
        Assert.Contains("[StringLength(50)]", model);
        Assert.Contains("[Required(ErrorMessage = \"Created On is required.\")]", model);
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
        Assert.Contains("InputType=\"InputType.DateTimeLocal\"", dialog);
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
