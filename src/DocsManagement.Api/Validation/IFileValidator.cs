namespace DocsManagement.Api.Validation;

public interface IFileValidator
{
    Task<FileValidationResult> ValidateAsync(IFormFile? file, CancellationToken ct);
}

public abstract record FileValidationResult
{
    public sealed record Valid(string OriginalFileName, string Extension, string ContentType) : FileValidationResult;

    public sealed record Invalid(int StatusCode, string Title, string Detail) : FileValidationResult;
}
