using System.Data;
using Dapper;

namespace Yasda.Shared.Infrastructure;

// PostgreSQL `text[]` columns (an article's tags) arrive as a string[]; this tells Dapper so it can fill a record's string[].
public sealed class StringArrayTypeHandler : SqlMapper.TypeHandler<string[]>
{
    public override void SetValue(IDbDataParameter parameter, string[]? value)
    {
        parameter.Value = value;
    }

    public override string[] Parse(object value)
    {
        return (string[])value;
    }
}
