using System.Data;
using Dapper;

namespace Intranet.Data;

public sealed class GuidStringTypeHandler : SqlMapper.TypeHandler<Guid>
{
    public override Guid Parse(object value) =>
        value switch
        {
            Guid guid => guid,
            string text when Guid.TryParse(text, out var guid) => guid,
            byte[] bytes when bytes.Length == 16 => new Guid(bytes),
            _ => throw new DataException($"Cannot convert database GUID value '{value}' to Guid.")
        };

    public override void SetValue(IDbDataParameter parameter, Guid value)
    {
        if (parameter.GetType().Name == "SqliteParameter")
        {
            parameter.DbType = DbType.String;
            parameter.Value = value.ToString("D");
            return;
        }
        parameter.DbType = DbType.Guid;
        parameter.Value = value;
    }
}
