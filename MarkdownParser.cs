using System.Text;
using System.Text.RegularExpressions;

namespace ThoughtFlow;

/// <summary>Kinds of block the chat renderer understands.</summary>
internal enum MdBlockKind { Paragraph, Heading, Bullet, Numbered, Code, Quote, Rule }

internal sealed record MdBlock(MdBlockKind Kind, string Text, int Level = 0, int Number = 0, string? Language = null);

internal sealed record MdInline(string Text, bool Bold = false, bool Italic = false, bool Code = false);

/// <summary>
/// A small, forgiving Markdown parser for model replies. It covers what local models
/// actually produce (headings, lists, emphasis, inline and fenced code, quotes, rules)
/// and copes with half-finished input while a reply is still streaming in.
/// </summary>
internal static class MarkdownParser
{
    private static readonly Regex HeadingLine = new(@"^(#{1,6})\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex BulletLine = new(@"^(\s*)[-*+•]\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex NumberedLine = new(@"^(\s*)(\d{1,3})[.)]\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex RuleLine = new(@"^\s*([-*_])(\s*\1){2,}\s*$", RegexOptions.Compiled);

    public static List<MdBlock> Parse(string? markdown)
    {
        var blocks = new List<MdBlock>();
        if (string.IsNullOrEmpty(markdown)) return blocks;

        var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var paragraph = new StringBuilder();
        var quote = new StringBuilder();

        void FlushParagraph()
        {
            if (paragraph.Length > 0) blocks.Add(new MdBlock(MdBlockKind.Paragraph, paragraph.ToString()));
            paragraph.Clear();
        }
        void FlushQuote()
        {
            if (quote.Length > 0) blocks.Add(new MdBlock(MdBlockKind.Quote, quote.ToString()));
            quote.Clear();
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();

            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                FlushParagraph(); FlushQuote();
                var language = trimmed[3..].Trim();
                var code = new StringBuilder();
                i++;
                for (; i < lines.Length; i++)
                {
                    if (lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal)) break;
                    if (code.Length > 0) code.Append('\n');
                    code.Append(lines[i]);
                }
                blocks.Add(new MdBlock(MdBlockKind.Code, code.ToString(), Language: language.Length == 0 ? null : language));
                continue;
            }

            if (trimmed.Length == 0) { FlushParagraph(); FlushQuote(); continue; }

            if (trimmed.StartsWith('>'))
            {
                FlushParagraph();
                if (quote.Length > 0) quote.Append('\n');
                quote.Append(trimmed[1..].TrimStart());
                continue;
            }
            FlushQuote();

            if (RuleLine.IsMatch(line)) { FlushParagraph(); blocks.Add(new MdBlock(MdBlockKind.Rule, "")); continue; }

            var match = HeadingLine.Match(trimmed);
            if (match.Success)
            {
                FlushParagraph();
                blocks.Add(new MdBlock(MdBlockKind.Heading, match.Groups[2].Value.TrimEnd('#', ' '), Level: match.Groups[1].Value.Length));
                continue;
            }

            match = BulletLine.Match(line);
            if (match.Success)
            {
                FlushParagraph();
                blocks.Add(new MdBlock(MdBlockKind.Bullet, match.Groups[2].Value, Level: IndentLevel(match.Groups[1].Value)));
                continue;
            }

            match = NumberedLine.Match(line);
            if (match.Success)
            {
                FlushParagraph();
                blocks.Add(new MdBlock(MdBlockKind.Numbered, match.Groups[3].Value, Level: IndentLevel(match.Groups[1].Value), Number: int.Parse(match.Groups[2].Value)));
                continue;
            }

            // A plain line right after a list item continues that item (soft wrap).
            if (paragraph.Length == 0 && line.StartsWith("  ", StringComparison.Ordinal) && blocks.Count > 0 &&
                blocks[^1].Kind is MdBlockKind.Bullet or MdBlockKind.Numbered)
            {
                var last = blocks[^1];
                blocks[^1] = last with { Text = last.Text + " " + trimmed };
                continue;
            }

            if (paragraph.Length > 0) paragraph.Append('\n');
            paragraph.Append(line.Trim());
        }
        FlushParagraph();
        FlushQuote();
        return blocks;
    }

    private static int IndentLevel(string indent)
    {
        var width = indent.Replace("\t", "    ").Length;
        return Math.Min(width / 2, 4);
    }

    /// <summary>Splits a line of text into styled runs: **bold**, *italic*, `code`.</summary>
    public static List<MdInline> ParseInline(string text)
    {
        var result = new List<MdInline>();
        var buffer = new StringBuilder();
        bool bold = false, italic = false;

        void Flush()
        {
            if (buffer.Length > 0) result.Add(new MdInline(buffer.ToString(), bold, italic));
            buffer.Clear();
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\\' && i + 1 < text.Length && "*_`\\#".Contains(text[i + 1]))
            {
                buffer.Append(text[++i]);
                continue;
            }
            if (c == '`')
            {
                var end = text.IndexOf('`', i + 1);
                if (end > i + 1)
                {
                    Flush();
                    result.Add(new MdInline(text[(i + 1)..end], Code: true));
                    i = end;
                    continue;
                }
            }
            if ((c == '*' || c == '_') && i + 1 < text.Length && text[i + 1] == c && HasCloser(text, i + 2, new string(c, 2), bold))
            {
                Flush();
                bold = !bold;
                i++;
                continue;
            }
            // "**" with no closer (e.g. mid-stream) is literal text, not two italic markers.
            if ((c == '*' || c == '_') && i + 1 < text.Length && text[i + 1] == c && !bold)
            {
                buffer.Append(c).Append(c);
                i++;
                continue;
            }
            // Single * toggles italics; single _ only at word boundaries so snake_case survives.
            if (c == '*' && HasCloser(text, i + 1, "*", italic) && (italic || (i + 1 < text.Length && !char.IsWhiteSpace(text[i + 1]))))
            {
                Flush();
                italic = !italic;
                continue;
            }
            if (c == '_' && (i == 0 || !char.IsLetterOrDigit(text[i - 1])) && !italic && HasCloser(text, i + 1, "_", false))
            {
                Flush();
                italic = true;
                continue;
            }
            if (c == '_' && italic && (i + 1 >= text.Length || !char.IsLetterOrDigit(text[i + 1])))
            {
                Flush();
                italic = false;
                continue;
            }
            buffer.Append(c);
        }
        Flush();
        return result;
    }

    // An opening marker only counts when a matching closer follows; closing markers always count.
    private static bool HasCloser(string text, int from, string marker, bool isOpen) =>
        isOpen || (from < text.Length && text.IndexOf(marker, from, StringComparison.Ordinal) >= 0);
}
