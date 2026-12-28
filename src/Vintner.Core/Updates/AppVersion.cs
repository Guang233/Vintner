using System.Diagnostics.CodeAnalysis;

namespace Vintner.Core.Updates;

/// <summary>A version of Vintner as in its tags: <c>v0.2.0</c> or <c>0.2.0-beta.1</c>, which comes before <c>0.2.0</c>.</summary>
public sealed record AppVersion(Version Number, string? Label)
{
    public static bool TryParse(string? text, [NotNullWhen(true)] out AppVersion? version)
    {
        version = null;
        var parts = (text ?? string.Empty).Trim().TrimStart('v', 'V').Split('+')[0].Split('-', 2);
        if (!Version.TryParse(parts[0], out var number))
        {
            return false;
        }

        version = new AppVersion(new Version(number.Major, number.Minor, Math.Max(0, number.Build)), parts.Length > 1 ? parts[1] : null);
        return true;
    }

    public int CompareTo(AppVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var byNumber = Number.CompareTo(other.Number);
        if (byNumber != 0 || Label == other.Label)
        {
            return byNumber;
        }

        return Label is null ? 1 : other.Label is null ? -1 : CompareLabels(Label.Split('.'), other.Label.Split('.'));
    }

    // Numbers by value (beta.10 after beta.9) and before words; the longer of two equal beginnings is later.
    private static int CompareLabels(string[] left, string[] right)
    {
        for (var i = 0; i < Math.Min(left.Length, right.Length); i++)
        {
            var (a, b) = (int.TryParse(left[i], out var x), int.TryParse(right[i], out var y));
            var order = a && b ? x.CompareTo(y) : a != b ? (a ? -1 : 1) : string.CompareOrdinal(left[i], right[i]);
            if (order != 0)
            {
                return order;
            }
        }

        return left.Length.CompareTo(right.Length);
    }

    public override string ToString() => Label is null ? Number.ToString() : $"{Number}-{Label}";
}
