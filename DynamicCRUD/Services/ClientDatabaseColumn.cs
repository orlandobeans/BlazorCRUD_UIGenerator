namespace DynamicCRUD.Services
{
    public class ClientDatabaseColumn
    {
        public string? ColumnName { get; set; }
        /// <summary>The column name exactly as it is in the database (ColumnName may be adjusted to avoid clashes).</summary>
        public string? OriginalColumnName { get; set; }
        public string? PropertyName { get; set; }
        public string? DataType { get; set; }
        public int ColumnSize { get; set; }
        public short? NumericPrecision { get; set; }
        public short? NumericScale { get; set; }
        public bool Required { get; set; } = false;
        public bool IsAutoIncrement { get; set; } = false;
        public bool IsIdentity { get; set; } = false;
        public bool IsKey { get; set; } = false;
        /// <summary>True for computed or other columns SQL Server will not let you write to.</summary>
        public bool IsReadOnly { get; set; } = false;
        public bool Filter { get; set; } = false;
        public bool PrimaryKeyOverride { get; set; }
        public bool Sort { get; set; } = false;
        public string? Label { get; set; }
        public bool ForeignKey { get; set; }= false;
        /// <summary>For a foreign key in the database: the table it refers to, as "schema.table".</summary>
        public string? ReferencedTable { get; set; }
        /// <summary>
        /// For a column in a foreign key of several columns: the constraint's name. Null for single-column foreign keys
        /// (which get dropdowns) and other columns.
        /// </summary>
        public string? CompositeForeignKey { get; set; }
        /// <summary>
        /// For a column in a foreign key of several columns: true when that key refers to the whole primary key of
        /// <see cref="ReferencedTable"/>, so the referenced record's page can link to this table's records.
        /// </summary>
        public bool CompositeForeignKeyIsPrimaryKey { get; set; }
        /// <summary>For a column in a foreign key of several columns: where the column it refers to comes in that table (0 = first).</summary>
        public int CompositeForeignKeyPosition { get; set; }
        /// <summary>The column's default in the database, e.g. "(getdate())"; null when it has none.</summary>
        public string? DefaultValue { get; set; }
        /// <summary>
        /// Whether the database's date defaults mostly use local time (getdate()) rather than UTC (getutcdate()); null
        /// when it has none. The same for every column of a table: it decides audit times when the table has no default.
        /// </summary>
        public bool? DatabaseUsesLocalTime { get; set; }
    }
}
