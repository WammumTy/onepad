using System.Text;

namespace GameApp.Core;

/// <summary>Reads Valve's text format, used by Steam's .vdf and .acf files.</summary>
public sealed class VdfNode
{
    public string? Value { get; private init; }
    public Dictionary<string, VdfNode> Children { get; } = new(StringComparer.OrdinalIgnoreCase);

    public VdfNode? this[string key] => Children.GetValueOrDefault(key);

    public string Text(string key) => this[key]?.Value ?? "";

    public long Number(string key) => long.TryParse(Text(key), out var n) ? n : 0;

    public static VdfNode Parse(string text)
    {
        var position = 0;
        return ParseBlock(text, ref position);
    }

    /// <summary>
    /// Reads the binary form, from just after the start of a block to just after its end.
    /// Keys are written out, or are numbers that point into <paramref name="names"/>.
    /// </summary>
    public static VdfNode ParseBinary(byte[] data, ref int position, string[]? names = null)
    {
        const byte block = 0, text = 1, int32 = 2, float32 = 3, color = 6, uint64 = 7, end = 8, int64 = 10;
        var node = new VdfNode();
        while (data[position++] is var type && type != end)
        {
            string key;
            if (names is null) key = ReadText(data, ref position);
            else
            {
                key = names[BitConverter.ToInt32(data, position)];
                position += 4;
            }

            switch (type)
            {
                case block: node.Children[key] = ParseBinary(data, ref position, names); break;
                case text: node.Children[key] = new VdfNode { Value = ReadText(data, ref position) }; break;
                case int32 or float32 or color:
                    node.Children[key] = new VdfNode { Value = BitConverter.ToInt32(data, position).ToString() };
                    position += 4;
                    break;
                case uint64 or int64:
                    node.Children[key] = new VdfNode { Value = BitConverter.ToInt64(data, position).ToString() };
                    position += 8;
                    break;
                default: throw new InvalidDataException($"Unknown value type {type}.");
            }
        }
        return node;
    }

    private static string ReadText(byte[] data, ref int position)
    {
        var length = data.AsSpan(position).IndexOf((byte)0);
        if (length < 0) throw new InvalidDataException("Text without an end.");
        var text = Encoding.UTF8.GetString(data, position, length);
        position += length + 1;
        return text;
    }

    private static VdfNode ParseBlock(string text, ref int position)
    {
        var node = new VdfNode();
        while (Next(text, ref position) is { } key && key != "}")
        {
            var value = Next(text, ref position);
            if (value is null) break;
            node.Children[Unmark(key)] = value == "{"
                ? ParseBlock(text, ref position)
                : new VdfNode { Value = Unmark(value) };
        }
        return node;
    }

    // Quoted tokens come back with a leading quote so that "{" in a name is not taken for a brace.
    private static string Unmark(string token) => token.StartsWith('"') ? token[1..] : token;

    private static string? Next(string text, ref int i)
    {
        while (i < text.Length)
        {
            if (char.IsWhiteSpace(text[i])) i++;
            else if (text[i] == '/' && i + 1 < text.Length && text[i + 1] == '/')
                while (i < text.Length && text[i] != '\n') i++;
            else break;
        }
        if (i >= text.Length) return null;

        if (text[i] is '{' or '}') return text[i++].ToString();

        var token = new StringBuilder();
        if (text[i] != '"')
        {
            while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] is not ('{' or '}' or '"'))
                token.Append(text[i++]);
            return token.ToString();
        }

        i++;
        token.Append('"');
        while (i < text.Length && text[i] != '"')
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                i++;
                token.Append(text[i] switch { 'n' => '\n', 't' => '\t', var c => c });
            }
            else token.Append(text[i]);
            i++;
        }
        i++;
        return token.ToString();
    }
}
