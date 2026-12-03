using DocsManagement.Api.Models.Dtos;
using DocsManagement.Api.Validation;

namespace DocsManagement.Api.Services;

public abstract record UploadResult
{
    public sealed record Success(DocumentResponse Document) : UploadResult;

    public sealed record Rejected(FileValidationResult.Invalid Error) : UploadResult;
}

public abstract record DownloadResult
{
    public sealed record Success(Stream Content, string ContentType, string FileName) : DownloadResult;

    public sealed record RecordNotFound : DownloadResult;

    /// <summary>The database row exists but its file is not on disk.</summary>
    public sealed record FileMissing : DownloadResult;
}
