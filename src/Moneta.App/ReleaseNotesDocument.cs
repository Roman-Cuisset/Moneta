using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Documents;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MarkdownList = Markdig.Syntax.ListBlock;
using WpfList = System.Windows.Documents.List;

namespace Moneta.App;

internal static class ReleaseNotesDocument
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().DisableHtml().Build();

    internal static FlowDocument Render(string markdown)
    {
        var result = new FlowDocument { PagePadding = new Thickness(12, 8, 12, 8), FontSize = 14 };
        AppendBlocks(Markdown.Parse(markdown, Pipeline), result.Blocks);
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
                        Margin = new Thickness(18, 3, 0, 7),
                        StartIndex = list.IsOrdered && int.TryParse(list.OrderedStart, out var start) ? Math.Max(1, start) : 1
                    };
                    foreach (var child in list.OfType<ListItemBlock>())
                    {
                        var item = new ListItem();
                        AppendBlocks(child, item.Blocks);
                        rendered.ListItems.Add(item);
                    }
                    blocks.Add(rendered);
                    break;
                case LeafBlock { Inline: { } inline }:
                    var paragraph = new Paragraph { Margin = new Thickness(0, 2, 0, 7) };
                    if (block is HeadingBlock heading)
                    {
                        paragraph.FontSize = Math.Max(15, 23 - 2 * heading.Level);
                        paragraph.FontWeight = FontWeights.SemiBold;
                        paragraph.Margin = new Thickness(0, 9, 0, 4);
                    }
                    AppendInlines(inline, paragraph.Inlines);
                    blocks.Add(paragraph);
                    break;
                case CodeBlock code:
                    blocks.Add(new Paragraph(new Run(code.Lines.ToString())) { FontFamily = new("Consolas") });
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
                case CodeInline code: target.Add(new Run(code.Content) { FontFamily = new("Consolas") }); break;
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
