using DynamicCRUD.Services;

namespace DynamicCRUD.CleanArchitecture;

/// <summary>Everything the Clean Architecture templates need to know about one table.</summary>
public sealed class EntityDefinition
{
    public required string Name { get; init; }
    public required string PluralName { get; init; }
    public required string Schema { get; init; }
    public required string TableName { get; init; }
    /// <summary>The primary key columns, in table order: one for most tables, several for a composite key.</summary>
    public required IReadOnlyList<PropertyDefinition> Keys { get; init; }

    /// <summary>The single key column. Tables with a composite key have none: use <see cref="Keys"/>.</summary>
    public PropertyDefinition Key => Keys.Count == 1
        ? Keys[0]
        : throw new InvalidOperationException($"{Name} has a composite key ({string.Join(", ", Keys.Select(k => k.Name))}).");

    public bool HasCompositeKey => Keys.Count > 1;

    /// <summary>The type that identifies a record in the API: the key's type, or a {Name}Key record for a composite key.</summary>
    public string KeyTypeName => HasCompositeKey ? $"{Name}Key" : Keys[0].ClrType;

    /// <summary>C# parameters for the key, e.g. "int OrderId, int LineNo".</summary>
    public string KeyParameters => string.Join(", ", Keys.Select(k => $"{k.ClrType} {k.Name}"));

    /// <summary>The key values of <paramref name="source"/>, e.g. "request.OrderId, request.LineNo".</summary>
    public string KeyValues(string source) => string.Join(", ", Keys.Select(k => $"{source}.{k.Name}"));

    /// <summary>A test that <paramref name="entity"/> has the key of <paramref name="source"/>, e.g. "e.OrderId == request.OrderId".</summary>
    public string KeyMatch(string entity, string source) =>
        string.Join(" && ", Keys.Select(k => $"{entity}.{k.Name} == {source}.{k.Name}"));

    /// <summary>C# for the key as shown in messages: the value, or "7/2" for a composite key.</summary>
    public string KeyDescription(string source) => HasCompositeKey
        ? "$\"" + string.Join("/", Keys.Select(k => $"{{{source}.{k.Name}}}")) + "\""
        : $"{source}.{Keys[0].Name}";

    public required IReadOnlyList<PropertyDefinition> Properties { get; init; }

    /// <summary>
    /// Audit times are local time rather than UTC: the table's own time defaults use getdate(), or it has none and most
    /// of the database's do. Keeps new rows consistent with what the database already records.
    /// </summary>
    public bool UsesLocalTime { get; init; }

    public string CamelName => char.ToLowerInvariant(Name[0]) + Name[1..];
    public string RouteSegment => PluralName.ToLowerInvariant();

    /// <summary>Properties a client may set on create: everything the database does not generate, plus the key when it is not generated.</summary>
    public IEnumerable<PropertyDefinition> CreateProperties =>
        Properties.Where(p => p.IsKey ? !p.IsDatabaseGenerated : p.IsWritable);

    /// <summary>Properties a client may change on update (never the key).</summary>
    public IEnumerable<PropertyDefinition> UpdateProperties => Properties.Where(p => !p.IsKey && p.IsWritable);

    public IEnumerable<PropertyDefinition> SearchProperties => PublicProperties.Where(p => p.Searchable && p.IsString);
    public IEnumerable<PropertyDefinition> SortProperties => PublicProperties.Where(p => p.Sortable && !p.IsKey && p.ClrType != "byte[]");
    public IEnumerable<PropertyDefinition> ForeignKeyFilters => Properties.Where(p => p.IsForeignKey && (!p.IsKey || HasCompositeKey));

    /// <summary>What the API sends and the UI shows: every column except secrets.</summary>
    public IEnumerable<PropertyDefinition> PublicProperties => Properties.Where(p => !p.IsSensitive);

    /// <summary>What the API sends for a record: <see cref="PublicProperties"/> without file contents, which have their own endpoints.</summary>
    public IEnumerable<PropertyDefinition> DtoProperties => PublicProperties.Where(p => !p.IsBinaryContent);

    /// <summary>Binary columns (not rowversion, not secret): downloaded and uploaded as files, and sent only as their size.</summary>
    public IEnumerable<PropertyDefinition> BinaryProperties => PublicProperties.Where(p => p.IsBinaryContent);

    /// <summary>Foreign keys of several columns, each with its columns in the order of the columns they refer to.</summary>
    public IReadOnlyList<CompositeForeignKey> CompositeForeignKeys => Properties
        .Where(p => p.CompositeForeignKey is not null && p.ReferencedTable is not null)
        .GroupBy(p => p.CompositeForeignKey!)
        .Select(g => new CompositeForeignKey(g.Key, g.First().ReferencedTable!,
            g.OrderBy(p => p.CompositeForeignKeyPosition).ToList(), g.First().CompositeForeignKeyIsPrimaryKey))
        .ToList();

    /// <summary>Secret columns, kept out of the API (named here so the result can say so).</summary>
    public IEnumerable<PropertyDefinition> SensitiveProperties => Properties.Where(p => p.IsSensitive);

    /// <summary>
    /// The column linking a record to its sign-in account (AspNetUsers.Id), e.g. IdentityId. A table with one is a
    /// user table: other tables' owner dropdowns default to the signed-in user's record, and their "who" columns hold its key.
    /// </summary>
    public PropertyDefinition? IdentityLinkProperty =>
        HasCompositeKey ? null : Properties.FirstOrDefault(p => p.IsString && !p.IsKey && UserTables.IdentityLinkNames.Contains(p.Name, StringComparer.OrdinalIgnoreCase));

    /// <summary>The column filled automatically for this role, if the table has one.</summary>
    public PropertyDefinition? AuditProperty(AuditRole role) => Properties.FirstOrDefault(p => p.Audit == role);

    /// <summary>Deleting sets IsDeleted instead of removing the row, and queries skip deleted rows.</summary>
    public bool IsSoftDelete => AuditProperty(AuditRole.IsDeleted) is not null;

    public bool HasAuditColumns => Properties.Any(p => p.Audit != AuditRole.None);

    /// <summary>
    /// The column that shows whether a record changed after a client read it: a rowversion column, else the ChangedOn
    /// audit column. Updates must send back the value they read, and are refused (409) when it no longer matches.
    /// </summary>
    public PropertyDefinition? ConcurrencyProperty =>
        Properties.FirstOrDefault(p => p.IsRowVersion) ?? AuditProperty(AuditRole.ChangedOn);

    /// <summary>"Who" columns that can't hold the signed-in user (not text), so they are left as they are.</summary>
    public IEnumerable<PropertyDefinition> UnfilledUserColumns => Properties.Where(p => p.IsAuditUser && !p.IsString);

    // Columns that name a record, in order of preference. "Title" comes after the person names on purpose: on a
    // contact it is the job title, not what identifies the contact.
    static readonly string[] DisplayNames =
        ["Name", "FullName", "DisplayName", "Title", "Subject", "Code", "Email", "EmailAddress", "UserName", "Description"];

    /// <summary>
    /// What identifies a record in dropdowns and lists of other tables: FirstName + LastName, else the first column named
    /// like a name (Name, Title, Code, Email...), else the first text column. Empty when the table has no text column;
    /// then the key is shown.
    /// </summary>
    public IReadOnlyList<PropertyDefinition> DisplayProperties
    {
        get
        {
            var text = PublicProperties.Where(p => p.IsString && !p.IsKey).ToList();
            PropertyDefinition? Named(string name) =>
                text.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

            if (Named("FirstName") is { } first && Named("LastName") is { } last) return [first, last];
            foreach (var name in DisplayNames)
            {
                if (Named(name) is { } property) return [property];
            }
            return text.Count > 0 ? [text[0]] : [];
        }
    }

    /// <summary>
    /// Builds a definition from the column grid on the generator page.
    /// Returns null and an error message when the table cannot be generated.
    /// </summary>
    public static EntityDefinition? FromColumns(
        IEnumerable<ClientDatabaseColumn> columns, string modelName, string pluralName, string qualifiedTableName,
        string schema, out string? error)
    {
        error = null;
        var columnList = columns.ToList();
        if (columnList.Count == 0)
        {
            error = "Populate the columns first.";
            return null;
        }

        var keyColumns = columnList.Any(c => c.PrimaryKeyOverride)
            ? columnList.Where(c => c.PrimaryKeyOverride).ToList()
            : columnList.Where(c => c.IsKey).ToList();
        if (keyColumns.Count == 0)
        {
            error = "The table has no primary key. Tick PK Override on the key column.";
            return null;
        }
        var properties = new List<PropertyDefinition>();
        foreach (var column in columnList)
        {
            var clrType = SqlTypeMapper.ToClrType(column.DataType);
            if (clrType is null)
            {
                error = $"Column '{column.ColumnName}' has SQL type '{column.DataType}', which the generator does not support.";
                return null;
            }
            var isKey = keyColumns.Contains(column);
            var propertyName = column.PropertyName ?? StringHelperService.RemoveUnsupportedCharacters(column.ColumnName ?? "");
            if (propertyName == modelName)
            {
                propertyName += "Value"; // a member cannot share its enclosing type's name
            }
            properties.Add(new PropertyDefinition
            {
                Name = propertyName,
                Label = string.IsNullOrWhiteSpace(column.Label) ? StringHelperService.AddSpacesToSentence(propertyName) : column.Label.Trim(),
                ColumnName = column.OriginalColumnName ?? column.ColumnName ?? propertyName,
                SqlType = column.DataType!.ToLowerInvariant(),
                ClrType = clrType,
                IsNullable = !column.Required && !isKey,
                MaxLength = SqlTypeMapper.GetMaxLength(column.DataType, column.ColumnSize),
                Precision = column.NumericPrecision,
                Scale = column.NumericScale,
                IsKey = isKey,
                IsDatabaseGenerated = column.IsIdentity || column.IsAutoIncrement,
                IsReadOnly = column.IsReadOnly && !column.IsIdentity && !column.IsAutoIncrement,
                Searchable = column.Filter,
                Sortable = column.Sort,
                IsForeignKey = column.ForeignKey,
                ReferencedTable = column.ForeignKey ? column.ReferencedTable : null,
                CompositeForeignKey = column.ForeignKey ? column.CompositeForeignKey : null,
                CompositeForeignKeyIsPrimaryKey = column.ForeignKey && column.CompositeForeignKeyIsPrimaryKey,
                CompositeForeignKeyPosition = column.CompositeForeignKeyPosition,
                IsSensitive = SensitiveColumns.Is(propertyName),
            });
        }

        // Audit and soft-delete columns are filled by the API, not typed in. Deleted* only count next to IsDeleted.
        var hasIsDeleted = properties.Any(p => AuditColumns.RoleOf(p) == AuditRole.IsDeleted);
        properties = properties
            .Select(p => AuditColumns.RoleOf(p) is var role && role != AuditRole.None
                         && (hasIsDeleted || role is not (AuditRole.DeletedOn or AuditRole.DeletedBy))
                ? p.WithAudit(role)
                : p)
            .ToList();

        var keys = properties.Where(p => p.IsKey).ToList();
        if (keys.FirstOrDefault(k => !SqlTypeMapper.IsSupportedKeyType(k.ClrType)) is { } unsupported)
        {
            error = $"Primary key column '{unsupported.Name}' is {unsupported.SqlType}. Supported key types are int, bigint, smallint, uniqueidentifier and character types.";
            return null;
        }

        var tableName = qualifiedTableName.StartsWith(schema + ".", StringComparison.OrdinalIgnoreCase)
            ? qualifiedTableName[(schema.Length + 1)..]
            : qualifiedTableName;

        return new EntityDefinition
        {
            Name = modelName,
            PluralName = pluralName,
            Schema = schema,
            TableName = tableName,
            Keys = keys,
            Properties = properties,
            UsesLocalTime = TimeDefaultsAreLocal(columnList),
        };
    }

    static bool TimeDefaultsAreLocal(List<ClientDatabaseColumn> columns)
    {
        var definitions = columns
            .Where(c => c.DefaultValue is not null && SqlTypeMapper.ToClrType(c.DataType) == "DateTime")
            .Select(c => c.DefaultValue!.ToLowerInvariant())
            .ToList();
        if (definitions.Any(d => d.Contains("utc"))) return false;
        if (definitions.Any(d => d.Contains("getdate()") || d.Contains("sysdatetime()") || d.Contains("current_timestamp"))) return true;
        return columns.FirstOrDefault()?.DatabaseUsesLocalTime ?? false;
    }
}

public sealed class PropertyDefinition
{
    public required string Name { get; init; }
    /// <summary>Caption used in the generated UI (from the Label column on the generator page).</summary>
    public string Label { get; init; } = "";
    public required string ColumnName { get; init; }
    public required string SqlType { get; init; }
    /// <summary>C# type without nullability, e.g. "int", "string", "DateTime".</summary>
    public required string ClrType { get; init; }
    public bool IsNullable { get; init; }
    public int? MaxLength { get; init; }
    public short? Precision { get; init; }
    public short? Scale { get; init; }
    public bool IsKey { get; init; }
    public bool IsDatabaseGenerated { get; init; }
    public bool IsReadOnly { get; init; }
    public bool Searchable { get; init; }
    public bool Sortable { get; init; }
    public bool IsForeignKey { get; init; }
    /// <summary>For a foreign key read from the database: the table it refers to, as "schema.table".</summary>
    public string? ReferencedTable { get; init; }

    /// <summary>For a column in a foreign key of several columns: the constraint's name (see <see cref="CompositeForeignKey"/>).</summary>
    public string? CompositeForeignKey { get; init; }

    /// <summary>That foreign key refers to the whole primary key of <see cref="ReferencedTable"/>.</summary>
    public bool CompositeForeignKeyIsPrimaryKey { get; init; }

    /// <summary>Where the column this one refers to comes among that foreign key's referenced columns, in table order.</summary>
    public int CompositeForeignKeyPosition { get; init; }

    /// <summary>Set for audit and soft-delete columns, which the API fills itself.</summary>
    public AuditRole Audit { get; init; }

    /// <summary>Holds a secret (password, key, reset code...): kept in the table but never sent by the API.</summary>
    public bool IsSensitive { get; init; }

    public bool IsString => ClrType == "string";
    public bool IsReferenceType => ClrType is "string" or "byte[]";
    public bool IsRowVersion => SqlType is "timestamp" or "rowversion";

    /// <summary>File-like content (binary or image, not rowversion): it has its own download and upload endpoints.</summary>
    public bool IsBinaryContent => ClrType == "byte[]" && !IsRowVersion;

    /// <summary>The DTO property that holds a binary column's size in bytes, e.g. PhotoSize.</summary>
    public string SizeName => Name + "Size";

    public bool IsWritable => !IsDatabaseGenerated && !IsReadOnly && !IsRowVersion && Audit == AuditRole.None && !IsSensitive && !IsBinaryContent;
    public bool IsAuditUser => Audit is AuditRole.CreatedBy or AuditRole.ChangedBy or AuditRole.DeletedBy;
    public bool IsDeletionColumn => Audit is AuditRole.IsDeleted or AuditRole.DeletedOn or AuditRole.DeletedBy;

    public PropertyDefinition WithAudit(AuditRole role) => new()
    {
        Name = Name, Label = Label, ColumnName = ColumnName, SqlType = SqlType, ClrType = ClrType, IsNullable = IsNullable,
        MaxLength = MaxLength, Precision = Precision, Scale = Scale, IsKey = IsKey, IsDatabaseGenerated = IsDatabaseGenerated,
        IsReadOnly = IsReadOnly, Searchable = Searchable, Sortable = Sortable, IsForeignKey = IsForeignKey,
        ReferencedTable = ReferencedTable, CompositeForeignKey = CompositeForeignKey,
        CompositeForeignKeyIsPrimaryKey = CompositeForeignKeyIsPrimaryKey,
        CompositeForeignKeyPosition = CompositeForeignKeyPosition, IsSensitive = IsSensitive, Audit = role,
    };

    /// <summary>Type as written on a property, e.g. "int?" or "string".</summary>
    public string TypeName => IsNullable ? ClrType + "?" : ClrType;

    /// <summary>Initializer for non-nullable reference types, so the generated code has no nullable warnings.</summary>
    public string Initializer => (IsNullable, ClrType) switch
    {
        (false, "string") => " = string.Empty;",
        (false, "byte[]") => " = [];",
        _ => "",
    };

    public bool NeedsColumnName => !string.Equals(Name, ColumnName, StringComparison.Ordinal);
}

/// <summary>What an audit or soft-delete column records.</summary>
public enum AuditRole { None, CreatedOn, CreatedBy, ChangedOn, ChangedBy, DeletedOn, DeletedBy, IsDeleted }

/// <summary>Recognises audit and soft-delete columns by their usual names and types.</summary>
public static class AuditColumns
{
    static readonly Dictionary<string, AuditRole> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CreatedOn"] = AuditRole.CreatedOn, ["CreatedAt"] = AuditRole.CreatedOn,
        ["CreatedOnUtc"] = AuditRole.CreatedOn, ["CreatedAtUtc"] = AuditRole.CreatedOn, ["CreatedUtc"] = AuditRole.CreatedOn,
        ["CreatedBy"] = AuditRole.CreatedBy,
        ["ChangedOn"] = AuditRole.ChangedOn, ["ChangedAt"] = AuditRole.ChangedOn,
        ["ModifiedOn"] = AuditRole.ChangedOn, ["ModifiedAt"] = AuditRole.ChangedOn, ["ModifiedOnUtc"] = AuditRole.ChangedOn,
        ["UpdatedOn"] = AuditRole.ChangedOn, ["UpdatedAt"] = AuditRole.ChangedOn, ["UpdatedOnUtc"] = AuditRole.ChangedOn,
        ["LastModifiedOn"] = AuditRole.ChangedOn, ["LastModifiedAt"] = AuditRole.ChangedOn,
        ["ChangedBy"] = AuditRole.ChangedBy, ["ModifiedBy"] = AuditRole.ChangedBy, ["UpdatedBy"] = AuditRole.ChangedBy,
        ["LastModifiedBy"] = AuditRole.ChangedBy,
        ["DeletedOn"] = AuditRole.DeletedOn, ["DeletedAt"] = AuditRole.DeletedOn, ["DeletedOnUtc"] = AuditRole.DeletedOn,
        ["DeletedBy"] = AuditRole.DeletedBy,
        ["IsDeleted"] = AuditRole.IsDeleted, ["Deleted"] = AuditRole.IsDeleted,
    };

    /// <summary>
    /// The role of a column, or None. Times must be DateTime/DateTimeOffset and IsDeleted a bit. A "who" column that
    /// isn't text and can't be empty stays a normal input, since the API has nothing to put there.
    /// </summary>
    public static AuditRole RoleOf(PropertyDefinition p)
    {
        if (p.IsKey || p.IsRowVersion || p.IsDatabaseGenerated || p.IsReadOnly || !Names.TryGetValue(p.Name, out var role))
            return AuditRole.None;
        return role switch
        {
            AuditRole.CreatedOn or AuditRole.ChangedOn or AuditRole.DeletedOn
                when p.ClrType is "DateTime" or "DateTimeOffset" => role,
            AuditRole.CreatedBy or AuditRole.ChangedBy or AuditRole.DeletedBy when p.IsString || p.IsNullable => role,
            AuditRole.IsDeleted when p.ClrType == "bool" => role,
            _ => AuditRole.None,
        };
    }
}

/// <summary>Recognises columns that hold secrets, which the API must never send.</summary>
public static class SensitiveColumns
{
    static readonly string[] Exact =
        ["ResetCode", "ActivationCode", "VerificationCode", "ConfirmationCode", "AppKey", "ApiKey", "PrivateKey", "SecretKey",
         "SecurityStamp", "Salt", "PasswordSalt"];

    static readonly string[] Endings = ["Password", "PasswordHash", "Secret", "Token", "ApiKey"];

    public static bool Is(string name) =>
        Exact.Contains(name, StringComparer.OrdinalIgnoreCase)
        || Endings.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Names of the column that links a user record to its sign-in account (AspNetUsers.Id).</summary>
public static class UserTables
{
    public static readonly string[] IdentityLinkNames =
        ["IdentityId", "IdentityUserId", "AspNetUserId", "AspNetUsersId", "ApplicationUserId", "IdentityUserGuid"];

    /// <summary>Foreign keys that name who is responsible for a record; a new record defaults them to the signed-in user.</summary>
    public static bool IsOwnerColumn(string name) =>
        name.StartsWith("Owner", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("AssignedTo", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("SalesRep", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// A foreign key of several columns, e.g. (OrderId, LineNo) → dbo.OrderLine. Its columns are list filters, and when it
/// refers to the whole primary key the referenced record's dialog links to the matching records.
/// </summary>
/// <param name="Name">The constraint's name.</param>
/// <param name="ReferencedTable">"schema.table" it refers to.</param>
/// <param name="Properties">Its columns, in the order of the columns they refer to (so of the referenced table's key).</param>
/// <param name="ReferencesPrimaryKey">It refers to the referenced table's whole primary key.</param>
public sealed record CompositeForeignKey(
    string Name, string ReferencedTable, IReadOnlyList<PropertyDefinition> Properties, bool ReferencesPrimaryKey);
