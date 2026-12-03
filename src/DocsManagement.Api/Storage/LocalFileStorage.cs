using System.Text.RegularExpressions;
using DocsManagement.Api.Options;
using Microsoft.Extensions.Options;

namespace DocsManagement.Api.Storage;

public sealed partial class LocalFileStorage : IFileStorage
{
    private const int BufferSize = 81920;

    private readonly string _root;
    private readonly ILogger<LocalFileStorage> _logger;

    public LocalFileStorage(IOptions<StorageOptions> options, ILogger<LocalFileStorage> logger)
    {
        var root = Path.GetFullPath(options.Value.RootPath);
        _root = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        _logger = logger;
    }

    public async Task SaveAsync(string storedFileName, Stream content, CancellationToken ct)
    {
        var path = GetSafePath(storedFileName);

        // CreateNew throws if the file exists, so nothing is ever overwritten. It is outside
        // the try block so that failing here can never delete the existing file.
        var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, useAsync: true);
        try
        {
            await using (target)
            {
                await content.CopyToAsync(target, ct);
            }
        }
        catch
        {
            DeletePartialFile(path);
            throw;
        }
    }

    public Stream? OpenRead(string storedFileName)
    {
        var path = GetSafePath(storedFileName);
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    public bool Exists(string storedFileName) => File.Exists(GetSafePath(storedFileName));

    public void Delete(string storedFileName)
    {
        var path = GetSafePath(storedFileName);
        try
        {
            File.Delete(path);
        }
        catch (DirectoryNotFoundException)
        {
            // The file cannot exist without its folder, so it is already gone.
        }
    }

    // \z rather than $, because $ would also accept a trailing newline.
    [GeneratedRegex(@"^[a-f0-9]{32}\.[a-z0-9]{1,10}\z")]
    private static partial Regex StoredFileNamePattern();

    private string GetSafePath(string storedFileName)
    {
        if (!StoredFileNamePattern().IsMatch(storedFileName))
        {
            throw new ArgumentException("Invalid stored file name.", nameof(storedFileName));
        }

        var fullPath = Path.GetFullPath(Path.Combine(_root, storedFileName));
        if (!fullPath.StartsWith(_root, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("The path is outside the storage root.");
        }

        return fullPath;
    }

    private void DeletePartialFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex)
        {
            // Log only, so the original copy error is the one that propagates.
            _logger.LogError(ex, "Could not delete partially written file {Path}", path);
        }
    }
}
