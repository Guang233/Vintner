using System.Text;

namespace Vintner.Core.Localization;

/// <summary>Replaces named <c>{placeholders}</c> in translated templates.</summary>
public static class TextTemplate
{
    /// <summary>
    /// Formats <paramref name="template"/>; unknown placeholders are kept verbatim so
    /// translation mistakes stay visible instead of throwing.
    /// </summary>
    public static string Format(
        string template,
        IReadOnlyDictionary<string, object?> arguments,
        IFormatProvider formatProvider)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(arguments);

        var builder = new StringBuilder(template.Length);
        var i = 0;
        while (i < template.Length)
        {
            var open = template.IndexOf('{', i);
            var close = open < 0 ? -1 : template.IndexOf('}', open + 1);
            if (open < 0 || close < 0)
            {
                builder.Append(template, i, template.Length - i);
                break;
            }

            builder.Append(template, i, open - i);
            var name = template.Substring(open + 1, close - open - 1);
            if (arguments.TryGetValue(name, out var value))
            {
                builder.Append(value is IFormattable formattable
                    ? formattable.ToString(null, formatProvider)
                    : value?.ToString());
            }
            else
            {
                builder.Append(template, open, close - open + 1);
            }

            i = close + 1;
        }

        return builder.ToString();
    }
}
