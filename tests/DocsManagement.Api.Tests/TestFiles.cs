using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace DocsManagement.Api.Tests;

/// <summary>Builds small valid and invalid file samples in memory.</summary>
public static class TestFiles
{
    public static byte[] Pdf() => Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj\n<<>>\nendobj\n%%EOF");

    public static byte[] Png() => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];

    public static byte[] Jpeg() => [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46];

    /// <summary>ZIP local file header, which is what DOCX and XLSX files start with.</summary>
    public static byte[] Zip() => [0x50, 0x4B, 0x03, 0x04, 0x14, 0x00, 0x00, 0x00, 0x00, 0x00];

    public static byte[] Text() => Encoding.UTF8.GetBytes("Hello, world.\nSecond line with an accent: é\n");

    public static byte[] PdfOfSize(int size)
    {
        var bytes = new byte[size];
        Pdf().CopyTo(bytes, 0);
        return bytes;
    }

    public static IFormFile FormFile(byte[] content, string fileName, string contentType = "application/octet-stream") =>
        new FormFile(new MemoryStream(content), 0, content.Length, "file", fileName)
        {
            Headers = new HeaderDictionary(),
            ContentType = contentType
        };

    public static MultipartFormDataContent Multipart(
        byte[] content,
        string fileName,
        string contentType = "application/octet-stream",
        string fieldName = "file")
    {
        var fileContent = new ByteArrayContent(content);
        fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        return new MultipartFormDataContent { { fileContent, fieldName, fileName } };
    }
}
