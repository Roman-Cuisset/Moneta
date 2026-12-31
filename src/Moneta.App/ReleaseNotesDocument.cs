using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MarkdownList = Markdig.Syntax.ListBlock;
using WpfList = System.Windows.Documents.List;

namespace Moneta.App;

internal static class ReleaseNotesDocument
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().DisableHtml().Build();

    // Explicit sans-serif stack matching AppFont with CJK fallbacks so WPF never falls back to Georgia (serif).
    internal static readonly FontFamily BodyFont = new("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI, Yu Gothic UI, Meiryo UI");
    internal static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas, Courier New");

    internal static FlowDocument Render(string markdown)
    {
        var result = new FlowDocument
        {
            PagePadding = new Thickness(14, 10, 14, 10),
            FontFamily = BodyFont,
            FontSize = 13,
            LineHeight = 20,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            TextAlignment = TextAlignment.Left
        };
        result.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
        AppendBlocks(Markdown.Parse(markdown ?? string.Empty, Pipeline), result.Blocks);
        return result;
    }

    internal static bool IsWebLink(string? value, out Uri? uri) =>
        Uri.TryCreate(value, UriKind.Absolute, out uri) && uri.Scheme is "http" or "https" &&
        uri.Host.Length > 0 && uri.UserInfo.Length == 0;

    private static void AppendBlocks(ContainerBlock source, BlockCollection blocks)
    {
        foreach (var block in source)
        {
            switch (block)
            {
                case MarkdownList list:
                    var rendered = new WpfList
                    {
                        MarkerStyle = list.IsOrdered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
                        Margin = new Thickness(18, 2, 0, 8),
                        Padding = new Thickness(4, 0, 0, 0),
                        FontFamily = BodyFont,
                        StartIndex = list.IsOrdered && int.TryParse(list.OrderedStart, out var start) ? Math.Max(1, start) : 1
                    };
                    foreach (var child in list.OfType<ListItemBlock>())
                    {
                        var item = new ListItem { Margin = new Thickness(0, 1, 0, 2) };
                        AppendBlocks(child, item.Blocks);
                        rendered.ListItems.Add(item);
                    }
                    blocks.Add(rendered);
                    break;
                case QuoteBlock quote:
                    var section = new Section
                    {
                        Margin = new Thickness(4, 4, 0, 8),
                        Padding = new Thickness(10, 4, 4, 4),
                        BorderThickness = new Thickness(3, 0, 0, 0)
                    };
                    section.SetResourceReference(System.Windows.Documents.Block.BorderBrushProperty, "DividerBrush");
                    section.SetResourceReference(TextElement.ForegroundProperty, "MutedBrush");
                    AppendBlocks(quote, section.Blocks);
                    blocks.Add(section);
                    break;
                case LeafBlock { Inline: { } inline }:
                    var paragraph = new Paragraph
                    {
                        Margin = new Thickness(0, 2, 0, 6),
                        FontFamily = BodyFont
                    };
                    if (block is HeadingBlock heading)
                    {
                        paragraph.FontSize = heading.Level switch
                        {
                            1 => 18,
                            2 => 15.5,
                            3 => 14,
                            _ => 13
                        };
                        paragraph.LineHeight = paragraph.FontSize * 1.45;
                        paragraph.FontWeight = FontWeights.SemiBold;
                        paragraph.Margin = new Thickness(0, blocks.Count == 0 ? 0 : 12, 0, 4);
                        paragraph.KeepWithNext = true;
                    }
                    AppendInlines(inline, paragraph.Inlines);
                    blocks.Add(paragraph);
                    break;
                case CodeBlock code:
                    var codeParagraph = new Paragraph(new Run(code.Lines.ToString().TrimEnd('\r', '\n')))
                    {
                        FontFamily = MonoFont,
                        FontSize = 12,
                        LineHeight = 18,
                        Margin = new Thickness(0, 4, 0, 8),
                        Padding = new Thickness(10, 6, 10, 6)
                    };
                    codeParagraph.SetResourceReference(TextElement.BackgroundProperty, "SubtleBrush");
                    blocks.Add(codeParagraph);
                    break;
                case ThematicBreakBlock:
                    // Pure FlowDocument border avoids BlockUIContainer measure/arrange passes in PTS during scrolling.
                    var divider = new Paragraph
                    {
                        FontSize = 1,
                        LineHeight = 1,
                        Margin = new Thickness(0, 8, 0, 8),
                        Padding = new Thickness(0),
                        BorderThickness = new Thickness(0, 0, 0, 1)
                    };
                    divider.SetResourceReference(System.Windows.Documents.Block.BorderBrushProperty, "DividerBrush");
                    blocks.Add(divider);
                    break;
                case ContainerBlock children:
                    AppendBlocks(children, blocks);
                    break;
            }
        }
    }

    private static void AppendInlines(ContainerInline source, InlineCollection target)
    {
        foreach (var inline in source)
        {
            switch (inline)
            {
                case LiteralInline text: target.Add(new Run(text.Content.ToString())); break;
                case HtmlEntityInline entity: target.Add(new Run(entity.Transcoded.ToString())); break;
                case CodeInline code:
                    var codeRun = new Run(code.Content)
                    {
                        FontFamily = MonoFont,
                        FontSize = 12
                    };
                    codeRun.SetResourceReference(TextElement.BackgroundProperty, "SubtleBrush");
                    target.Add(codeRun);
                    break;
                case LineBreakInline { IsHard: true }: target.Add(new LineBreak()); break;
                case LineBreakInline: target.Add(new Run(" ")); break;
                case AutolinkInline auto when !auto.IsEmail && IsWebLink(auto.Url, out var autoUri):
                    target.Add(WebLink(autoUri!, new Run(auto.Url)));
                    break;
                case AutolinkInline auto:
                    target.Add(new Run(auto.Url));
                    break;
                case LinkInline { IsImage: false } link when IsWebLink(link.GetDynamicUrl?.Invoke() ?? link.Url, out var uri):
                    var hyperlink = WebLink(uri!);
                    AppendInlines(link, hyperlink.Inlines);
                    target.Add(hyperlink);
                    break;
                case EmphasisInline emphasis:
                    var span = emphasis.DelimiterCount == 2 ? (Span)new Bold() : new Italic();
                    AppendInlines(emphasis, span.Inlines);
                    target.Add(span);
                    break;
                case ContainerInline nested:
                    AppendInlines(nested, target);
                    break;
            }
        }
    }

    private static Hyperlink WebLink(Uri uri, System.Windows.Documents.Inline? content = null)
    {
        var hyperlink = content is null ? new Hyperlink() : new Hyperlink(content);
        hyperlink.NavigateUri = uri;
        hyperlink.SetResourceReference(TextElement.ForegroundProperty, "AccentBrush");
        hyperlink.RequestNavigate += (_, args) =>
        {
            args.Handled = true;
            if (!IsWebLink(args.Uri.AbsoluteUri, out var destination)) return;
            try { Process.Start(new ProcessStartInfo(destination!.AbsoluteUri) { UseShellExecute = true }); }
            catch (Win32Exception) { }
        };
        return hyperlink;
    }
}
