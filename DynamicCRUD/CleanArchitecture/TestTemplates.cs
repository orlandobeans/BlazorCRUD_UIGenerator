using System.Text;

namespace DynamicCRUD.CleanArchitecture;

/// <summary>
/// The tests project ({Name}.Application.Tests): each table's commands and queries run through MediatR and validation
/// against the real DbContext on EF Core's in-memory database. Project and helpers are solution files (written once);
/// each table's test class is overwritten when the table is regenerated.
/// </summary>
public static class TestTemplates
{
    public const string TestSdkVersion = "17.14.1";
    public const string XunitVersion = "2.9.3";
    public const string XunitRunnerVersion = "3.1.5";

    public static string ProjectFolder(string n) => $"tests/{n}.Application.Tests";
    public static string ProjectPath(string n) => $"{ProjectFolder(n)}/{n}.Application.Tests.csproj";

    public static IEnumerable<(string Path, string Content)> SolutionFiles(string n, string dbContext)
    {
        var folder = ProjectFolder(n);
        yield return (ProjectPath(n), Project(n));
        yield return ($"{folder}/Common/TestHost.cs", TestHost(n, dbContext));
        yield return ($"{folder}/Common/TestValues.cs", TestValues(n));
    }

    public static string FeatureTestsPath(string n, EntityDefinition e) =>
        $"{ProjectFolder(n)}/Features/{e.PluralName}/{e.Name}FeatureTests.cs";

    static string Project(string n) => $$"""
        <Project Sdk="Microsoft.NET.Sdk">

          <PropertyGroup>
            <IsPackable>false</IsPackable>
            <IsTestProject>true</IsTestProject>
          </PropertyGroup>

          <ItemGroup>
            <PackageReference Include="Microsoft.EntityFrameworkCore.InMemory" Version="{{SolutionTemplates.EfCoreVersion}}" />
            <PackageReference Include="Microsoft.NET.Test.Sdk" Version="{{TestSdkVersion}}" />
            <PackageReference Include="xunit" Version="{{XunitVersion}}" />
            <PackageReference Include="xunit.runner.visualstudio" Version="{{XunitRunnerVersion}}" />
          </ItemGroup>

          <ItemGroup>
            <ProjectReference Include="..\..\src\{{n}}.Application\{{n}}.Application.csproj" />
            <ProjectReference Include="..\..\src\{{n}}.Infrastructure\{{n}}.Infrastructure.csproj" />
          </ItemGroup>

          <ItemGroup>
            <Using Include="Xunit" />
          </ItemGroup>

        </Project>

        """;

    static string TestHost(string n, string dbContext) => $$"""
        using {{n}}.Application.Common.Interfaces;
        using {{n}}.Infrastructure.Persistence;
        using MediatR;
        using Microsoft.EntityFrameworkCore;
        using Microsoft.Extensions.DependencyInjection;

        namespace {{n}}.Application.Tests.Common;

        /// <summary>
        /// The Application layer as the API runs it (MediatR, validation, the real DbContext and its mappings and query
        /// filters) on a new in-memory database, with a fixed signed-in user and clock. Each Send runs in its own scope,
        /// like one HTTP request.
        /// </summary>
        public sealed class TestHost : IAsyncDisposable
        {
            readonly ServiceProvider _services;

            public TestHost(string? userId = "test-user-id", string? userName = "tester@example.com")
            {
                var database = Guid.NewGuid().ToString();
                var services = new ServiceCollection();
                services.AddApplication();
                services.AddDbContext<{{dbContext}}>(options => options.UseInMemoryDatabase(database));
                services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<{{dbContext}}>());
                services.AddSingleton<ICurrentUser>(new TestCurrentUser(userId, userName));
                services.AddSingleton<TimeProvider>(Clock);
                _services = services.BuildServiceProvider();
            }

            /// <summary>The time handlers see; change Now to move it.</summary>
            public TestClock Clock { get; } = new();

            public async Task<TResponse> Send<TResponse>(IRequest<TResponse> request)
            {
                await using var scope = _services.CreateAsyncScope();
                return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request);
            }

            public async Task Send(IRequest request)
            {
                await using var scope = _services.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ISender>().Send(request);
            }

            /// <summary>Reads the database directly, e.g. to see soft-deleted rows with IgnoreQueryFilters.</summary>
            public async Task<T> ReadAsync<T>(Func<IApplicationDbContext, Task<T>> read)
            {
                await using var scope = _services.CreateAsyncScope();
                return await read(scope.ServiceProvider.GetRequiredService<IApplicationDbContext>());
            }

            public ValueTask DisposeAsync() => _services.DisposeAsync();
        }

        /// <summary>A clock that stands still at <see cref="Now"/>, in UTC.</summary>
        public sealed class TestClock : TimeProvider
        {
            public DateTimeOffset Now { get; set; } = new(2026, 1, 15, 9, 30, 0, TimeSpan.Zero);

            public override DateTimeOffset GetUtcNow() => Now;

            public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        }

        public sealed record TestCurrentUser(string? UserId, string? UserName) : ICurrentUser;

        """;

    static string TestValues(string n) => $$"""
        namespace {{n}}.Application.Tests.Common;

        public static class TestValues
        {
            /// <summary>Text that differs for each <paramref name="i"/> and fits <paramref name="maxLength"/>.</summary>
            public static string Text(string prefix, int i, int? maxLength = null)
            {
                var text = $"{prefix} {i}";
                return maxLength is { } max && text.Length > max ? text[^max..] : text;
            }
        }

        """;

    /// <summary>Tests for one table: create, read, list, update (and stale updates), validation and delete.</summary>
    public static string FeatureTests(string n, EntityDefinition e)
    {
        // A composite key comes back from create as a {Name}Key record; queries and commands take its parts.
        var ids = e.HasCompositeKey ? e.KeyValues("id") : "id";
        var byId = $"new Get{e.Name}ByIdQuery({ids})";
        var keyAssert = e.HasCompositeKey
            ? $"Assert.Equal(id, new {e.KeyTypeName}({e.KeyValues("item")}));"
            : $"Assert.Equal(id, item.{e.Key.Name});";
        var rowMatch = e.HasCompositeKey ? e.KeyMatch("x", "id") : $"x.{e.Key.Name} == id";
        var missing = string.Join(", ", e.Keys.Select(MissingKey));
        var dto = $"{e.Name}Dto";
        var create = e.CreateProperties.ToList();
        var update = e.UpdateProperties.ToList();
        var token = e.ConcurrencyProperty;
        // A text column the tests can check round-trips (not a foreign key: those may be shown as names elsewhere).
        var text = update.FirstOrDefault(p => p.IsString && p.ReferencedTable is null && !p.IsKey);
        var requiredText = create.FirstOrDefault(p => p.IsString && !p.IsNullable && !p.IsKey);
        var limitedText = create.FirstOrDefault(p => p.IsString && p.MaxLength is not null && !p.IsKey);
        var isDeleted = e.AuditProperty(AuditRole.IsDeleted);
        var createdOn = e.AuditProperty(AuditRole.CreatedOn) is { ClrType: "DateTime" or "DateTimeOffset" } c ? c : null;

        var tests = new List<string>
        {
            $$"""
                [Fact]
                public async Task Create_then_get_by_id_returns_the_record()
                {
                    await using var host = new TestHost();

                    var id = await host.Send(NewCreate(1));
                    var item = await host.Send({{byId}});

                    {{keyAssert}}{{(text is not null && create.Contains(text) ? $"\n        Assert.Equal(NewCreate(1).{text.Name}, item.{text.Name});" : "")}}{{(createdOn is not null ? $"\n        Assert.Equal({(createdOn.ClrType == "DateTime" ? "host.Clock.Now.UtcDateTime" : "host.Clock.Now")}, item.{createdOn.Name});" : "")}}
                }
            """,
            $$"""
                [Fact]
                public async Task List_pages_through_the_records()
                {
                    await using var host = new TestHost();
                    for (var i = 1; i <= 3; i++)
                    {
                        await host.Send(NewCreate(i));
                    }

                    var page = await host.Send(new Get{{e.PluralName}}Query { PageNumber = 1, PageSize = 2 });

                    Assert.Equal(3, page.TotalCount);
                    Assert.Equal(2, page.Items.Count);
                }
            """,
            $$"""
                [Fact]
                public async Task Get_by_id_of_a_missing_record_is_not_found()
                {
                    await using var host = new TestHost();

                    await Assert.ThrowsAsync<NotFoundException>(() => host.Send(new Get{{e.Name}}ByIdQuery({{missing}})));
                }
            """,
        };

        if (update.Count > 0 || token is not null)
        {
            tests.Add($$"""
                    [Fact]
                    public async Task Update_saves_the_changes()
                    {
                        await using var host = new TestHost();
                        var id = await host.Send(NewCreate(1));
                        var read = await host.Send({{byId}});

                        await host.Send(NewUpdate(id, read, 2));

                        var item = await host.Send({{byId}});{{(text is not null ? $"\n        Assert.Equal(NewUpdate(id, read, 2).{text.Name}, item.{text.Name});" : $"\n        {keyAssert}")}}
                    }
                """);
        }

        if (token is not null)
        {
            tests.Add($$"""
                    [Fact]
                    public async Task Update_of_a_record_changed_since_it_was_read_is_refused()
                    {
                        await using var host = new TestHost();
                        var id = await host.Send(NewCreate(1));
                        var read = await host.Send({{byId}});

                        // Someone else saved it after this client read it: the client's {{token.Name}} no longer matches.
                        var stale = NewUpdate(id, read, 2) with { {{token.Name}} = {{OtherValue(token)}} };

                        await Assert.ThrowsAsync<ConflictException>(() => host.Send(stale));
                    }
                """);
            if (!token.IsNullable)
            {
                tests.Add($$"""
                        [Fact]
                        public async Task Update_without_{{token.Name}}_is_invalid()
                        {
                            await using var host = new TestHost();
                            var id = await host.Send(NewCreate(1));
                            var read = await host.Send({{byId}});

                            await Assert.ThrowsAsync<ValidationException>(() => host.Send(NewUpdate(id, read, 2) with { {{token.Name}} = null }));
                        }
                    """);
            }
        }

        if (requiredText is not null)
        {
            tests.Add($$"""
                    [Fact]
                    public async Task Create_without_{{requiredText.Name}}_is_invalid()
                    {
                        await using var host = new TestHost();

                        await Assert.ThrowsAsync<ValidationException>(() => host.Send(NewCreate(1) with { {{requiredText.Name}} = "" }));
                    }
                """);
        }

        if (limitedText is not null)
        {
            tests.Add($$"""
                    [Fact]
                    public async Task Create_with_too_long_{{limitedText.Name}}_is_invalid()
                    {
                        await using var host = new TestHost();

                        await Assert.ThrowsAsync<ValidationException>(() => host.Send(NewCreate(1) with { {{limitedText.Name}} = new string('x', {{limitedText.MaxLength! + 1}}) }));
                    }
                """);
        }

        foreach (var file in e.BinaryProperties)
        {
            var length = Math.Min(4, file.MaxLength ?? 4);
            var bytes = string.Join(", ", Enumerable.Range(1, length));
            tests.Add($$"""
                    [Fact]
                    public async Task {{file.Name}}_upload_is_read_back_and_its_size_listed()
                    {
                        await using var host = new TestHost();
                        var id = await host.Send(NewCreate(1));
                        byte[] content = [{{bytes}}];

                        await host.Send(new Set{{e.Name}}{{file.Name}}Command({{ids}}, content));

                        Assert.Equal(content, await host.Send(new Get{{e.Name}}{{file.Name}}Query({{ids}})));
                        Assert.Equal({{length}}, (await host.Send({{byId}})).{{file.SizeName}});
                    }
                """);
            if (file.IsNullable)
            {
                tests.Add($$"""
                        [Fact]
                        public async Task {{file.Name}}_can_be_cleared()
                        {
                            await using var host = new TestHost();
                            var id = await host.Send(NewCreate(1));
                            await host.Send(new Set{{e.Name}}{{file.Name}}Command({{ids}}, [{{bytes}}]));

                            await host.Send(new Set{{e.Name}}{{file.Name}}Command({{ids}}, null));

                            Assert.Null(await host.Send(new Get{{e.Name}}{{file.Name}}Query({{ids}})));
                            Assert.Null((await host.Send({{byId}})).{{file.SizeName}});
                        }
                    """);
            }
            if (file.MaxLength is { } max)
            {
                tests.Add($$"""
                        [Fact]
                        public async Task {{file.Name}}_larger_than_the_column_is_invalid()
                        {
                            await using var host = new TestHost();
                            var id = await host.Send(NewCreate(1));

                            await Assert.ThrowsAsync<ValidationException>(() => host.Send(new Set{{e.Name}}{{file.Name}}Command({{ids}}, new byte[{{max + 1}}])));
                        }
                    """);
            }
        }

        tests.Add(isDeleted is null
            ? $$"""
                    [Fact]
                    public async Task Delete_removes_the_record()
                    {
                        await using var host = new TestHost();
                        var id = await host.Send(NewCreate(1));

                        await host.Send(new Delete{{e.Name}}Command({{ids}}));

                        await Assert.ThrowsAsync<NotFoundException>(() => host.Send({{byId}}));
                        Assert.False(await host.ReadAsync(db => db.Set<{{e.Name}}>().AnyAsync(x => {{rowMatch}})));
                    }
                """
            : $$"""
                    [Fact]
                    public async Task Delete_marks_the_record_deleted_and_hides_it()
                    {
                        await using var host = new TestHost();
                        var id = await host.Send(NewCreate(1));

                        await host.Send(new Delete{{e.Name}}Command({{ids}}));

                        await Assert.ThrowsAsync<NotFoundException>(() => host.Send({{byId}}));
                        var row = await host.ReadAsync(db => db.Set<{{e.Name}}>().IgnoreQueryFilters().SingleAsync(x => {{rowMatch}}));
                        Assert.True(row.{{isDeleted.Name}} == true);
                    }
                """);

        var createValues = create.Select(p => $"{p.Name} = {SampleValue(p)},");
        var updateValues = e.Keys.Select(k => e.HasCompositeKey ? $"{k.Name} = id.{k.Name}," : $"{k.Name} = id,")
            .Concat(update.Select(p => $"{p.Name} = {SampleValue(p)},"))
            .Concat(token is null ? [] : [$"{token.Name} = read.{token.Name},"]);
        var newUpdate = update.Count == 0 && token is null ? "" : $$"""


                static Update{{e.Name}}Command NewUpdate({{e.KeyTypeName}} id, {{dto}} read, int i) => new()
                {
            {{string.Join("\n", updateValues.Select(v => "        " + v))}}
                };
            """;

        return $$"""
            // <auto-generated> by DynamicCRUD. Regenerating this table overwrites this file. </auto-generated>
            #nullable enable
            using FluentValidation;
            using {{n}}.Application.Common.Exceptions;
            using {{n}}.Application.Features.{{e.PluralName}};
            using {{n}}.Application.Features.{{e.PluralName}}.Commands;
            using {{n}}.Application.Features.{{e.PluralName}}.Queries;
            using {{n}}.Application.Tests.Common;
            using {{n}}.Domain.Entities;
            using Microsoft.EntityFrameworkCore;

            namespace {{n}}.Application.Tests.Features.{{e.PluralName}};

            public sealed class {{e.Name}}FeatureTests
            {
                /// <summary>A valid new record; <paramref name="i"/> makes its values differ from other records'.</summary>
                static Create{{e.Name}}Command NewCreate(int i) => new()
                {
            {{string.Join("\n", createValues.Select(v => "        " + v))}}
                };{{newUpdate}}

            {{string.Join("\n\n", tests)}}
            }

            """;
    }

    /// <summary>A C# expression for a valid value of the property, varying with i.</summary>
    static string SampleValue(PropertyDefinition p) => p.ClrType switch
    {
        "string" => $"TestValues.Text(\"{p.Name}\", i{(p.MaxLength is { } max ? $", {max}" : "")})",
        "int" => "i",
        "long" => "(long)i",
        "short" => "(short)i",
        "byte" => "(byte)i",
        "bool" => "true",
        "decimal" => "i + 0.5m",
        "double" => "i + 0.5",
        "float" => "i + 0.5f",
        "DateTime" => "new DateTime(2026, 1, 1).AddDays(i)",
        "DateTimeOffset" => "new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(i)",
        "TimeSpan" => "TimeSpan.FromMinutes(i)",
        "Guid" => "Guid.NewGuid()",
        "byte[]" => "new byte[] { 1, 2, (byte)i }",
        _ => "default!",
    };

    /// <summary>A value the record's concurrency column never has, standing for "changed since".</summary>
    static string OtherValue(PropertyDefinition p) => p.ClrType switch
    {
        "byte[]" => "new byte[] { 9, 9, 9, 9 }",
        "DateTimeOffset" => "new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero)",
        _ => "new DateTime(2000, 1, 1)",
    };

    static string MissingKey(PropertyDefinition key) => key.ClrType switch
    {
        "string" => "\"missing\"",
        "Guid" => "Guid.NewGuid()",
        "long" => "-1L",
        "short" => "(short)-1",
        _ => "-1",
    };
}
