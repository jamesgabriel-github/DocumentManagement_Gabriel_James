namespace DocsManagement.Api.Options;

public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    /// <summary>Folder for file contents. Relative paths are resolved against the content root.</summary>
    public string RootPath { get; set; } = "App_Data/uploads";
}
