using System.Net;
using System.Text.RegularExpressions;
using Tesserafin.Common.Extensions;

namespace Tesserafin.Providers.Books;

/// <summary>
/// The description of a book, which its file often holds as HTML.
/// </summary>
internal static partial class BookText
{
    [GeneratedRegex(@"<br\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreak();

    [GeneratedRegex(@"</(p|div|li|h[1-6]|blockquote)\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex EndOfParagraph();

    [GeneratedRegex(@"[ \t]*\n[ \t]*")]
    private static partial Regex LineEnd();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex EmptyLines();

    /// <summary>
    /// Gets the text alone, with an empty line between its paragraphs.
    /// </summary>
    /// <param name="html">The description, with or without tags.</param>
    /// <returns>The text.</returns>
    public static string FromHtml(string html)
    {
        var text = LineBreak().Replace(html, "\n");
        text = EndOfParagraph().Replace(text, "\n\n");
        text = WebUtility.HtmlDecode(text.StripHtml()).ReplaceLineEndings("\n");
        text = LineEnd().Replace(text, "\n");
        return EmptyLines().Replace(text, "\n\n").Trim();
    }
}
