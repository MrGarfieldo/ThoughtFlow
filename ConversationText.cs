using System.IO;
using System.Text;

namespace ThoughtFlow;

/// <summary>Plain-text helpers for conversations: unique titles, search matching and Markdown export.</summary>
internal static class ConversationText
{
    /// <summary>Returns <paramref name="baseTitle"/>, or "baseTitle 2", "baseTitle 3"… so no other chat shares it.</summary>
    public static string UniqueTitle(string baseTitle, IEnumerable<string> otherTitles)
    {
        var taken = new HashSet<string>(otherTitles, StringComparer.OrdinalIgnoreCase);
        if (!taken.Contains(baseTitle)) return baseTitle;
        for (var n = 2; ; n++)
        {
            var candidate = $"{baseTitle} {n}";
            if (!taken.Contains(candidate)) return candidate;
        }
    }

    public static bool Matches(Conversation chat, string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        var q = query.Trim();
        return chat.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
            || chat.ModeName.Contains(q, StringComparison.OrdinalIgnoreCase)
            || chat.Messages.Any(m => m.Content.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    public static string ToMarkdown(Conversation chat)
    {
        var sb = new StringBuilder();
        sb.Append("# ").AppendLine(chat.Title);
        sb.AppendLine();
        var details = new List<string> { "Exported from ThoughtFlow", chat.UpdatedAt.ToString("yyyy-MM-dd HH:mm") };
        if (!string.IsNullOrWhiteSpace(chat.ModeName)) details.Insert(1, chat.ModeName);
        sb.Append("_").Append(string.Join(" · ", details)).AppendLine("_");
        foreach (var message in chat.Messages)
        {
            sb.AppendLine();
            sb.Append("## ").AppendLine(message.IsUser ? "You" : message.IsError ? "ThoughtFlow (error)" : "ThoughtFlow");
            sb.AppendLine();
            sb.AppendLine(message.Content.Trim());
        }
        return sb.ToString();
    }

    /// <summary>A safe default file name for exporting a chat.</summary>
    public static string FileNameFor(Conversation chat)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = new string(chat.Title.Select(c => invalid.Contains(c) ? ' ' : c).ToArray()).Trim().TrimEnd('.', '…');
        if (name.Length == 0) name = "ThoughtFlow chat";
        if (name.Length > 60) name = name[..60].TrimEnd();
        return name + ".md";
    }
}
