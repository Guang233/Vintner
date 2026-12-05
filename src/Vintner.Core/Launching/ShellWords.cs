using System.Text;

namespace Vintner.Core.Launching;

/// <summary>
/// Splits a string into words using POSIX shell quoting rules, without performing
/// any expansion (no variables, globbing or command substitution).
/// The result is executed as an argument array, never through a shell (NFR-SEC-03).
/// </summary>
public static class ShellWords
{
    public static IReadOnlyList<string> Split(string? input)
    {
        var words = new List<string>();
        if (string.IsNullOrWhiteSpace(input))
        {
            return words;
        }

        var current = new StringBuilder();
        var inWord = false;
        var i = 0;
        while (i < input.Length)
        {
            var c = input[i];
            switch (c)
            {
                case ' ' or '\t' or '\n' or '\r':
                    if (inWord)
                    {
                        words.Add(current.ToString());
                        current.Clear();
                        inWord = false;
                    }

                    i++;
                    break;

                case '\'':
                    {
                        var end = input.IndexOf('\'', i + 1);
                        if (end < 0)
                        {
                            throw new FormatException("Unterminated single quote.");
                        }

                        current.Append(input, i + 1, end - i - 1);
                        inWord = true;
                        i = end + 1;
                        break;
                    }

                case '"':
                    {
                        i++;
                        var closed = false;
                        while (i < input.Length)
                        {
                            var d = input[i];
                            if (d == '"')
                            {
                                closed = true;
                                i++;
                                break;
                            }

                            // Inside double quotes a backslash only escapes \ " $ ` and newline.
                            if (d == '\\' && i + 1 < input.Length && input[i + 1] is '\\' or '"' or '$' or '`' or '\n')
                            {
                                current.Append(input[i + 1]);
                                i += 2;
                                continue;
                            }

                            current.Append(d);
                            i++;
                        }

                        if (!closed)
                        {
                            throw new FormatException("Unterminated double quote.");
                        }

                        inWord = true;
                        break;
                    }

                case '\\':
                    if (i + 1 < input.Length)
                    {
                        current.Append(input[i + 1]);
                        i += 2;
                    }
                    else
                    {
                        i++;
                    }

                    inWord = true;
                    break;

                default:
                    current.Append(c);
                    inWord = true;
                    i++;
                    break;
            }
        }

        if (inWord)
        {
            words.Add(current.ToString());
        }

        return words;
    }

    /// <summary>Quotes words so that <see cref="Split"/> returns them unchanged; used for previews.</summary>
    public static string Join(IEnumerable<string> words) => string.Join(' ', words.Select(Quote));

    public static string Quote(string word)
    {
        if (word.Length == 0)
        {
            return "''";
        }

        return word.All(c => char.IsLetterOrDigit(c) || "-_./=:,+@%".Contains(c, StringComparison.Ordinal))
            ? word
            : "'" + word.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
    }
}
