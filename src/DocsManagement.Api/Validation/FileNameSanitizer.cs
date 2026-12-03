namespace DocsManagement.Api.Validation;

/// <summary>
/// Cleans a client-supplied filename so it is safe to display and to send back in
/// Content-Disposition. The result is never used to build a filesystem path.
/// </summary>
public static class FileNameSanitizer
{
    public const int MaxLength = 255;

    // The explicit list keeps behaviour the same on every OS.
    private static readonly HashSet<char> InvalidChars = [.. Path.GetInvalidFileNameChars(), .. "\"<>:|?*"];

    public static string? Sanitize(string? rawFileName)
    {
        if (string.IsNullOrWhiteSpace(rawFileName))
        {
            return null;
        }

        var name = Path.GetFileName(rawFileName.Replace('\\', '/'));
        name = new string(name.Where(c => !char.IsControl(c) && !InvalidChars.Contains(c)).ToArray());
        name = name.Trim(' ', '.');

        if (name.Length > MaxLength)
        {
            name = Shorten(name);
        }

        return name.Length == 0 ? null : name;
    }

    private static string Shorten(string name)
    {
        var extension = Path.GetExtension(name);
        if (extension.Length >= MaxLength)
        {
            extension = string.Empty;
        }

        var keep = MaxLength - extension.Length;

        // Do not cut a surrogate pair (e.g. an emoji) in half.
        if (char.IsHighSurrogate(name[keep - 1]))
        {
            keep--;
        }

        return name[..keep] + extension;
    }
}
