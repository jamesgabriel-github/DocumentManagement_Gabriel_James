using DocsManagement.Api.Models.Dtos;

namespace DocsManagement.Api.Services;

public interface IDocumentService
{
    Task<UploadResult> UploadAsync(IFormFile? file, CancellationToken ct);

    Task<PagedResponse<DocumentResponse>> ListAsync(int page, int pageSize, CancellationToken ct);

    Task<DocumentResponse?> GetAsync(Guid id, CancellationToken ct);

    Task<DownloadResult> OpenDownloadAsync(Guid id, CancellationToken ct);

    /// <summary>Returns false if the document does not exist.</summary>
    Task<bool> DeleteAsync(Guid id, CancellationToken ct);
}
