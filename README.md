# Blazor CRUD UI Generator

![screenshot](DynamicCRUD/wwwroot/images/Screenshot.png)

[Demo Video:](https://youtu.be/rJrNwR4Mf7A)


This project can be used to create the C# classes and Blazor components to provide rudimentary CRUD functionality for any table in a SQL Server Database, along with the ability to filter and sort.

Before you can run the automated process you need to enter an entry in the configuration file 'projectMappings.json' in the root of the project.  Note the database name is in fact the name of the connection string in the 'appsettings.json' style.

The namespaces are what will be used in the actual classes so if you want the code to compile first time you need to fill this incorrectly.
 
The folders are what the system will use to place the files in your project. Also note that if the files already exist they will be overridden.

```json
    "Projects": [
        {
            "DatabaseName": "TemplateDatabase",
            "Namespaces": {
                "RazorNamespace": "BlazorApp.Template.Components",
                "DtoNamespace": "BlazorApp.Template",
                "DataServiceNamespace": "BlazorApp.Template",
                "RepositoryNamespace": "BlazorApp.Template"
            },
            "Folders": {
                "RazorFolder": "C:\\Users\\MPhil\\source\\repos\\DevelopmentTemplate_24\\BlazorApp.Template\\BlazorApp.Template\\Components\\Pages",
                "DtoFolder": "C:\\Users\\MPhil\\source\\repos\\DevelopmentTemplate_24\\BlazorApp.Template\\BlazorApp.Template\\DTO",
                "DataServiceFolder": "C:\\Users\\MPhil\\source\\repos\\DevelopmentTemplate_24\\BlazorApp.Template\\BlazorApp.Template\\Services",
                "RepositoryFolder": "C:\\Users\\MPhil\\source\\repos\\DevelopmentTemplate_24\\BlazorApp.Template\\BlazorApp.Template\\Repositories"
            }
        }
    ]
```

Primarily it is done this way so that your project no matter how it is configured will not affecct the running of this appllication. Unlike the MVC scaffolding that stops working if you make too many changes in a project.

## Dependencies

Your project would require the following to be set up:

1. [Automapper](https://automapper.org/) will need to be set up in your project.
2. [Ardalis.GuardClauses NuGet Package](https://github.com/ardalis/guardclauses) will also need to be installed.
3. When deleting a record created classes will try to call a Blazor component called BlazoredModalConfirmDialog*. This can be found in this project under the Shared folder.
4. Each model will need to exist in your project along with the DB context with the DbSet already added.
5. The Blazor components are set up to use Bootstrap 5 by default.
6. Entity Framework Core.

* If you opt to not use Blazored Modal / Blazored Toast, for compatibility with an MVC application. You will need to copy across BlazoredModalConfirmDialogMVC instead.

Please see the sample application project which contains these dependencies, for more information.

## Quick Start - How to Use (see video above)

1. Edit the appsettings.json file in the root of DynamicCRUD project. To make the "DefaultConnection" point to your database in SQL Server.

2. Run the application and navigate to the CRUD Generator page, optionally select a different project to connect to if the default is not the one you want. 

3. Optionally, enter a search term to filter down to a particular table, then select the table in the drop-down list.

4. Click on Populate Columns button.

5. The list of columns should now be displayed.  Check the filter checkboxes for each string column that you wish to filter on. Also check each sort column that you wish to sort by.

6. Enter the singular model name and a plural name. Note the model should already exist in the destination project and be entered in the DB Context.

7. If the primary key is set up correctly the PK Override should not be necessary.  However if the primary key has not been set up correctly it may be necessary to use the override.  In any case a primary key is definitely required for CRUD operations to be successful.

8. If the table has a parent, you can select a foreign key (One only).

9. Then click Generate C# Classes button, at the bottom of the page.

10. You should now be asked to confirm you wish to overwrite any existing files.  Click Yes to proceed.

11. Copy the code that is displayed in the text boxes into your project, where applicable. Note you can click the Copy button to the right of each box.

12. You can now switch to your project and attempt to compile. Good luck and happy coding!

## Clean Architecture Web API (CQRS + MediatR)

Pick **Clean Architecture Web API** under *Generate* on the generator page to produce a .NET 10 solution instead of Blazor pages:

* `<Name>.Domain` – entities
* `<Name>.Application` – MediatR 12.5 commands and queries, FluentValidation validators, DTOs and generated mapping code (no AutoMapper)
* `<Name>.Infrastructure` – EF Core DbContext and one `IEntityTypeConfiguration` per table
* `<Name>.WebApi` – one controller per table, problem-details error handling, OpenAPI with Scalar
* `tests/<Name>.Application.Tests` – xUnit tests that run each table's commands and queries through MediatR and validation against the real DbContext on EF Core's in-memory database: create and read back, paging, not found, update, refusing a stale update, validation and delete (soft or hard). Each table's `<Entity>FeatureTests.cs` is overwritten when the table is regenerated; `dotnet test` runs them with no database. Solutions generated before get the project, its `.slnx` entry and a README section on their next generation.
* `<Name>.WebUI` (optional, on by default) – Blazor WebAssembly UI built with MudBlazor and modelled on a UI template project (see below). Each table gets a list page (`Pages/<Plural>/Index.razor`: search, sortable columns, server-side paging, delete confirmation) and an add/edit dialog (`<Entity>Dialog.razor`) that shows the API's validation errors next to the fields. It calls the Web API over HTTP only, through a typed client per table. The WebApi project serves the UI, so `dotnet run --project src/<Name>.WebApi` runs both (http://localhost:5080). The WebUI project can also run on its own (http://localhost:5090): in Development it calls the API at `ApiBaseAddress` (`wwwroot/appsettings.Development.json`), and the API allows localhost origins in Development only.

The first table you generate creates the solution; every later table only adds its own files (entity, configuration, DTO, mappings, list, get-by-id and lookup queries, create/update/delete commands, controller). Handlers, validators, configurations and controllers are found by assembly scanning, so nothing needs registering. Solution-level files are never overwritten; a table's own files are overwritten when you regenerate that table, and the confirm dialog lists them first. The connection string is stored in user secrets for the WebApi project, not in the generated source.

To generate **several tables at once**, tick them in the list under the Clean Architecture settings (the table filter narrows it; *Select all* leaves out `AspNet*`, `__EFMigrationsHistory` and `sysdiagrams`) and press *Generate N selected tables*. Each table gets its columns' defaults, as *Populate Columns* loads them, and its default model and plural names; generate a table on its own to change those. They are generated in an order that lets every foreign key get its dropdown: the users table first, then each table after the tables it points at. A cycle of foreign keys is broken where it is found, and that table's note says to regenerate it. One confirmation lists every file that will be overwritten, and the result shows each table's counts, warnings and notes.

Add a `CleanArchitecture` section to the project's entry in `projectMappings.json`:

```json
"CleanArchitecture": {
    "SolutionName": "Crm",
    "RootFolder": "C:\\source\\CrmCleanArch",
    "DbContextName": "CrmDbContext",
    "IncludeBlazorUi": true,
    "UiTemplateFolder": "C:\\source\\BlazorBlueprint",
    "IncludeAuth": true
}
```

`UiTemplateFolder` is the UI template: a solution folder with a `src\*.WebUI` project (such as BlazorBlueprint), or that project's folder itself. The generator copies its theme (`Shared/CustomTheme.cs`), stylesheets (Tailwind, Metronic, app and site CSS), KeenIcons, logo and favicon, and its `SidebarLink` / `SidebarGroup` components, renaming their namespace. It generates the rest to match the template's conventions: the Metronic sidebar and header layout, and MudBlazor list pages with add/edit dialogs. The template's tenancy and other app features are not copied; sign-in is generated separately (see Authentication below). Copied files are written once, like the other solution files, so later changes to the template are not picked up by an existing solution.

The UI's sidebar finds list pages by their `[EntityPage]` attribute and its API clients are registered by scanning, so new tables need no edits there either. Turning the UI on for an existing API solution adds the `.WebUI` project to the `.slnx` and makes the WebApi project serve it (a project reference, `UseBlazorFrameworkFiles`, `UseStaticFiles` and an `index.html` fallback).

### Related tables (foreign keys)

When the columns load, the generator reads the table's foreign keys from SQL Server: it ticks **Foreign Key?** and shows the table each one refers to. Foreign keys made of several columns are covered under *Keys of several columns* below.

* Every table's API gets a lookup endpoint, `GET api/<plural>/lookup?search=text` or `?ids=1&ids=2`, that returns `{ id, name }` pairs. The name is `FirstName LastName` when the table has both, otherwise the first column called Name, FullName, DisplayName, Title, Subject, Code, Email, EmailAddress, UserName or Description, otherwise the first text column, otherwise the key.
* In the UI, a foreign key whose table is already generated becomes a searchable dropdown of that table's records in the add/edit dialog, and its list column shows names instead of ids. A foreign key that can't be empty must have a record chosen before saving.
* A foreign key whose table isn't generated yet stays a plain input, and the result lists a note. Generate the referenced table first, then the table that refers to it, to get the dropdown. A table generated with an earlier version of the generator has no lookup endpoint: regenerate it too (the note says so).
* Related lists: each dropdown also registers the table's list page as a related list of the referenced table (`[RelatedList]` in `Common/RelatedListAttribute.cs`). Editing a record shows a **Related** section with every list that refers to it and how many records each has, e.g. an account's *Contacts 12*. A click opens that list filtered to the record (`contacts?accountId=5`, "Showing contacts for Account Acme Ltd"). Because the child registers itself, a parent generated with this version picks up children generated later without being regenerated (a parent generated earlier needs regenerating once). When a table has two dropdowns to the same table, the lists are told apart by the column, e.g. *People (Backup Account)*.

### Keys of several columns and file columns

* **Composite primary keys** (e.g. `OrderLine(OrderId, LineNo)`) are supported end to end. The Application layer gets an `OrderLineKey` record that create returns, and get, update and delete take every key column. The API addresses records as `api/orderlines/{orderId}/{lineNo}`, and lists sort by all the key columns. The UI's model has its own `OrderLineKey : IKeyPath`. The add/edit dialog asks for the key columns when adding, using a dropdown for a key column that is a foreign key, and shows them read-only when editing. Such a table has no lookup endpoint, so foreign keys to it are plain inputs.
* **Foreign keys of several columns** (e.g. `LineComment(OrderId, LineNo)` → `OrderLine`) are plain inputs and list filters. When they refer to the whole primary key of a generated table, that table's records also list them under **Related** (`linecomments?orderId=7&lineNo=2`). The order of generating works as for single-column foreign keys: the note tells you when to regenerate.
* **`varbinary` / `binary` / `image` columns**, other than a `rowversion`, are files. They are left out of the DTOs and of create and update; instead the DTO carries a `PhotoSize` (bytes, null when empty). Each column gets its own endpoints: `GET {record}/photo` downloads it (204 when empty; the type is guessed from the content, e.g. PNG or PDF), `PUT {record}/photo` uploads it as multipart form field `file` (checked against the column's size), and `DELETE {record}/photo` clears it when it can be empty. Uploads bump the concurrency token and the ChangedOn/ChangedBy columns like an edit does. In the dialog of a saved record, each file column has download, upload and clear buttons.
* A UI generated by an earlier version has its `CrudApiClient` and `RelatedListAttribute` patched once, the next time a table is generated with the UI (a file edited too much to patch gets a warning when the table needs it).

### Audit columns and soft delete

Columns with the usual audit names are filled by the API and left out of the add/edit form:

* `CreatedOn` / `CreatedAt` and `ChangedOn` / `ModifiedOn` / `UpdatedOn` (and their `...At` / `...Utc` forms): the current time. A new record gets both. The time is local when the table's date defaults use `getdate()` (or it has none and most of the database's do), so new rows match what the database already records; otherwise it is UTC.
* `CreatedBy` and `ChangedBy` / `ModifiedBy` / `UpdatedBy`: the signed-in user's name (cut to the column's length), or `system` when nobody is signed in and the column can't be empty. A "who" column that isn't text (for example an `int` user id) can't hold the signed-in user, so it isn't filled; the result says so.
* A table with an `IsDeleted` bit uses soft delete. Deleting sets `IsDeleted` (and `DeletedOn` / `DeletedBy` when present) instead of removing the row. An EF query filter then hides deleted rows from lists, lookups, get-by-id, update and delete. The list page doesn't show these columns.

The handlers get the user from `ICurrentUser` (the Application layer) and the time from `TimeProvider`. Both are registered in the WebApi `Program.cs`; an older solution has them added the first time a table with audit columns is generated.

### Users table, owners and secrets

A table with a column linking each row to a sign-in account (`IdentityId`, `IdentityUserId`, `AspNetUserId` or `ApplicationUserId`, holding `AspNetUsers.Id`) is the users table. Generate it like any other table; then:

* Its API gets `GET api/<plural>/me`: the signed-in user's own record as `{ id, name }`, or 204 when they have none.
* In other tables, a foreign key to it named `Owner...`, `AssignedTo...` or `SalesRep...` starts with the signed-in user's record when adding a record (it can still be changed).
* "Who" audit columns (`CreatedBy`, `ChangedBy`, `DeletedBy`) whose type matches its key are filled with the signed-in user's record key.

Generate the users table first, then (re)generate the tables that refer to it; the result says when one needs regenerating.

Columns named like secrets (`...Password`, `...PasswordHash`, `...Secret`, `...Token`, `...ApiKey`, `AppKey`, `ResetCode`, `ActivationCode`, `Salt`, `SecurityStamp`...) stay mapped, so saving a record keeps them, but they are left out of the DTOs, commands, search, sorting and the UI: the API never sends or accepts them.

### Edits by two people at once

When a table has a `rowversion` (`timestamp`) column, or else a `ChangedOn` audit column, an update must send back the value it read with the record. If the record was saved by someone else since then, the API answers **409** ("This record has changed.") instead of overwriting their changes, and the UI's edit dialog shows that message; closing and reopening the record shows the latest version. `ChangedOn` becomes an EF concurrency token, so a save that races another one is refused as well. Tables with neither column keep last-save-wins. Deletes are not checked. Existing solutions get `ConflictException` and the 409 case in `GlobalExceptionHandler.cs` the next time such a table is generated.

### Authentication (optional)

`IncludeAuth` (the *Add authentication* checkbox) adds sign-in to the API and, when it is generated, the UI:

* **API** – ASP.NET Core Identity on the database's existing `AspNet*` tables (created on first start when the database has none), through its own `AuthDbContext` in `Infrastructure/Identity`. `/api/auth` signs in with an email address or user name, issues JWT access tokens (15 minutes) and rotating refresh tokens (14 days, stored hashed in `AspNetUserTokens`), registers users, and handles Google and Microsoft sign-in. Every other endpoint requires a signed-in user (`MapControllers().RequireAuthorization()`), and Scalar gets an *Authorize* button.
* **UI** – login, register and external sign-in pages in a sidebar-free layout, a user menu with *Sign out* in the header, and a token handler that adds the access token to API calls and refreshes it before it expires. Every page requires a signed-in user (`Pages/_Imports.razor`).
* **Secrets** – the generator adds a random JWT signing key and an admin user (`admin@<solution>.local`, random password) to the WebApi project's user secrets; the admin is created in the `Admin` role when the API first starts. Existing secrets are never replaced. Google and Microsoft sign-in turn on when their client id and secret are added to user secrets (see the generated README).

* **Roles** – anyone signed in can view; `Editor` can also add and edit; `Admin` can also delete, change the users table and assign roles on the UI's *Users and roles* page (`/admin/users`). Nobody gets a role automatically, so new and existing accounts start read-only. The rules live in the generated `WebApi/Infrastructure/AppRoles.cs` (used by every generated controller's add, edit and delete endpoints) and its UI twin `WebUI/Auth/AppRoles.cs` (hides the buttons the API would refuse). Solutions that had authentication before roles get both files, the admin API and page and the sidebar link on their next generation; each table's controller and list page pick up the guards when that table is regenerated.

Authentication can be turned on for an existing solution: the Infrastructure project and the WebApi `Program.cs` are patched once, and the UI's `Program.cs`, `App.razor`, `Topbar.razor` and project file are replaced only if they are unchanged since they were generated (edited ones are listed as warnings for you to update by hand).

### Running in production

Every generated solution also gets what it needs outside a development machine:

* **Health checks** – `/health/live` (the app is running) and `/health/ready` (the database answers too, through `WebApi/Infrastructure/DatabaseHealthCheck.cs`), open to everyone and mapped in `Program.cs`.
* **Structured logs** – `appsettings.Production.json` switches the console logger to one JSON object per line, with UTC timestamps and scopes.
* **Docker** – a multi-stage `Dockerfile` that publishes the WebApi (and the UI it serves) into the ASP.NET runtime image, running as a non-root user on port 8080, and a `.dockerignore` that keeps `bin`, `obj`, tests and `*.env` files out of the build.
* **CI** – `.github/workflows/build.yml` restores, builds and tests the solution on pushes and pull requests (GitHub, Gitea and Forgejo Actions).
* **Settings** – the generated README's *Running in production* section lists the environment variables that replace user secrets (`ConnectionStrings__DefaultConnection`, `Jwt__Key`, ...); `*.env` files are git-ignored.

Solutions generated before get all of this on their next generation: `Program.cs` is patched once (or a warning shows the lines to add when it has been changed too much), the README section and the `*.env` rule are added once, and the WebUI project's `DisableBuildCompression` setting is limited to Debug builds. Before that change, a Release publish of the WebApi failed with "Endpoints not found for compressed asset".

The templates are plain C# in `DynamicCRUD/CleanArchitecture` (`SolutionTemplates.cs`, `FeatureTemplates.cs`, `UiSolutionTemplates.cs` / `UiFeatureTemplates.cs` for the UI, and `AuthTemplates.cs` / `UiAuthTemplates.cs` for authentication, `TestTemplates.cs` for the tests project and `ProductionTemplates.cs` for health checks, logging, Docker and CI), so they can be changed without Visual Studio's T4 tooling.

## Files Created

* Model DTO
* Interface and Repository Class
* Interface and Data Service Class
* Model Table Blazor Page Component and Code Behind
* Model Add Edit Blazor Component and Code Behind

## T4 Templates

In order to make any enhancements or changes to the code or user interface, there are 9 T4 Templates for each of the files listed above.

## Please Note

Only tested with:
* Blazor Server (Not Blazor Client)
* SQL Server Database
* .NET 6/7/8
* General datatypes like int, long (bigint), bool (bit), DateTime, string (nvarchar) and decimal.
* Now works in an MVC application that uses Blazor project as well. 
