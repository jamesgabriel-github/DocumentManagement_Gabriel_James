using System.ComponentModel.DataAnnotations;
using DocsManagement.Api.Errors;
using DocsManagement.Api.Models.Dtos;
using DocsManagement.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace DocsManagement.Api.Controllers;

[ApiController]
[Route("api/documents")]
public sealed class DocumentsController(IDocumentService documents) : ControllerBase
{
    /// <summary>Room for a 10 MB file plus multipart overhead. The exact file limit is checked by the validator.</summary>
    private const int MaxRequestBytes = 11 * 1024 * 1024;

    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    [ReportOversizedForm]
    [ProducesResponseType<DocumentResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status415UnsupportedMediaType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Upload(IFormFile? file, CancellationToken ct)
    {
        return await documents.UploadAsync(file, ct) switch
        {
            UploadResult.Success success =>
                Created($"/api/documents/{success.Document.Id}", success.Document),
            UploadResult.Rejected rejected => Problem(
                statusCode: rejected.Error.StatusCode,
                title: rejected.Error.Title,
                detail: rejected.Error.Detail),
            var other => throw new InvalidOperationException($"Unknown upload result {other.GetType().Name}.")
        };
    }

    [HttpGet]
    [ProducesResponseType<PagedResponse<DocumentResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<PagedResponse<DocumentResponse>>> List(
        [FromQuery, Range(1, int.MaxValue)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 20,
        CancellationToken ct = default)
    {
        return await documents.ListAsync(page, pageSize, ct);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType<DocumentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<DocumentResponse>> GetById(Guid id, CancellationToken ct)
    {
        var document = await documents.GetAsync(id, ct);
        return document is null ? DocumentNotFound(id) : document;
    }

    [HttpGet("{id:guid}/download")]
    [ProducesResponseType<FileStreamResult>(StatusCodes.Status200OK, "application/octet-stream")]
    [ProducesResponseType(StatusCodes.Status206PartialContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status416RangeNotSatisfiable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Download(Guid id, CancellationToken ct)
    {
        switch (await documents.OpenDownloadAsync(id, ct))
        {
            case DownloadResult.Success success:
                Response.Headers.XContentTypeOptions = "nosniff";
                // ASP.NET Core encodes Content-Disposition and disposes the stream.
                return File(success.Content, success.ContentType, success.FileName, enableRangeProcessing: true);

            case DownloadResult.FileMissing:
                return Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Document file not found",
                    detail: $"The file for document '{id}' is missing from storage.");

            default:
                return DocumentNotFound(id);
        }
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        return await documents.DeleteAsync(id, ct) ? NoContent() : DocumentNotFound(id);
    }

    private ObjectResult DocumentNotFound(Guid id) => Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Document not found",
        detail: $"Document '{id}' was not found.");
}
