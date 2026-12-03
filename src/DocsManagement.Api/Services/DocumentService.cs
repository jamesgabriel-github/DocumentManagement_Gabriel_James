using DocsManagement.Api.Data;
using DocsManagement.Api.Models;
using DocsManagement.Api.Models.Dtos;
using DocsManagement.Api.Storage;
using DocsManagement.Api.Validation;
using Microsoft.EntityFrameworkCore;

namespace DocsManagement.Api.Services;

public sealed class DocumentService(
    AppDbContext db,
    IFileStorage storage,
    IFileValidator validator,
    TimeProvider timeProvider,
    ILogger<DocumentService> logger) : IDocumentService
{
    public async Task<UploadResult> UploadAsync(IFormFile? file, CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(file, ct);
        if (validation is FileValidationResult.Invalid invalid)
        {
            return new UploadResult.Rejected(invalid);
        }

        var valid = (FileValidationResult.Valid)validation;
        var id = Guid.NewGuid();
        var storedFileName = $"{id:N}{valid.Extension}";

        // File first, then row: a stray file is harmless, a row without a file is a broken record.
        await using (var content = file!.OpenReadStream())
        {
            await storage.SaveAsync(storedFileName, content, ct);
        }

        var document = new Document
        {
            Id = id,
            OriginalFileName = valid.OriginalFileName,
            StoredFileName = storedFileName,
            ContentType = valid.ContentType,
            SizeBytes = file.Length,
            UploadedAtUtc = timeProvider.GetUtcNow().UtcDateTime
        };

        try
        {
            db.Documents.Add(document);

            // Not cancellable: if the client disconnects mid-save we could not tell whether
            // the row was written, and removing the file might leave a row without one.
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Saving metadata for document {DocumentId} failed; removing its file", id);
            TryDeleteFile(storedFileName);
            throw;
        }

        return new UploadResult.Success(DocumentResponse.FromEntity(document));
    }

    public async Task<PagedResponse<DocumentResponse>> ListAsync(int page, int pageSize, CancellationToken ct)
    {
        var totalCount = await db.Documents.CountAsync(ct);

        // Computed as long so that a very large page number cannot overflow.
        var skip = (long)(page - 1) * pageSize;
        List<DocumentResponse> items = [];
        if (skip < totalCount)
        {
            items = await db.Documents
                .AsNoTracking()
                .OrderByDescending(d => d.UploadedAtUtc)
                .ThenBy(d => d.Id)
                .Skip((int)skip)
                .Take(pageSize)
                .Select(d => new DocumentResponse(
                    d.Id, d.OriginalFileName, d.StoredFileName, d.ContentType, d.SizeBytes, d.UploadedAtUtc))
                .ToListAsync(ct);
        }

        return new PagedResponse<DocumentResponse>(items, page, pageSize, totalCount);
    }

    public async Task<DocumentResponse?> GetAsync(Guid id, CancellationToken ct)
    {
        var document = await FindForReadAsync(id, ct);
        return document is null ? null : DocumentResponse.FromEntity(document);
    }

    public async Task<DownloadResult> OpenDownloadAsync(Guid id, CancellationToken ct)
    {
        var document = await FindForReadAsync(id, ct);
        if (document is null)
        {
            return new DownloadResult.RecordNotFound();
        }

        var content = storage.OpenRead(document.StoredFileName);
        if (content is null)
        {
            logger.LogWarning(
                "File {StoredFileName} for document {DocumentId} is missing from storage",
                document.StoredFileName, document.Id);
            return new DownloadResult.FileMissing();
        }

        return new DownloadResult.Success(content, document.ContentType, document.OriginalFileName);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct)
    {
        var document = await db.Documents.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (document is null)
        {
            return false;
        }

        // Disposing the transaction without committing rolls it back.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        db.Documents.Remove(document);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return false; // Another request deleted it first.
        }

        // If this throws (locked file, permissions) the row is restored by the rollback.
        storage.Delete(document.StoredFileName);

        // Not cancellable: the file is already gone, so the row delete has to be committed.
        await transaction.CommitAsync(CancellationToken.None);
        return true;
    }

    private Task<Document?> FindForReadAsync(Guid id, CancellationToken ct) =>
        db.Documents.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, ct);

    private void TryDeleteFile(string storedFileName)
    {
        try
        {
            storage.Delete(storedFileName);
        }
        catch (Exception ex)
        {
            // Log only, so the original database error is the one that propagates.
            logger.LogError(ex, "Could not remove orphaned file {StoredFileName}", storedFileName);
        }
    }
}
