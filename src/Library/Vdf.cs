using System;
using System.Collections.Generic;
using System.Text;

namespace PadLounge.Library
{
    /// <summary>Reads Valve's text KeyValues format, used by Steam manifests and settings.</summary>
    internal sealed class Vdf
    {
        public string Value;
        public readonly Dictionary<string, Vdf> Children = new(StringComparer.OrdinalIgnoreCase);

        public Vdf this[string key] => Children.TryGetValue(key, out var v) ? v : Empty;
        public string Text(string key) => this[key].Value ?? "";
        public long Number(string key) => long.TryParse(Text(key), out var n) ? n : 0;

        static readonly Vdf Empty = new();

        public static Vdf Parse(string text)
        {
            var pos = 0;
            var root = new Vdf();
            ReadInto(root, text, ref pos, 0);
            return root;
        }

        static void ReadInto(Vdf node, string s, ref int pos, int depth)
        {
            if (depth > 64) throw new FormatException("Nested too deeply");
            while (true)
            {
                var key = Token(s, ref pos, out var brace);
                if (brace == '}' || key == null) return;
                var value = Token(s, ref pos, out brace);
                var child = new Vdf();
                if (brace == '{') ReadInto(child, s, ref pos, depth + 1);
                else if (value == null) return;
                else child.Value = value;
                node.Children[key] = child;
            }
        }

        static string Token(string s, ref int pos, out char brace)
        {
            brace = '\0';
            while (pos < s.Length)
            {
                var c = s[pos];
                if (char.IsWhiteSpace(c)) { pos++; continue; }
                if (c == '/' && pos + 1 < s.Length && s[pos + 1] == '/')
                {
                    while (pos < s.Length && s[pos] != '\n') pos++;
                    continue;
                }
                break;
            }
            if (pos >= s.Length) return null;
            if (s[pos] is '{' or '}') { brace = s[pos++]; return null; }

            var b = new StringBuilder();
            if (s[pos] == '"')
            {
                pos++;
                while (pos < s.Length && s[pos] != '"')
                {
                    if (s[pos] == '\\' && pos + 1 < s.Length)
                    {
                        pos++;
                        b.Append(s[pos] switch { 'n' => '\n', 't' => '\t', var other => other });
                    }
                    else b.Append(s[pos]);
                    pos++;
                }
                pos++;
            }
            else while (pos < s.Length && !char.IsWhiteSpace(s[pos]) && s[pos] is not ('{' or '}' or '"')) b.Append(s[pos++]);
            return b.ToString();
        }
    }
}
