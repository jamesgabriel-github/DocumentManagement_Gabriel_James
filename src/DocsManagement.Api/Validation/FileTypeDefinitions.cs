namespace DocsManagement.Api.Validation;

/// <param name="ContentType">MIME type the server stores and serves for this extension.</param>
/// <param name="Signature">Expected leading bytes, or null for formats that have none (plain text).</param>
public sealed record FileTypeDefinition(string ContentType, byte[]? Signature);

/// <summary>The allow-list of supported file types, keyed by lowercase extension.</summary>
public static class FileTypeDefinitions
{
    private static readonly byte[] Pdf = "%PDF-"u8.ToArray();
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] Zip = [0x50, 0x4B, 0x03, 0x04];

    public static readonly IReadOnlyDictionary<string, FileTypeDefinition> ByExtension =
        new Dictionary<string, FileTypeDefinition>(StringComparer.Ordinal)
        {
            [".pdf"] = new("application/pdf", Pdf),
            [".docx"] = new("application/vnd.openxmlformats-officedocument.wordprocessingml.document", Zip),
            [".xlsx"] = new("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", Zip),
            [".txt"] = new("text/plain", null),
            [".png"] = new("image/png", Png),
            [".jpg"] = new("image/jpeg", Jpeg),
            [".jpeg"] = new("image/jpeg", Jpeg)
        };

    public static string AllowedExtensions => string.Join(", ", ByExtension.Keys);
}
