using DynamicCRUD.Services;

namespace DynamicCRUD.CleanArchitecture;

/// <summary>Everything the Clean Architecture templates need to know about one table.</summary>
public sealed class EntityDefinition
{
    public required string Name { get; init; }
    public required string PluralName { get; init; }
    public required string Schema { get; init; }
    public required string TableName { get; init; }
    public required PropertyDefinition Key { get; init; }
    public required IReadOnlyList<PropertyDefinition> Properties { get; init; }

    public string CamelName => char.ToLowerInvariant(Name[0]) + Name[1..];
    public string RouteSegment => PluralName.ToLowerInvariant();

    /// <summary>Properties a client may set on create: everything the database does not generate, plus the key when it is not generated.</summary>
    public IEnumerable<PropertyDefinition> CreateProperties =>
        Properties.Where(p => p.IsKey ? !p.IsDatabaseGenerated : p.IsWritable);

    /// <summary>Properties a client may change on update (never the key).</summary>
    public IEnumerable<PropertyDefinition> UpdateProperties => Properties.Where(p => !p.IsKey && p.IsWritable);

    public IEnumerable<PropertyDefinition> SearchProperties => Properties.Where(p => p.Searchable && p.IsString);
    public IEnumerable<PropertyDefinition> SortProperties => Properties.Where(p => p.Sortable && !p.IsKey && p.ClrType != "byte[]");
    public IEnumerable<PropertyDefinition> ForeignKeyFilters => Properties.Where(p => p.IsForeignKey && !p.IsKey);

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
            var text = Properties.Where(p => p.IsString && !p.IsKey).ToList();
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
        if (keyColumns.Count > 1)
        {
            error = "Composite primary keys are not supported. Tick PK Override on a single column.";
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
            });
        }

        var key = properties.Single(p => p.IsKey);
        if (!SqlTypeMapper.IsSupportedKeyType(key.ClrType))
        {
            error = $"Primary key '{key.Name}' is {key.SqlType}. Supported key types are int, bigint, smallint, uniqueidentifier and character types.";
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
            Key = key,
            Properties = properties,
        };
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

    public bool IsString => ClrType == "string";
    public bool IsReferenceType => ClrType is "string" or "byte[]";
    public bool IsRowVersion => SqlType is "timestamp" or "rowversion";
    public bool IsWritable => !IsDatabaseGenerated && !IsReadOnly && !IsRowVersion;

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
