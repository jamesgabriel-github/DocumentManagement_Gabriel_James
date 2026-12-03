namespace DocsManagement.Api.Models;

public class Document
{
    public Guid Id { get; set; }

    /// <summary>Sanitised client filename. For display and Content-Disposition only, never for paths.</summary>
    public required string OriginalFileName { get; set; }

    /// <summary>Server-generated name of the file on disk.</summary>
    public required string StoredFileName { get; set; }

    public required string ContentType { get; set; }

    public long SizeBytes { get; set; }

    public DateTime UploadedAtUtc { get; set; }
}
