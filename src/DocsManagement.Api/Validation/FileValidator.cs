using System.Globalization;
using DocsManagement.Api.Options;
using Microsoft.Extensions.Options;

namespace DocsManagement.Api.Validation;

public sealed class FileValidator(IOptions<UploadOptions> options) : IFileValidator
{
    private const int InspectedBytes = 8 * 1024;

    private readonly long _maxFileSizeBytes = options.Value.MaxFileSizeBytes;

    public async Task<FileValidationResult> ValidateAsync(IFormFile? file, CancellationToken ct)
    {
        if (file is null)
        {
            return BadRequest("A file must be provided in the 'file' form field.");
        }

        if (file.Length <= 0)
        {
            return BadRequest("The uploaded file is empty.");
        }

        if (file.Length > _maxFileSizeBytes)
        {
            var maxMegabytes = (_maxFileSizeBytes / (1024d * 1024d)).ToString("0.##", CultureInfo.InvariantCulture);
            return new FileValidationResult.Invalid(
                StatusCodes.Status413PayloadTooLarge,
                "File too large",
                $"The file exceeds the maximum allowed size of {maxMegabytes} MB.");
        }

        var fileName = FileNameSanitizer.Sanitize(file.FileName);
        if (fileName is null)
        {
            return BadRequest("The file name is invalid.");
        }

        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (!FileTypeDefinitions.ByExtension.TryGetValue(extension, out var fileType))
        {
            var problem = extension.Length == 0
                ? "Files without an extension are not supported."
                : $"File type '{extension}' is not supported.";
            return Unsupported($"{problem} Allowed: {FileTypeDefinitions.AllowedExtensions}.");
        }

        if (!await ContentMatchesAsync(file, fileType, ct))
        {
            return Unsupported($"The file content does not match its '{extension}' extension.");
        }

        return new FileValidationResult.Valid(fileName, extension, fileType.ContentType);
    }

    private static async Task<bool> ContentMatchesAsync(IFormFile file, FileTypeDefinition fileType, CancellationToken ct)
    {
        var buffer = new byte[InspectedBytes];
        await using var stream = file.OpenReadStream();
        var read = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct);
        var head = buffer.AsSpan(0, read);

        // Plain text has no signature; a NUL byte is a strong sign of binary content.
        return fileType.Signature is null
            ? !head.Contains((byte)0)
            : head.StartsWith(fileType.Signature);
    }

    private static FileValidationResult.Invalid BadRequest(string detail) =>
        new(StatusCodes.Status400BadRequest, "Invalid file", detail);

    private static FileValidationResult.Invalid Unsupported(string detail) =>
        new(StatusCodes.Status415UnsupportedMediaType, "Unsupported file type", detail);
}
