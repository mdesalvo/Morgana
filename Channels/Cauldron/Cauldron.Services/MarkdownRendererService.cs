using System.Globalization;
using System.Text;
using AngleSharp.Html.Dom;
using Cauldron.Services.Interfaces;
using Ganss.Xss;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Microsoft.AspNetCore.Components;

namespace Cauldron.Services;

/// <summary>Converts message and rich-card text from Markdown to HTML for display, blocking HTML injection and the images outside the listed domains.</summary>
public class MarkdownRendererService : IMarkdownRendererService
{
    /// <summary>
    /// The Markdown → HTML rules this instance renders with: emoji shortcodes, GFM pipe tables and raw HTML tags disabled.
    /// Without that last part, a bare-looking tag typed in ordinary prose (e.g. "List<string>", "<Component>") would
    /// reach sanitizer as an unclosed HTML element, which silently swallows the rest of the message as that element's
    /// content before dropping it — truncating legitimate text, not just blocking attacks. Disabling HTML here turns
    /// those into harmless literal text instead.
    /// </summary>
    private readonly MarkdownPipeline pipeline;

    /// <summary>Removes dangerous tags, attributes and schemes from the HTML Markdig produces and replaces with their alternative text the images outside the listed domains.</summary>
    private readonly HtmlSanitizer sanitizer = new HtmlSanitizer();

    /// <summary>Builds the Markdig pipeline once for reuse across every render call.</summary>
    public MarkdownRendererService(ITrustedImageDomainService trustedImageDomains)
    {
        // Resolves :shortcode: emoji to real glyphs (:white_check_mark: → ✅), which a browser no
        // more expands on its own than a terminal does. Smileys stay off on purpose: converting
        // :) into 😃 would mangle legitimate prose and code. UsePipeTables() is GFM table syntax
        // (`| a | b |`) — off by default in Markdig, without it the pipes render as literal text
        // instead of a <table>. DisableHtml() is the truncation-bug fix described on the pipeline
        // field above.
        pipeline = new MarkdownPipelineBuilder()
            .UseEmojiAndSmiley(enableSmileys: false)
            .UsePipeTables()
            .DisableHtml()
            .Build();

        // The library's default scheme whitelist (http, https, mailto, tel, callto, cid, xmpp) is kept
        // as shipped: none of them executes script the way javascript: or data: do. The handler holds
        // no state of its own, so concurrent Sanitize calls from different circuits stay safe.
        // An image outside the listed domains is replaced by its alternative text: the reader learns
        // what was meant to be there and the browser gets no URL to load (the CSP would refuse it
        // anyway and leave a broken icon).
        sanitizer.PostProcessNode += (sender, nodeEvent) =>
        {
            // Only images are judged here: every other node passes through untouched.
            if (nodeEvent.Node is IHtmlImageElement image && !trustedImageDomains.IsServedFromTrustedDomain(image.GetAttribute("src")))
                nodeEvent.ReplacementNodes.Add(nodeEvent.Document.CreateTextNode(image.AlternativeText ?? string.Empty));
        };
    }

    /// <summary>Renders Markdown as block-level HTML (paragraphs, lists, headings, etc.).</summary>
    public MarkupString ToHtml(string? text)
        // Paragraphs and lists stay as Markdig wraps them.
        => new MarkupString(Render(text));

    /// <summary>
    /// Renders Markdown as inline HTML, stripping the outer &lt;p&gt; wrapper that Markdig adds by default.
    /// Useful inside rich card components where block-level wrapping would break the layout.
    /// </summary>
    public MarkupString ToInlineHtml(string? text)
    {
        // Trim first: Markdig's HTML renderer emits a trailing newline after the closing </p>,
        // which would make the EndsWith("</p>") check below fail and skip the unwrap.
        string html = Render(text).Trim();

        // Markdig always wraps in a paragraph. Inside a card field that block-level wrapper
        // breaks the layout, so it is peeled off when it is the only one.
        if (html.StartsWith("<p>", StringComparison.Ordinal) && html.EndsWith("</p>", StringComparison.Ordinal))
            html = html[3..^4];

        // The text ready to sit inside a card field.
        return new MarkupString(html);
    }

    /// <inheritdoc />
    public string ToSpokenText(string? text)
    {
        // One sentence a line, so that the voice breathes where the page starts a new block.
        StringBuilder spokenText = new();
        AppendBlocks(Markdown.Parse(text ?? string.Empty, pipeline));
        return spokenText.ToString().TrimEnd();

        #region Utilities
        // Says the blocks in the order they are written, each as a sentence of its own.
        void AppendBlocks(ContainerBlock blocks)
        {
            foreach (Block block in blocks)
                switch (block)
                {
                    // The cells of a row belong together: read one per line they would lose which price is whose.
                    case TableRow row:
                        AppendSentence(string.Join(", ", row.Descendants<LeafBlock>().Select(cell => GetWords(cell.Inline)).Where(words => words.Length > 0)));
                        break;
                    // Lists, quotes and whole tables are only a frame around the blocks that hold the words.
                    case ContainerBlock container:
                        AppendBlocks(container);
                        break;
                    // A block of code is made to be copied, never to be heard.
                    case CodeBlock:
                        break;
                    // A paragraph or a heading.
                    case LeafBlock leaf:
                        AppendSentence(GetWords(leaf.Inline));
                        break;
                }
        }

        // Closes with a full stop what the page closes with a new line: without it the voice would run a heading into the text below.
        void AppendSentence(string words)
        {
            // A picture or an emoji on its own leaves no words behind.
            if (words.Length == 0)
                return;

            // Punctuation of any language already closes the sentence, a bracket or a quotation mark after it included.
            spokenText.Append(words).Append(char.IsPunctuation(words[^1]) ? "\n" : ".\n");
        }

        // The words of a line, without what only the eye can take in.
        static string GetWords(ContainerInline? inlines)
        {
            // Whatever was taken out leaves its spaces behind, which are closed up.
            StringBuilder words = new();
            AppendInlines(inlines);
            return string.Join(' ', DropSymbols(words.ToString()).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

            void AppendInlines(ContainerInline? container)
            {
                foreach (Inline inline in container ?? Enumerable.Empty<Inline>())
                    switch (inline)
                    {
                        // The words themselves, a resolved emoji shortcode included, which goes with the other symbols.
                        case LiteralInline literal:
                            words.Append(literal.Content.AsSpan());
                            break;
                        // A code between backticks is often an order number: it is part of the sentence.
                        case CodeInline code:
                            words.Append(code.Content);
                            break;
                        // An entity such as &euro; stands for the character that the page shows.
                        case HtmlEntityInline entity:
                            words.Append(entity.Transcoded.AsSpan());
                            break;
                        // A line wrapped in the source is one sentence on the page.
                        case LineBreakInline:
                            words.Append(' ');
                            break;
                        // The alternative text of a picture describes what the visitor is looking at.
                        case LinkInline { IsImage: true }:
                            break;
                        // Emphasis and links are said with the words inside them. A bare address is no container and stays unsaid.
                        case ContainerInline nested:
                            AppendInlines(nested);
                            break;
                    }
            }
        }

        // Takes away emoji and dingbats, which a voice would either name or stumble on.
        static string DropSymbols(string words)
        {
            StringBuilder keptWords = new();
            foreach (Rune rune in words.EnumerateRunes())
            {
                // The joiners and the selectors that hold an emoji together would survive it as invisible characters.
                if (rune.Value is 0x200D or 0x20E3 or (>= 0xFE00 and <= 0xFE0F) or (>= 0xE0020 and <= 0xE007F))
                    continue;

                // Below U+2300 the symbols are read as words, such as the degree of 20 °C. A drawing may stand between two words, so it leaves a space.
                bool isDrawing = rune.Value >= 0x2300 && Rune.GetUnicodeCategory(rune) is UnicodeCategory.OtherSymbol or UnicodeCategory.ModifierSymbol;
                keptWords.Append(isDrawing ? " " : rune.ToString());
            }

            return keptWords.ToString();
        }
        #endregion
    }

    /// <summary>
    /// Turns Markdown into HTML and sanitizes it, for both <see cref="ToHtml"/> and <see cref="ToInlineHtml"/>.
    /// No path renders unsanitized HTML.
    /// </summary>
    private string Render(string? text)
        // Absent text renders as nothing.
        => sanitizer.Sanitize(Markdown.ToHtml(text ?? string.Empty, pipeline));
}