namespace DocsManagement.Api.Storage;

public interface IFileStorage
{
    /// <summary>Writes a new file. Throws <see cref="IOException"/> if the name already exists.</summary>
    Task SaveAsync(string storedFileName, Stream content, CancellationToken ct);

    /// <summary>Opens a file for reading, or returns null if it does not exist.</summary>
    Stream? OpenRead(string storedFileName);

    bool Exists(string storedFileName);

    /// <summary>Deletes a file. Does nothing if it does not exist.</summary>
    void Delete(string storedFileName);
}
