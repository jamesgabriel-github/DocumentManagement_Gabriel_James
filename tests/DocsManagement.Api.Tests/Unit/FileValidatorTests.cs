using DocsManagement.Api.Options;
using DocsManagement.Api.Validation;

namespace DocsManagement.Api.Tests.Unit;

public class FileValidatorTests
{
    private const int TenMegabytes = 10 * 1024 * 1024;

    private readonly FileValidator _validator = new(Microsoft.Extensions.Options.Options.Create(new UploadOptions()));

    public static TheoryData<string, byte[], string> ValidFiles => new()
    {
        { "a.pdf", TestFiles.Pdf(), "application/pdf" },
        { "a.png", TestFiles.Png(), "image/png" },
        { "a.jpg", TestFiles.Jpeg(), "image/jpeg" },
        { "a.jpeg", TestFiles.Jpeg(), "image/jpeg" },
        { "a.docx", TestFiles.Zip(), "application/vnd.openxmlformats-officedocument.wordprocessingml.document" },
        { "a.xlsx", TestFiles.Zip(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" },
        { "a.txt", TestFiles.Text(), "text/plain" }
    };

    [Theory]
    [MemberData(nameof(ValidFiles))]
    public async Task Valid_files_pass_with_the_server_content_type(string fileName, byte[] content, string expectedType)
    {
        var result = await ValidateAsync(content, fileName);

        var valid = Assert.IsType<FileValidationResult.Valid>(result);
        Assert.Equal(expectedType, valid.ContentType);
        Assert.Equal(fileName, valid.OriginalFileName);
        Assert.Equal(Path.GetExtension(fileName), valid.Extension);
    }

    [Fact]
    public async Task Missing_file_is_400()
    {
        var result = await _validator.ValidateAsync(null, CancellationToken.None);

        var invalid = Assert.IsType<FileValidationResult.Invalid>(result);
        Assert.Equal(400, invalid.StatusCode);
        Assert.Equal("A file must be provided in the 'file' form field.", invalid.Detail);
    }

    [Fact]
    public async Task Empty_file_is_400()
    {
        await AssertInvalidAsync([], "a.pdf", 400);
    }

    [Fact]
    public async Task File_over_the_limit_is_413()
    {
        var invalid = await AssertInvalidAsync(TestFiles.PdfOfSize(TenMegabytes + 1), "a.pdf", 413);

        Assert.Equal("The file exceeds the maximum allowed size of 10 MB.", invalid.Detail);
    }

    [Fact]
    public async Task File_exactly_at_the_limit_is_accepted()
    {
        var result = await ValidateAsync(TestFiles.PdfOfSize(TenMegabytes), "a.pdf");

        Assert.IsType<FileValidationResult.Valid>(result);
    }

    [Fact]
    public async Task Unusable_file_name_is_400()
    {
        await AssertInvalidAsync(TestFiles.Pdf(), "..", 400);
    }

    [Theory]
    [InlineData("setup.exe")]
    [InlineData("noextension")]
    [InlineData("report.pdf.exe")]
    public async Task Extension_outside_the_allow_list_is_415(string fileName)
    {
        await AssertInvalidAsync(TestFiles.Pdf(), fileName, 415);
    }

    [Fact]
    public async Task Content_that_does_not_match_the_extension_is_415()
    {
        var invalid = await AssertInvalidAsync(TestFiles.Png(), "a.pdf", 415);

        Assert.Equal("The file content does not match its '.pdf' extension.", invalid.Detail);
    }

    [Fact]
    public async Task File_shorter_than_its_signature_is_415()
    {
        await AssertInvalidAsync([0x89, 0x50], "a.png", 415);
    }

    [Fact]
    public async Task Text_file_with_nul_bytes_is_415()
    {
        await AssertInvalidAsync([0x41, 0x00, 0x42], "a.txt", 415);
    }

    [Fact]
    public async Task Extension_matching_ignores_case()
    {
        var result = await ValidateAsync(TestFiles.Pdf(), "REPORT.PDF");

        var valid = Assert.IsType<FileValidationResult.Valid>(result);
        Assert.Equal(".pdf", valid.Extension);
        Assert.Equal("REPORT.PDF", valid.OriginalFileName);
    }

    private Task<FileValidationResult> ValidateAsync(byte[] content, string fileName) =>
        _validator.ValidateAsync(TestFiles.FormFile(content, fileName), CancellationToken.None);

    private async Task<FileValidationResult.Invalid> AssertInvalidAsync(byte[] content, string fileName, int status)
    {
        var invalid = Assert.IsType<FileValidationResult.Invalid>(await ValidateAsync(content, fileName));
        Assert.Equal(status, invalid.StatusCode);
        return invalid;
    }
}
