using Tesserafin.Providers.Books;
using Xunit;

namespace Tesserafin.Providers.Tests.Books;

public class BookTextTests
{
    [Theory]
    [InlineData("<p class='a'>One &amp; two</p><p>Three</p>", "One & two\n\nThree")]
    [InlineData("One<br/>two<BR class=\"a\" />three<br>four", "One\ntwo\nthree\nfour")]
    public void Description_IsItsText(string html, string text)
        => Assert.Equal(text, BookText.FromHtml(html));
}
