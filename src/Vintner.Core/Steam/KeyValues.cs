using System.Text;

namespace Vintner.Core.Steam;

/// <summary>
/// A node of Valve's text KeyValues format (VDF), as used by <c>libraryfolders.vdf</c>,
/// <c>compatibilitytool.vdf</c> and <c>appmanifest_*.acf</c>. Keys are case-insensitive.
/// </summary>
public sealed class KeyValues
{
    private readonly List<KeyValues> _children = [];

    public KeyValues(string key, string? value = null)
    {
        Key = key;
        Value = value;
    }

    public string Key { get; }

    /// <summary>The string value, or null for a section.</summary>
    public string? Value { get; }

    public IReadOnlyList<KeyValues> Children => _children;

    public KeyValues? this[string key] =>
        _children.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase));

    public string? GetString(string key) => this[key]?.Value;

    /// <summary>Appends a child (used by the binary reader).</summary>
    internal void Add(KeyValues child) => _children.Add(child);

    /// <summary>Parses a document; the returned root has the top-level entries as children.</summary>
    /// <exception cref="FormatException">The text is malformed.</exception>
    public static KeyValues Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var root = new KeyValues(string.Empty);
        var tokens = Tokenize(text).GetEnumerator();
        ParseSection(root, tokens, isRoot: true);
        return root;
    }

    public static KeyValues? TryParseFile(string path)
    {
        try
        {
            return File.Exists(path) ? Parse(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void ParseSection(KeyValues section, IEnumerator<Token> tokens, bool isRoot)
    {
        while (tokens.MoveNext())
        {
            var token = tokens.Current;
            if (token.Kind == TokenKind.Close)
            {
                if (isRoot)
                {
                    throw new FormatException("Unexpected '}'.");
                }

                return;
            }

            if (token.Kind != TokenKind.String)
            {
                throw new FormatException("Expected a key.");
            }

            if (!tokens.MoveNext())
            {
                throw new FormatException($"Missing value for '{token.Text}'.");
            }

            var next = tokens.Current;
            if (next.Kind == TokenKind.Open)
            {
                var child = new KeyValues(token.Text);
                ParseSection(child, tokens, isRoot: false);
                section._children.Add(child);
            }
            else if (next.Kind == TokenKind.String)
            {
                section._children.Add(new KeyValues(token.Text, next.Text));
            }
            else
            {
                throw new FormatException($"Unexpected '}}' after '{token.Text}'.");
            }
        }

        if (!isRoot)
        {
            throw new FormatException("Missing '}'.");
        }
    }

    private enum TokenKind
    {
        String,
        Open,
        Close,
    }

    private readonly record struct Token(TokenKind Kind, string Text);

    private static IEnumerable<Token> Tokenize(string s)
    {
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (c == '/' && i + 1 < s.Length && s[i + 1] == '/')
            {
                while (i < s.Length && s[i] != '\n')
                {
                    i++;
                }
            }
            else if (c == '{')
            {
                i++;
                yield return new Token(TokenKind.Open, "{");
            }
            else if (c == '}')
            {
                i++;
                yield return new Token(TokenKind.Close, "}");
            }
            else if (c == '[')
            {
                // Platform conditionals such as [$WIN32] are ignored.
                while (i < s.Length && s[i] != ']')
                {
                    i++;
                }

                i++;
            }
            else if (c == '"')
            {
                i++;
                var sb = new StringBuilder();
                while (true)
                {
                    if (i >= s.Length)
                    {
                        throw new FormatException("Unterminated string.");
                    }

                    var ch = s[i++];
                    if (ch == '"')
                    {
                        break;
                    }

                    if (ch == '\\' && i < s.Length)
                    {
                        var esc = s[i++];
                        sb.Append(esc switch
                        {
                            'n' => '\n',
                            't' => '\t',
                            _ => esc,
                        });
                    }
                    else
                    {
                        sb.Append(ch);
                    }
                }

                yield return new Token(TokenKind.String, sb.ToString());
            }
            else
            {
                var start = i;
                while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] is not ('{' or '}' or '"'))
                {
                    i++;
                }

                yield return new Token(TokenKind.String, s[start..i]);
            }
        }
    }
}
