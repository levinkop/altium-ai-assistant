using System;
using System.Collections.Generic;
using System.Data;
using System.Data.OleDb;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace AI.Assistant
{
    /// <summary>
    /// Component database tools: query .DbLib/.SVNDbLib database libraries via ADO.NET
    /// (OleDb). The connection string is parsed from the library file; table data is
    /// returned as JSON. Useful for part search and BOM enrichment.
    /// </summary>
    public static partial class AltiumHelper
    {
        private static string ParseDbLibConnection(string dblibPath, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(dblibPath)) { error = "dblibPath is required."; return null; }
            if (!File.Exists(dblibPath)) { error = "file not found: " + dblibPath; return null; }

            string text;
            try { text = File.ReadAllText(dblibPath); }
            catch (Exception ex) { error = "could not read library file: " + ex.Message; return null; }

            string conn = null;
            Match m = Regex.Match(text, @"ConnectionString\s*=\s*(.+)", RegexOptions.IgnoreCase);
            if (m.Success) conn = m.Groups[1].Value.Trim().Trim('"');
            if (string.IsNullOrEmpty(conn))
            {
                m = Regex.Match(text, @"(Provider\s*=[^\r\n""']+)", RegexOptions.IgnoreCase);
                if (m.Success) conn = m.Groups[1].Value.Trim();
            }
            if (string.IsNullOrEmpty(conn))
            {
                error = "no connection string found in " + Path.GetFileName(dblibPath) + ".";
                return null;
            }

            // Resolve relative data source paths against the library folder.
            string libDir = Path.GetDirectoryName(dblibPath) ?? "";
            conn = Regex.Replace(conn, @"(Data Source=)([^;]+)", mm =>
            {
                string p = mm.Groups[2].Value.Trim().Trim('"');
                if (!Path.IsPathRooted(p))
                    p = Path.GetFullPath(Path.Combine(libDir, p));
                return mm.Groups[1].Value + p;
            }, RegexOptions.IgnoreCase);
            return conn;
        }

        private static readonly Regex WhereInjection = new Regex(
            @"(--)|(/\*)|(\*/)|(;)|(\b(SELECT|INSERT|UPDATE|DELETE|DROP|ALTER|CREATE|EXEC|EXECUTE|UNION|JOIN|TRUNCATE|GRANT|REVOKE|INTO|FROM|MERGE|REPLACE|LOAD|OUTFILE|INFILE)\b)",
            RegexOptions.IgnoreCase);

        private static readonly Regex WhereChars = new Regex(
            @"^[0-9a-zA-Z_@#\s\[\]'<>=!(),.&|%+\-*/]*$");

        /// <summary>
        /// Validates a user-supplied SQL WHERE fragment before it is concatenated into a
        /// query. Rejects statement separators, comments, DML/DDL keywords and any
        /// character outside a safe comparison/Boolean grammar so a client (or the LLM)
        /// cannot inject UPDATE/DELETE/DROP or read other tables. Returns null when invalid.
        /// </summary>
        private static string SanitizeWhere(string where)
        {
            if (string.IsNullOrWhiteSpace(where)) return where;
            if (WhereInjection.IsMatch(where)) return null;
            if (!WhereChars.IsMatch(where)) return null;
            return where;
        }

        private static string WhereGuard(string where)
        {
            if (SanitizeWhere(where) == null)
                return "Error: where clause contains unsupported keywords or characters. " +
                    "Use only simple comparisons (column '=' , '<>', LIKE, IN, BETWEEN, AND/OR/NOT) " +
                    "with string/number literals; SQL statements and comments are not allowed.";
            return null;
        }

        private static OleDbConnection OpenDb(string dblibPath, out string error)
        {
            string conn = ParseDbLibConnection(dblibPath, out error);
            if (conn == null) return null;
            try
            {
                var c = new OleDbConnection(conn);
                c.Open();
                return c;
            }
            catch (Exception ex)
            {
                error = "database open failed: " + ex.Message +
                    " (a 64-bit Altium needs a 64-bit OleDb provider, e.g. Microsoft ACE for .mdb/.xlsx).";
                return null;
            }
        }

        /// <summary>Lists tables/views of a .DbLib/.SVNDbLib database library.</summary>
        public static string CmpDbTables(string dblibPath)
        {
            using (OleDbConnection c = OpenDb(dblibPath, out string err))
            {
                if (c == null) return "Error: " + err;
                try
                {
                    DataTable t = c.GetOleDbSchemaTable(OleDbSchemaGuid.Tables, null);
                    var names = new List<string>();
                    foreach (DataRow r in t.Rows)
                    {
                        string type = r["TABLE_TYPE"]?.ToString() ?? "";
                        if (type == "TABLE" || type == "VIEW")
                            names.Add(r["TABLE_NAME"]?.ToString() ?? "");
                    }
                    return "Tables (" + names.Count + "): " + string.Join(", ", names);
                }
                catch (Exception ex)
                {
                    return "Error: " + ex.Message;
                }
            }
        }

        /// <summary>
        /// Runs a SELECT against a database library table. table: table name;
        /// where: optional SQL WHERE fragment (e.g. "Value LIKE '10k%'"); maxRows caps output.
        /// Returns rows as JSON.
        /// </summary>
        public static string CmpDbQuery(string dblibPath, string table, string where = null, int maxRows = 50)
        {
            if (string.IsNullOrWhiteSpace(table)) return "Error: table is required.";
            if (maxRows <= 0) maxRows = 50;
            if (maxRows > 500) maxRows = 500;

            using (OleDbConnection c = OpenDb(dblibPath, out string err))
            {
                if (c == null) return "Error: " + err;
                try
                {
                    if (!string.IsNullOrWhiteSpace(where))
                    {
                        string guard = WhereGuard(where);
                        if (guard != null) return guard;
                    }
                    string sql = "SELECT * FROM [" + table.Replace("]", "]]") + "]"
                        + (string.IsNullOrWhiteSpace(where) ? "" : " WHERE " + where);
                    using (var cmd = new OleDbCommand(sql, c))
                    using (var reader = cmd.ExecuteReader())
                    {
                        var rows = new List<Dictionary<string, object>>();
                        int colCount = reader.FieldCount;
                        while (reader.Read() && rows.Count < maxRows)
                        {
                            var row = new Dictionary<string, object>();
                            for (int i = 0; i < colCount && i < 40; i++)
                            {
                                object v = reader.GetValue(i);
                                row[reader.GetName(i)] = v == DBNull.Value ? null : v.ToString();
                            }
                            rows.Add(row);
                        }
                        return DesignJson.ToJson(new Dictionary<string, object>
                        {
                            ["table"] = table,
                            ["count"] = rows.Count,
                            ["rows"] = rows
                        });
                    }
                }
                catch (Exception ex)
                {
                    return "Error: " + ex.Message;
                }
            }
        }

        /// <summary>
        /// Inserts a row into a database library table. valuesJson: {"Column":"value",...}.
        /// </summary>
        public static string CmpDbAdd(string dblibPath, string table, string valuesJson)
        {
            if (string.IsNullOrWhiteSpace(table)) return "Error: table is required.";
            Dictionary<string, object> values;
            try { values = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, object>>(valuesJson ?? "{}"); }
            catch (Exception ex) { return "Error: valuesJson parse failed: " + ex.Message; }
            if (values == null || values.Count == 0) return "Error: valuesJson is empty.";

            using (OleDbConnection c = OpenDb(dblibPath, out string err))
            {
                if (c == null) return "Error: " + err;
                try
                {
                    var cols = new List<string>();
                    var marks = new List<string>();
                    using (var cmd = new OleDbCommand())
                    {
                        cmd.Connection = c;
                        int i = 0;
                        foreach (var kvp in values)
                        {
                            cols.Add("[" + kvp.Key.Replace("]", "]]") + "]");
                            marks.Add("?");
                            cmd.Parameters.AddWithValue("@p" + i++, kvp.Value?.ToString() ?? "");
                        }
                        cmd.CommandText = "INSERT INTO [" + table.Replace("]", "]]") + "] (" + string.Join(",", cols) + ") VALUES (" + string.Join(",", marks) + ")";
                        int affected = cmd.ExecuteNonQuery();
                        return "Inserted " + affected + " row(s) into " + table + ".";
                    }
                }
                catch (Exception ex)
                {
                    return "Error: " + ex.Message;
                }
            }
        }

        /// <summary>Column schema of a component database table: name + data type.</summary>
        public static string CmpDbSchema(string dblibPath, string table)
        {
            if (string.IsNullOrWhiteSpace(table)) return "Error: table is required.";
            using (OleDbConnection c = OpenDb(dblibPath, out string err))
            {
                if (c == null) return "Error: " + err;
                try
                {
                    using (var cmd = new OleDbCommand("SELECT * FROM [" + table.Replace("]", "]]") + "] WHERE 1=0", c))
                    using (var reader = cmd.ExecuteReader())
                    using (DataTable schema = reader.GetSchemaTable())
                    {
                        var cols = new List<Dictionary<string, object>>();
                        foreach (DataRow r in schema.Rows)
                        {
                            string name = r["ColumnName"]?.ToString() ?? "";
                            string type = "";
                            if (r["DataType"] is Type dt) type = dt.Name;
                            if (r["ProviderType"] != null && r["ProviderType"] != DBNull.Value)
                                type = r["ProviderType"].ToString();
                            cols.Add(new Dictionary<string, object> { ["Name"] = name, ["Type"] = type });
                        }
                        return DesignJson.ToJson(new Dictionary<string, object>
                        {
                            ["table"] = table,
                            ["column_count"] = cols.Count,
                            ["columns"] = cols
                        });
                    }
                }
                catch (Exception ex)
                {
                    return "Error: " + ex.Message;
                }
            }
        }

        /// <summary>
        /// Updates rows of a component database table. setJson: {"Column":"newValue",...};
        /// where: SQL WHERE fragment selecting the rows to update (required). Returns the
        /// affected row count. dry_run=true reports the would-be count without changing data.
        /// </summary>
        public static string CmpDbUpdate(string dblibPath, string table, string setJson, string where, bool dry_run = false)
        {
            if (string.IsNullOrWhiteSpace(table)) return "Error: table is required.";
            if (string.IsNullOrWhiteSpace(where)) return "Error: where is required (refuse to update the whole table).";
            string guard = WhereGuard(where);
            if (guard != null) return guard;
            Dictionary<string, object> values;
            try { values = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, object>>(setJson ?? "{}"); }
            catch (Exception ex) { return "Error: setJson parse failed: " + ex.Message; }
            if (values == null || values.Count == 0) return "Error: setJson is empty.";

            using (OleDbConnection c = OpenDb(dblibPath, out string err))
            {
                if (c == null) return "Error: " + err;
                try
                {
                    if (dry_run)
                    {
                        using (var cmd = new OleDbCommand("SELECT COUNT(*) FROM [" + table.Replace("]", "]]") + "] WHERE " + where, c))
                            return "Dry run: " + cmd.ExecuteScalar() + " row(s) would be updated in " + table + ".";
                    }

                    var sets = new List<string>();
                    using (var cmd = new OleDbCommand())
                    {
                        cmd.Connection = c;
                        int i = 0;
                        foreach (var kvp in values)
                        {
                            sets.Add("[" + kvp.Key.Replace("]", "]]") + "]=?");
                            cmd.Parameters.AddWithValue("@p" + i++, kvp.Value?.ToString() ?? "");
                        }
                        cmd.CommandText = "UPDATE [" + table.Replace("]", "]]") + "] SET " + string.Join(",", sets) + " WHERE " + where;
                        int affected = cmd.ExecuteNonQuery();
                        return "Updated " + affected + " row(s) in " + table + ".";
                    }
                }
                catch (Exception ex)
                {
                    return "Error: " + ex.Message;
                }
            }
        }

        /// <summary>
        /// Deletes rows from a component database table. where: SQL WHERE fragment
        /// (required — the whole table is never deleted). dry_run=true reports the row
        /// count without deleting.
        /// </summary>
        public static string CmpDbDelete(string dblibPath, string table, string where, bool dry_run = false)
        {
            if (string.IsNullOrWhiteSpace(table)) return "Error: table is required.";
            if (string.IsNullOrWhiteSpace(where)) return "Error: where is required (refuse to delete the whole table).";
            string guard = WhereGuard(where);
            if (guard != null) return guard;

            using (OleDbConnection c = OpenDb(dblibPath, out string err))
            {
                if (c == null) return "Error: " + err;
                try
                {
                    if (dry_run)
                    {
                        using (var cmd = new OleDbCommand("SELECT COUNT(*) FROM [" + table.Replace("]", "]]") + "] WHERE " + where, c))
                            return "Dry run: " + cmd.ExecuteScalar() + " row(s) would be deleted from " + table + ".";
                    }
                    using (var cmd = new OleDbCommand("DELETE FROM [" + table.Replace("]", "]]") + "] WHERE " + where, c))
                    {
                        int affected = cmd.ExecuteNonQuery();
                        return "Deleted " + affected + " row(s) from " + table + ".";
                    }
                }
                catch (Exception ex)
                {
                    return "Error: " + ex.Message;
                }
            }
        }
    }
}
