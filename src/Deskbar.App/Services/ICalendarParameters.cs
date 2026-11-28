using System.Text;

namespace Deskbar.Services;

internal static class ICalendarParameters
{
    public static IEnumerable<(string Name, string Value, bool Multiple)> Read(string? parameters)
    {
        if (parameters is null)
        {
            yield break;
        }

        ICalendarEventPreflight.ValidateParameters(parameters);
        var index = 0;
        while (index < parameters.Length)
        {
            var nameStart = ++index;
            var equals = parameters.IndexOf('=', nameStart);
            var name = parameters[nameStart..equals];
            index = equals + 1;
            var valueStart = index;
            var quoted = index < parameters.Length && parameters[index] == '"';
            if (quoted)
            {
                index = parameters.IndexOf('"', index + 1) + 1;
            }
            else
            {
                while (index < parameters.Length && parameters[index] is not ';' and not ',')
                {
                    index++;
                }
            }

            var value = parameters[valueStart..index];
            var multipleValues = index < parameters.Length && parameters[index] == ',';
            while (index < parameters.Length && parameters[index] != ';')
            {
                if (parameters[index] == '"')
                {
                    index = parameters.IndexOf('"', index + 1) + 1;
                }
                else
                {
                    index++;
                }
            }

            yield return (name, Decode(value, quoted), multipleValues);
        }
    }

    private static string Decode(string value, bool quoted)
    {
        var text = quoted ? value[1..^1] : value;
        var result = new StringBuilder(text.Length);
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] == '^' && index + 1 < text.Length)
            {
                var decoded = text[index + 1] switch
                {
                    '^' => '^',
                    '\'' => '"',
                    'n' or 'N' => '\n',
                    _ => '\0'
                };
                if (decoded != '\0')
                {
                    result.Append(decoded);
                    index++;
                    continue;
                }
            }
            result.Append(text[index]);
        }
        return result.ToString();
    }
}
