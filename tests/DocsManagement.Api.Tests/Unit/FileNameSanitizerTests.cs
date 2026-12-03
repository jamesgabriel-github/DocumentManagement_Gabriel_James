using DocsManagement.Api.Validation;

namespace DocsManagement.Api.Tests.Unit;

public class FileNameSanitizerTests
{
    [Theory]
    [InlineData("report.pdf", "report.pdf")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData(@"..\..\a.pdf", "a.pdf")]
    [InlineData(@"C:\temp\a.pdf", "a.pdf")]
    [InlineData("a<b>:c|d?e*f\"g.pdf", "abcdefg.pdf")]
    [InlineData("line\r\nbreak\t.pdf", "linebreak.pdf")]
    [InlineData(" . name.pdf . ", "name.pdf")]
    [InlineData("résumé.pdf", "résumé.pdf")]
    public void Cleans_file_names(string raw, string expected)
    {
        Assert.Equal(expected, FileNameSanitizer.Sanitize(raw));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("..")]
    [InlineData("folder/")]
    [InlineData("???")]
    public void Returns_null_when_nothing_usable_is_left(string? raw)
    {
        Assert.Null(FileNameSanitizer.Sanitize(raw));
    }

    [Fact]
    public void Shortens_long_names_and_keeps_the_extension()
    {
        var result = FileNameSanitizer.Sanitize(new string('a', 296) + ".pdf");

        Assert.NotNull(result);
        Assert.Equal(FileNameSanitizer.MaxLength, result.Length);
        Assert.EndsWith(".pdf", result);
    }
}
