namespace DynamicCRUD.CleanArchitecture;

/// <summary>Maps SQL Server column types to C# types and EF Core column settings.</summary>
public static class SqlTypeMapper
{
    public static string? ToClrType(string? sqlType) => sqlType?.ToLowerInvariant() switch
    {
        "int" => "int",
        "bigint" => "long",
        "smallint" => "short",
        "tinyint" => "byte",
        "bit" => "bool",
        "decimal" or "numeric" or "money" or "smallmoney" => "decimal",
        "float" => "double",
        "real" => "float",
        "date" or "datetime" or "datetime2" or "smalldatetime" => "DateTime",
        "datetimeoffset" => "DateTimeOffset",
        "time" => "TimeSpan",
        "uniqueidentifier" => "Guid",
        "char" or "nchar" or "varchar" or "nvarchar" or "text" or "ntext" or "xml" => "string",
        "binary" or "varbinary" or "image" or "timestamp" or "rowversion" => "byte[]",
        _ => null,
    };

    public static bool IsSupportedKeyType(string clrType) =>
        clrType is "int" or "long" or "short" or "Guid" or "string";

    /// <summary>
    /// Max length for character and binary columns; null for MAX columns and other types.
    /// SQL Server reports MAX columns with a size of int.MaxValue (or 1073741823 for ntext).
    /// </summary>
    public static int? GetMaxLength(string? sqlType, int columnSize)
    {
        var type = sqlType?.ToLowerInvariant();
        var hasLength = type is "char" or "nchar" or "varchar" or "nvarchar" or "binary" or "varbinary";
        return hasLength && columnSize > 0 && columnSize < 1_000_000 ? columnSize : null;
    }

    /// <summary>
    /// Explicit column type for EF Core when its default mapping for the C# type differs from the database
    /// (for example DateTime defaults to datetime2, string defaults to nvarchar). Null when the default is right.
    /// </summary>
    public static string? GetColumnType(PropertyDefinition property)
    {
        var length = property.MaxLength?.ToString() ?? "max";
        return property.SqlType switch
        {
            "datetime" or "smalldatetime" or "date" or "money" or "smallmoney" or "text" or "ntext" or "xml" or "image" => property.SqlType,
            "varchar" => $"varchar({length})",
            "char" => $"char({length})",
            "nchar" => $"nchar({length})",
            "binary" => $"binary({length})",
            _ => null,
        };
    }
}
