using System.Text;

namespace ProsperCraft.HHHelpFix;

/// <summary>
/// Escapes angle brackets that are not part of a real VTML tag, so text like
/// "/hh order &lt;player&gt;" shows literally instead of opening a tag the chat
/// window can never close. Real formatting tags are kept as they are.
/// </summary>
public static class VtmlEscape
{
    // Tags the game's chat/VTML renderer understands, plus a few harmless common ones.
    static readonly HashSet<string> KnownTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "b", "br", "clear", "code", "font", "hk", "hotkey", "i", "icon", "itemstack",
        "lineheight", "nobr", "strong", "u"
    };

    public static string Escape(string? text)
    {
        if (string.IsNullOrEmpty(text) || (text.IndexOf('<') < 0 && text.IndexOf('>') < 0)) return text ?? "";
        var sb = new StringBuilder(text.Length + 16);
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '<')
            {
                int close = text.IndexOf('>', i + 1);
                int nextOpen = text.IndexOf('<', i + 1);
                if (close > i && (nextOpen < 0 || nextOpen > close) && IsKnownTag(text, i + 1, close))
                {
                    sb.Append(text, i, close - i + 1);
                    i = close + 1;
                    continue;
                }
                sb.Append("&lt;");
                i++;
                continue;
            }
            if (c == '>') { sb.Append("&gt;"); i++; continue; }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    static bool IsKnownTag(string text, int start, int end)
    {
        int p = start;
        if (p < end && text[p] == '/') p++;
        int nameStart = p;
        while (p < end && char.IsLetter(text[p])) p++;
        if (p == nameStart) return false;
        // The name must end the tag or be followed by attributes / self-closing slash.
        if (p < end && !char.IsWhiteSpace(text[p]) && text[p] != '/') return false;
        return KnownTags.Contains(text.Substring(nameStart, p - nameStart));
    }
}
