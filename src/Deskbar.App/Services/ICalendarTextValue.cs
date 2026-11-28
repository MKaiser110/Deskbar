using System.Text;

namespace Deskbar.Services;

internal static class ICalendarTextValue
{
    public static string Parse(ICalendarSourceProperty property)
    {
        ArgumentNullException.ThrowIfNull(property);
        if (!property.Name.Equals("UID", StringComparison.OrdinalIgnoreCase) &&
            !property.Name.Equals("SUMMARY", StringComparison.OrdinalIgnoreCase) &&
            !property.Name.Equals("LOCATION", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("This iCalendar property is not a supported single text value.");
        }

        string? valueType = null;
        foreach (var (name, value, multipleValues) in ICalendarParameters.Read(property.Parameters))
        {
            if (name.Equals("VALUE", StringComparison.OrdinalIgnoreCase))
            {
                if (valueType is not null || multipleValues)
                {
                    throw new InvalidDataException("Invalid or duplicate iCalendar VALUE parameter.");
                }
                valueType = value;
            }
        }
        if (valueType is not null && !valueType.Equals("TEXT", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Unsupported iCalendar text value type.");
        }

        var result = new StringBuilder(property.Value.Length);
        for (var index = 0; index < property.Value.Length; index++)
        {
            var character = property.Value[index];
            if (character == '\\')
            {
                if (++index == property.Value.Length)
                {
                    throw new InvalidDataException("An iCalendar text escape is incomplete.");
                }
                character = property.Value[index] switch
                {
                    '\\' => '\\',
                    ',' => ',',
                    ';' => ';',
                    'n' or 'N' => '\n',
                    _ => throw new InvalidDataException("An iCalendar text escape is invalid.")
                };
            }
            else if (character is ',' or ';' || (character < ' ' && character != '\t') || character == '\u007f')
            {
                throw new InvalidDataException("An iCalendar text value contains an unescaped character.");
            }
            result.Append(character);
        }
        return result.ToString();
    }
}
