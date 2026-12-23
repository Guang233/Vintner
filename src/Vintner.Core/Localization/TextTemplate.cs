using System.Globalization;
using System.Text;

namespace Vintner.Core.Localization;

/// <summary>
/// Replaces named <c>{placeholders}</c> in translated templates. <c>{count:game|games}</c> writes the
/// first form when <c>count</c> is one and the second otherwise; languages without a plural leave it out.
/// </summary>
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
            var colon = name.IndexOf(':', StringComparison.Ordinal);
            var bar = colon < 0 ? -1 : name.IndexOf('|', colon);
            if (bar > 0 && arguments.TryGetValue(name[..colon], out var number))
            {
                builder.Append(IsOne(number) ? name[(colon + 1)..bar] : name[(bar + 1)..]);
            }
            else if (arguments.TryGetValue(name, out var value))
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

    // Numbers may come already formatted ("1,234").
    private static bool IsOne(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture) == "1";
}
