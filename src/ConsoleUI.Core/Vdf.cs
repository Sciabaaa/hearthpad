using System.Text;

namespace ConsoleUI.Core;

/// <summary>Minimal reader for Valve's text format (.vdf / .acf).</summary>
public sealed class VdfNode
{
    public Dictionary<string, string> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, VdfNode> Children { get; } = new(StringComparer.OrdinalIgnoreCase);

    public static VdfNode Parse(string text)
    {
        var root = new VdfNode();
        var stack = new Stack<VdfNode>();
        var current = root;
        string? key = null;
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '"')
            {
                var token = new StringBuilder();
                i++;
                while (i < text.Length && text[i] != '"')
                {
                    if (text[i] == '\\' && i + 1 < text.Length) i++;
                    token.Append(text[i++]);
                }
                i++;
                if (key is null) key = token.ToString();
                else { current.Values[key] = token.ToString(); key = null; }
                continue;
            }
            if (c == '{')
            {
                var child = new VdfNode();
                current.Children[key ?? ""] = child;
                stack.Push(current);
                current = child;
                key = null;
            }
            else if (c == '}' && stack.Count > 0)
            {
                current = stack.Pop();
                key = null;
            }
            else if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                while (i < text.Length && text[i] != '\n') i++;
            }
            i++;
        }
        return root;
    }
}
