using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace ThoughtFlow;

/// <summary>
/// Attached property that renders Markdown into a read-only RichTextBox, so replies show
/// formatting and stay selectable/copyable. Direction (LTR/RTL) follows the text.
/// </summary>
public static class MarkdownView
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(MarkdownView), new PropertyMetadata(null, OnTextChanged));

    public static string? GetText(DependencyObject element) => (string?)element.GetValue(TextProperty);
    public static void SetText(DependencyObject element, string? value) => element.SetValue(TextProperty, value);

    private static readonly FontFamily CodeFont = new("Cascadia Mono, Consolas");

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not RichTextBox box) return;
        // Before Loaded the style (font size, colours) may not be applied yet; render once it is.
        if (!box.IsLoaded)
        {
            box.Loaded -= RenderOnLoad;
            box.Loaded += RenderOnLoad;
            return;
        }
        box.Document = Build(e.NewValue as string ?? "", box);
    }

    private static void RenderOnLoad(object sender, RoutedEventArgs e)
    {
        var box = (RichTextBox)sender;
        box.Loaded -= RenderOnLoad;
        box.Document = Build(GetText(box) ?? "", box);
    }

    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    internal static FlowDocument Build(string markdown, Control host)
    {
        var doc = new FlowDocument
        {
            PagePadding = new Thickness(0),
            FontFamily = host.FontFamily,
            FontSize = host.FontSize,
            LineHeight = host.FontSize * 1.65,
            // Foreground is inherited from the RichTextBox so error styling applies.
            FlowDirection = TextDirection.For(markdown),
            TextAlignment = TextAlignment.Left,
        };

        List? openList = null;
        MdBlockKind? openListKind = null;
        var blocks = MarkdownParser.Parse(markdown);
        for (var index = 0; index < blocks.Count; index++)
        {
            var block = blocks[index];
            var isListItem = block.Kind is MdBlockKind.Bullet or MdBlockKind.Numbered;
            if (!isListItem) { openList = null; openListKind = null; }

            switch (block.Kind)
            {
                case MdBlockKind.Heading:
                {
                    var p = InlinePara(block.Text);
                    p.FontWeight = FontWeights.SemiBold;
                    p.FontSize = block.Level switch { 1 => host.FontSize + 5, 2 => host.FontSize + 3, _ => host.FontSize + 1 };
                    p.Margin = new Thickness(0, index == 0 ? 0 : 8, 0, 6);
                    doc.Blocks.Add(p);
                    break;
                }
                case MdBlockKind.Bullet:
                case MdBlockKind.Numbered:
                {
                    if (openList is null || openListKind != block.Kind)
                    {
                        openList = new List
                        {
                            MarkerStyle = block.Kind == MdBlockKind.Bullet ? TextMarkerStyle.Disc : TextMarkerStyle.Decimal,
                            Margin = new Thickness(0, 0, 0, 10),
                            Padding = new Thickness(22, 0, 0, 0),
                            MarkerOffset = 8,
                        };
                        if (block.Kind == MdBlockKind.Numbered && block.Number > 1) openList.StartIndex = block.Number;
                        openListKind = block.Kind;
                        doc.Blocks.Add(openList);
                    }
                    var item = new ListItem(InlinePara(block.Text, new Thickness(block.Level * 18, 0, 0, 4)));
                    openList.ListItems.Add(item);
                    break;
                }
                case MdBlockKind.Code:
                {
                    var p = new Paragraph(new Run(block.Text))
                    {
                        FontFamily = CodeFont,
                        FontSize = host.FontSize - 2,
                        LineHeight = (host.FontSize - 2) * 1.5,
                        Background = Res("Surface"),
                        BorderBrush = Res("Separator"),
                        BorderThickness = new Thickness(1),
                        Padding = new Thickness(12, 10, 12, 10),
                        Margin = new Thickness(0, 2, 0, 12),
                        FlowDirection = FlowDirection.LeftToRight,
                        TextAlignment = TextAlignment.Left,
                    };
                    doc.Blocks.Add(p);
                    break;
                }
                case MdBlockKind.Quote:
                {
                    var p = InlinePara(block.Text, new Thickness(0, 0, 0, 12));
                    p.BorderBrush = Res("SeparatorStrong");
                    p.BorderThickness = new Thickness(3, 0, 0, 0);
                    p.Padding = new Thickness(12, 2, 0, 2);
                    p.Foreground = Res("SecondaryText");
                    doc.Blocks.Add(p);
                    break;
                }
                case MdBlockKind.Rule:
                    doc.Blocks.Add(new BlockUIContainer(new Border { Height = 1, Background = Res("Separator"), Margin = new Thickness(0, 6, 0, 14) }));
                    break;
                default:
                    doc.Blocks.Add(InlinePara(block.Text, new Thickness(0, 0, 0, 12)));
                    break;
            }
        }

        // Trim the trailing gap so the bubble hugs its content.
        if (doc.Blocks.LastBlock is Block last) last.Margin = new Thickness(last.Margin.Left, last.Margin.Top, last.Margin.Right, 0);
        if (doc.Blocks.LastBlock is List list && list.ListItems.LastListItem?.Blocks.LastBlock is Block lastItem)
            lastItem.Margin = new Thickness(lastItem.Margin.Left, lastItem.Margin.Top, lastItem.Margin.Right, 0);
        return doc;
    }

    private static Paragraph InlinePara(string text, Thickness? margin = null)
    {
        var p = new Paragraph { Margin = margin ?? new Thickness(0) };
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0) p.Inlines.Add(new LineBreak());
            foreach (var part in MarkdownParser.ParseInline(lines[i]))
            {
                var run = new Run(part.Text);
                if (part.Code)
                {
                    run.FontFamily = CodeFont;
                    run.Background = Res("SurfaceHover");
                    run.FontSize = 13.5;
                }
                if (part.Bold) run.FontWeight = FontWeights.SemiBold;
                if (part.Italic) run.FontStyle = FontStyles.Italic;
                p.Inlines.Add(run);
            }
        }
        return p;
    }
}
