using System.IO;
using ThoughtFlow;
using Xunit;

namespace ThoughtFlow.Tests;

public class EndpointPolicyTests
{
    [Theory]
    [InlineData("http://localhost:11434", "http://localhost:11434")]
    [InlineData("http://127.0.0.1:11434/", "http://127.0.0.1:11434")]
    [InlineData("  https://ollama.example.com  ", "https://ollama.example.com")]
    public void Accepts_safe_addresses(string input, string expected)
    {
        Assert.True(EndpointPolicy.TryNormalize(input, out var endpoint, out _));
        Assert.Equal(expected, endpoint);
    }

    [Theory]
    [InlineData("http://ollama.example.com")]      // remote over plain HTTP
    [InlineData("ftp://localhost")]
    [InlineData("https://user:pass@example.com")]  // credentials
    [InlineData("http://localhost:11434/?x=1")]    // query string
    [InlineData("not a url")]
    [InlineData("")]
    public void Rejects_unsafe_addresses(string input)
    {
        Assert.False(EndpointPolicy.TryNormalize(input, out _, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }
}

public class MarkdownParserTests
{
    [Fact]
    public void Parses_headings_lists_code_and_quotes()
    {
        var blocks = MarkdownParser.Parse("# Title\n\nIntro line\n- one\n- two\n1. first\n2) second\n\n```py\nprint(1)\n```\n> quoted\n---");
        Assert.Collection(blocks,
            b => { Assert.Equal(MdBlockKind.Heading, b.Kind); Assert.Equal(1, b.Level); Assert.Equal("Title", b.Text); },
            b => Assert.Equal((MdBlockKind.Paragraph, "Intro line"), (b.Kind, b.Text)),
            b => Assert.Equal((MdBlockKind.Bullet, "one"), (b.Kind, b.Text)),
            b => Assert.Equal((MdBlockKind.Bullet, "two"), (b.Kind, b.Text)),
            b => Assert.Equal((MdBlockKind.Numbered, 1), (b.Kind, b.Number)),
            b => Assert.Equal((MdBlockKind.Numbered, 2), (b.Kind, b.Number)),
            b => { Assert.Equal(MdBlockKind.Code, b.Kind); Assert.Equal("print(1)", b.Text); Assert.Equal("py", b.Language); },
            b => Assert.Equal((MdBlockKind.Quote, "quoted"), (b.Kind, b.Text)),
            b => Assert.Equal(MdBlockKind.Rule, b.Kind));
    }

    [Fact]
    public void Unclosed_code_fence_while_streaming_is_still_code()
    {
        var blocks = MarkdownParser.Parse("Here:\n```\nline 1\nline 2");
        Assert.Equal(MdBlockKind.Code, blocks[^1].Kind);
        Assert.Equal("line 1\nline 2", blocks[^1].Text);
    }

    [Fact]
    public void Inline_bold_italic_and_code()
    {
        var runs = MarkdownParser.ParseInline("a **b** *c* `d`");
        Assert.Contains(runs, r => r.Text == "b" && r.Bold);
        Assert.Contains(runs, r => r.Text == "c" && r.Italic);
        Assert.Contains(runs, r => r.Text == "d" && r.Code);
    }

    [Theory]
    [InlineData("snake_case_name")]
    [InlineData("2 * 3 = 6")]
    [InlineData("**unfinished bold")]
    public void Leaves_literal_symbols_alone(string text)
    {
        var runs = MarkdownParser.ParseInline(text);
        Assert.Equal(text, string.Concat(runs.Select(r => r.Text)));
        Assert.DoesNotContain(runs, r => r.Bold || r.Italic);
    }
}

public class TextDirectionTests
{
    [Theory]
    [InlineData("مرحبا كيف حالك", true)]
    [InlineData("1. شنو النواقص", true)]   // digits and punctuation are skipped
    [InlineData("שלום", true)]
    [InlineData("Hello مرحبا", false)]     // first strong letter wins
    [InlineData("**مهم**", true)]
    [InlineData("", false)]
    [InlineData("123", false)]
    public void Detects_reading_direction(string text, bool rtl) => Assert.Equal(rtl, TextDirection.IsRtl(text));
}

public class ConversationTextTests
{
    [Fact]
    public void Unique_title_appends_the_next_free_number()
    {
        Assert.Equal("Planning", ConversationText.UniqueTitle("Planning", new[] { "Other" }));
        Assert.Equal("Planning 2", ConversationText.UniqueTitle("Planning", new[] { "planning" }));
        Assert.Equal("Planning 3", ConversationText.UniqueTitle("Planning", new[] { "Planning", "Planning 2" }));
    }

    [Fact]
    public void Search_matches_titles_and_message_text()
    {
        var chat = new Conversation { Title = "Career move", Messages = { new ChatMessage { Content = "Should I take the Berlin offer?" } } };
        Assert.True(ConversationText.Matches(chat, "career"));
        Assert.True(ConversationText.Matches(chat, "berlin"));
        Assert.True(ConversationText.Matches(chat, "  "));
        Assert.False(ConversationText.Matches(chat, "holiday"));
    }

    [Fact]
    public void Export_includes_every_message_with_speakers()
    {
        var chat = new Conversation
        {
            Title = "Plan",
            Messages = { new ChatMessage { Content = "Help me plan", IsUser = true }, new ChatMessage { Content = "Step 1…", Role = "assistant" } }
        };
        var md = ConversationText.ToMarkdown(chat);
        Assert.StartsWith("# Plan", md);
        Assert.Contains("## You", md);
        Assert.Contains("Help me plan", md);
        Assert.Contains("## ThoughtFlow", md);
    }

    [Fact]
    public void Export_file_name_is_safe()
    {
        var name = ConversationText.FileNameFor(new Conversation { Title = "What/if: a?b…" });
        Assert.EndsWith(".md", name);
        Assert.DoesNotContain(name[..^3], c => Path.GetInvalidFileNameChars().Contains(c));
    }
}

public class StoragePathsTests
{
    [Fact]
    public void Uses_the_app_folder_when_it_is_writable()
    {
        var (path, fallback) = StoragePaths.ResolveConversationsFile(@"C:\Apps\ThoughtFlow", @"C:\Users\u\AppData\Local\ThoughtFlow", _ => true);
        Assert.False(fallback);
        Assert.Equal(@"C:\Apps\ThoughtFlow\Chats\conversations.json", path);
    }

    [Fact]
    public void Falls_back_to_local_app_data_when_the_app_folder_is_read_only()
    {
        var (path, fallback) = StoragePaths.ResolveConversationsFile(@"C:\Program Files\ThoughtFlow", @"C:\Users\u\AppData\Local\ThoughtFlow", _ => false);
        Assert.True(fallback);
        Assert.Equal(@"C:\Users\u\AppData\Local\ThoughtFlow\History\conversations.json", path);
    }

    [Fact]
    public void Fallback_never_collides_with_the_legacy_paths_the_migration_deletes()
    {
        var data = @"C:\Users\u\AppData\Local\ThoughtFlow";
        var fallback = StoragePaths.Fallback(data);
        Assert.NotEqual(Path.Combine(data, "Chats", "conversations.json"), fallback);
        Assert.NotEqual(Path.Combine(data, "conversations.json"), fallback);
    }

    [Fact]
    public void Write_probe_reports_a_writable_temp_folder_and_cleans_up()
    {
        var dir = Path.Combine(Path.GetTempPath(), "thoughtflow-probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.True(StoragePaths.CanWriteTo(dir));
            Assert.Empty(Directory.GetFiles(dir));
        }
        finally { Directory.Delete(dir, true); }
    }
}
