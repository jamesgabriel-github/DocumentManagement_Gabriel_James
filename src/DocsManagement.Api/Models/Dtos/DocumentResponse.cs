namespace DocsManagement.Api.Models.Dtos;

public sealed record DocumentResponse(
    Guid Id,
    string OriginalFileName,
    string StoredFileName,
    string ContentType,
    long SizeBytes,
    DateTime UploadedAtUtc)
{
    public string DownloadUrl => $"/api/documents/{Id}/download";

    public static DocumentResponse FromEntity(Document d) =>
        new(d.Id, d.OriginalFileName, d.StoredFileName, d.ContentType, d.SizeBytes, d.UploadedAtUtc);
}
