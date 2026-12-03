using System.Text.Json;

namespace Apg.Edge.Api;

public static class EnumText
{
    public static string Snake<TEnum>(TEnum v)
        where TEnum : struct, Enum => JsonNamingPolicy.SnakeCaseLower.ConvertName(v.ToString());
}
