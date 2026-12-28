using Intranet.Domain.Enums;

namespace Intranet.Data;

// These stores bind serialized JSON and normalized GUIDs as strings.
internal readonly struct IdentitySql(DatabaseProvider provider)
{
    public string Groups => provider switch { DatabaseProvider.MySql => "`Groups`", DatabaseProvider.SqlServer => "[Groups]", _ => "Groups" };
    public string Id => provider == DatabaseProvider.Postgres ? "CAST(@Id AS uuid)" : "@Id";
    public string Payload => provider == DatabaseProvider.Postgres ? "CAST(@PayloadJson AS jsonb)" : "@PayloadJson";
    public string Values => $"({Id}, {Payload}, @CreatedUtc)";
}
internal static class JsonParameter
{
    public static string Sql(System.Data.Common.DbConnection db, string parameter) =>
        db.GetType().Name == "NpgsqlConnection" ? $"CAST({parameter} AS jsonb)" : parameter;
}
