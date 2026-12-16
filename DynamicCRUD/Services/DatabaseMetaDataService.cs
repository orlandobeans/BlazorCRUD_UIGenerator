using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using Microsoft.Data.SqlClient;

namespace DynamicCRUD.Services
{
    public class DatabaseMetaDataService
    {
        public IEnumerable<ClientDatabaseTable> GetDatabaseList(string conString)
        {
            List<ClientDatabaseTable> list = new List<ClientDatabaseTable>();
            using (SqlConnection con = new SqlConnection(conString))
            {
                con.Open();
                using (SqlCommand cmd = new SqlCommand("SELECT name from sys.databases", con))
                { //List<string> tables = new List<string>();  
                    DataTable dt = con.GetSchema("Tables");
                    foreach (DataRow row in dt.Rows)
                    {
                        string tablename = (string)row[1] + "." + (string)row[2];
                        ClientDatabaseTable database = new ClientDatabaseTable();
                        database.Tablename = tablename;
                        list.Add(database);
                    }
                }
            }
            return list.OrderBy(o => o.Tablename).ToList();
        }
        public IEnumerable<ClientDatabaseColumn> GetColumnNames(string conStr, string tableName, string schemaName, string modelName)
        {
            var columns = new List<ClientDatabaseColumn>();
            using (var sqlCon = new SqlConnection(conStr))
            {
                sqlCon.Open();
                var sqlCmd = sqlCon.CreateCommand();
                tableName = IncludeSquareBrackets(tableName, schemaName);
                sqlCmd.CommandText = $"SET FMTONLY ON; select * from {tableName}; SET FMTONLY OFF"; // No data wanted, only schema  
                sqlCmd.CommandType = CommandType.Text;
                var sqlDR = sqlCmd.ExecuteReader(CommandBehavior.KeyInfo);
                var dataTable = sqlDR.GetSchemaTable();
                foreach (DataRow row in dataTable.Rows)
                {
                    ClientDatabaseColumn column = new ClientDatabaseColumn();
                    column.ColumnName = row.Field<string>("ColumnName");
                    column.OriginalColumnName = column.ColumnName;
                    column.NumericPrecision = row["NumericPrecision"] is DBNull ? null : Convert.ToInt16(row["NumericPrecision"]);
                    column.NumericScale = row["NumericScale"] is DBNull ? null : Convert.ToInt16(row["NumericScale"]);
                    column.IsReadOnly = row["IsReadOnly"] is bool readOnly && readOnly;
                    if (column.ColumnName == modelName)
                    {
                        column.ColumnName = column.ColumnName + "Name";
                    }
                    column.ColumnSize = row.Field<int>("ColumnSize");
                    //var type = (SqlDbType)(int)row["ProviderType"];
                    column.DataType = row.Field<string>("DataTypeName");
                    column.Required = !row.Field<bool>("AllowDBNull");
                    column.IsAutoIncrement = row.Field<bool>("IsAutoIncrement");
                    column.IsIdentity = row.Field<bool>("IsIdentity");
                    column.IsKey = row.Field<bool?>("IsKey") ?? false;
                    column.Label = StringHelperService.AddSpacesToSentence(column.ColumnName ?? "");
                    column.PropertyName = StringHelperService.RemoveUnsupportedCharacters(column.ColumnName ?? "").Replace("ID", "Id");
                    if (column.DataType == "nvarchar" || column.DataType == "varchar" || column.DataType == "ntext" || column.DataType == "text" || column.DataType == "char" || column.DataType == "nchar")
                    {
                        column.Filter = true;
                    }
                    if (column.DataType == "datetime" || column.DataType == "date" || column.DataType == "datetime2" || column.DataType == "smalldatetime" || column.DataType == "time" || column.DataType == "datetimeoffset")
                    {
                        column.Sort = true;
                    }
                    columns.Add(column);
                }
                sqlDR.Close();

                // Foreign keys: tick ForeignKey and remember the table each one refers to. A column in both a single-column
                // and a multi-column foreign key keeps the single-column one, which gets a dropdown.
                var references = GetForeignKeyReferences(sqlCon, tableName, schemaName);
                foreach (var column in columns)
                {
                    if (column.OriginalColumnName is { } name && references.TryGetValue(name, out var reference))
                    {
                        column.ForeignKey = true;
                        column.ReferencedTable = reference.Table;
                        column.CompositeForeignKey = reference.CompositeName;
                        column.CompositeForeignKeyIsPrimaryKey = reference.ToPrimaryKey;
                        column.CompositeForeignKeyPosition = reference.Position;
                    }
                }

                // Defaults tell the generator whether a table records local time (getdate()) or UTC (getutcdate()).
                var defaults = GetColumnDefaults(sqlCon, tableName, schemaName);
                var databaseUsesLocalTime = DatabaseUsesLocalTime(sqlCon);
                foreach (var column in columns)
                {
                    if (column.OriginalColumnName is { } name && defaults.TryGetValue(name, out var definition))
                    {
                        column.DefaultValue = definition;
                    }
                    column.DatabaseUsesLocalTime = databaseUsesLocalTime;
                }
            }
            //https://docs.microsoft.com/en-us/dotnet/api/microsoft.data.sqlclient.sqldatareader.getschematable?f1url=%3FappId%3DDev16IDEF1%26l%3DEN-US%26k%3Dk(Microsoft.Data.SqlClient.SqlDataReader.GetSchemaTable);k(DevLang-csharp)%26rd%3Dtrue&view=sqlclient-dotnet-standard-4.1
            return columns; //.OrderBy(o => o.ColumnName).ToList();
        }
        /// <summary>
        /// Column name → the foreign key it belongs to: the "schema.table" it refers to and, for a key of several columns,
        /// the constraint's name and whether it refers to that table's whole primary key. Single-column keys come first, so
        /// they win for a column in both kinds. <paramref name="tableName"/> is the bracketed name from IncludeSquareBrackets.
        /// </summary>
        static Dictionary<string, (string Table, string? CompositeName, bool ToPrimaryKey, int Position)> GetForeignKeyReferences(
            SqlConnection connection, string tableName, string schemaName)
        {
            var references = new Dictionary<string, (string, string?, bool, int)>(StringComparer.OrdinalIgnoreCase);
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT pc.name, OBJECT_SCHEMA_NAME(fk.referenced_object_id), OBJECT_NAME(fk.referenced_object_id), fk.name,
                       k.ColumnCount,
                       CASE WHEN k.ColumnCount = (SELECT COUNT(*) FROM sys.indexes i
                                                  JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
                                                  WHERE i.object_id = fk.referenced_object_id AND i.is_primary_key = 1)
                             AND k.ColumnCount = (SELECT COUNT(*) FROM sys.foreign_key_columns x
                                                  JOIN sys.indexes i ON i.object_id = x.referenced_object_id AND i.is_primary_key = 1
                                                  JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
                                                       AND ic.column_id = x.referenced_column_id
                                                  WHERE x.constraint_object_id = fk.object_id)
                            THEN 1 ELSE 0 END,
                       -- Where the referenced column comes among this key's referenced columns, in table order.
                       (SELECT COUNT(*) FROM sys.foreign_key_columns y
                        WHERE y.constraint_object_id = fk.object_id AND y.referenced_column_id < fkc.referenced_column_id)
                FROM sys.foreign_keys fk
                CROSS APPLY (SELECT COUNT(*) AS ColumnCount FROM sys.foreign_key_columns x WHERE x.constraint_object_id = fk.object_id) k
                JOIN sys.foreign_key_columns fkc ON fkc.constraint_object_id = fk.object_id
                JOIN sys.columns pc ON pc.object_id = fkc.parent_object_id AND pc.column_id = fkc.parent_column_id
                WHERE fk.parent_object_id = OBJECT_ID(@table)
                ORDER BY k.ColumnCount, fk.name
                """;
            var qualified = tableName.Contains('.') ? tableName : $"{schemaName}.{tableName}";
            command.Parameters.AddWithValue("@table", qualified);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var composite = reader.GetInt32(4) > 1;
                references.TryAdd(reader.GetString(0), (
                    $"{reader.GetString(1)}.{reader.GetString(2)}",
                    composite ? reader.GetString(3) : null,
                    composite && reader.GetInt32(5) == 1,
                    reader.GetInt32(6)));
            }
            return references;
        }

        /// <summary>Column name → its default constraint's definition, e.g. "(getdate())".</summary>
        static Dictionary<string, string> GetColumnDefaults(SqlConnection connection, string tableName, string schemaName)
        {
            var defaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT c.name, dc.definition
                FROM sys.default_constraints dc
                JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
                WHERE dc.parent_object_id = OBJECT_ID(@table)
                """;
            var qualified = tableName.Contains('.') ? tableName : $"{schemaName}.{tableName}";
            command.Parameters.AddWithValue("@table", qualified);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                defaults.TryAdd(reader.GetString(0), reader.GetString(1));
            }
            return defaults;
        }

        /// <summary>
        /// True when most date defaults in the database are local time (getdate(), sysdatetime()), false when most are
        /// UTC (getutcdate(), sysutcdatetime()), null when there are none.
        /// </summary>
        static bool? DatabaseUsesLocalTime(SqlConnection connection)
        {
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT
                    SUM(CASE WHEN definition LIKE '%utc%' THEN 0
                             WHEN definition LIKE '%getdate()%' OR definition LIKE '%sysdatetime()%'
                               OR definition LIKE '%current_timestamp%' THEN 1 ELSE 0 END),
                    SUM(CASE WHEN definition LIKE '%getutcdate()%' OR definition LIKE '%sysutcdatetime()%' THEN 1 ELSE 0 END)
                FROM sys.default_constraints
                """;
            using var reader = command.ExecuteReader();
            if (!reader.Read() || reader.IsDBNull(0)) return null;
            int local = reader.GetInt32(0), utc = reader.GetInt32(1);
            return local == 0 && utc == 0 ? null : local > utc;
        }

        public DataTable GetData(string conStr, string tableName, int maxRows, string modelName, string? searchTerm = null, string schemaName = "dbo")
        {
            using (var sqlCon = new SqlConnection(conStr))
            {
                sqlCon.Open();
                var sqlCmd = sqlCon.CreateCommand();
                var cols = GetColumnNames(conStr, tableName, schemaName,modelName);
                tableName = IncludeSquareBrackets(tableName, schemaName);
                string sqlText = BuildSqlQuery(tableName, maxRows, searchTerm, cols);
                sqlCmd.CommandText = sqlText;
                sqlCmd.CommandType = CommandType.Text;
                var sqlDR = sqlCmd.ExecuteReader(CommandBehavior.SingleResult);
                var dataTable = new DataTable();
                dataTable.Load(sqlDR);
                return dataTable;
            }
        }

        private static string BuildSqlQuery(string tableName, int maxRows, string? searchTerm, IEnumerable<ClientDatabaseColumn> cols)
        {
            var sqlText = $"select top {maxRows} <<fieldNames>> from {tableName}";
            var fieldNames = "";
            var counter = 0;
            foreach (var col in cols)
            {
                counter++;
                if (counter > 1)
                {
                    fieldNames = $"{fieldNames}, [{col.ColumnName}] ";
                }
                else
                {
                    fieldNames = $" [{col.ColumnName}] ";
                }
            }
            if (searchTerm != null)
            {
                sqlText = $"{sqlText} where (";
                counter = 0; var orOperator = "";
                foreach (var col in cols.Where(w => w.DataType == "nvarchar"))
                {
                    counter++;
                    if (counter > 1)
                    {
                        orOperator = " OR ";
                    }
                    var temp = $"{orOperator} UPPER({tableName}.[{col.ColumnName}]) Like '%{searchTerm.ToUpper()}%'";
                    sqlText = $"{sqlText} {temp} ";
                }
                sqlText = $"{sqlText}  );";
            }
            sqlText = sqlText.Replace("<<fieldNames>>", fieldNames);

            return sqlText;
        }

        private static string IncludeSquareBrackets(string tableName, string schemaName)
        {
            if (tableName.ToLower().StartsWith($"{schemaName.ToLower()}."))
            {
                tableName = tableName.Replace($"{schemaName}.", "");
                tableName = $"{schemaName}.[{tableName}]";
            }

            return tableName;
        }

        public void ExecuteCommand(string Command)
        {
            ProcessStartInfo ProcessInfo;
            ProcessInfo = new ProcessStartInfo("cmd.exe", "/K " + Command);
            ProcessInfo.CreateNoWindow = true;
            ProcessInfo.UseShellExecute = true;
            ProcessInfo.WorkingDirectory = Environment.CurrentDirectory;
            if (ProcessInfo != null)
            {
                Process.Start(ProcessInfo);
            }
        }
    }
}
