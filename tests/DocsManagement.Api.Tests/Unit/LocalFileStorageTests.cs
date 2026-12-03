using DocsManagement.Api.Options;
using DocsManagement.Api.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace DocsManagement.Api.Tests.Unit;

public sealed class LocalFileStorageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "docs-tests", Guid.NewGuid().ToString("N"));
    private readonly LocalFileStorage _storage;
    private readonly string _name = $"{Guid.NewGuid():N}.pdf";

    public LocalFileStorageTests()
    {
        Directory.CreateDirectory(_root);
        _storage = new LocalFileStorage(
            Microsoft.Extensions.Options.Options.Create(new StorageOptions { RootPath = _root }),
            NullLogger<LocalFileStorage>.Instance);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Saved_file_can_be_read_back()
    {
        await SaveAsync(TestFiles.Pdf());

        Assert.True(_storage.Exists(_name));
        Assert.Equal(TestFiles.Pdf(), ReadAll());
    }

    [Fact]
    public async Task Saving_the_same_name_twice_throws_and_keeps_the_first_file()
    {
        await SaveAsync(TestFiles.Pdf());

        await Assert.ThrowsAsync<IOException>(() => SaveAsync(TestFiles.Png()));

        Assert.Equal(TestFiles.Pdf(), ReadAll());
    }

    [Fact]
    public async Task Failed_copy_leaves_no_partial_file()
    {
        await Assert.ThrowsAsync<IOException>(
            () => _storage.SaveAsync(_name, new FailingStream(), CancellationToken.None));

        Assert.False(_storage.Exists(_name));
    }

    [Theory]
    [InlineData("../x.pdf")]
    [InlineData(@"..\x.pdf")]
    [InlineData(@"C:\x.pdf")]
    [InlineData("abc.pdf")]
    [InlineData("0123456789abcdef0123456789abcdef.pdf\n")]
    [InlineData("0123456789abcdef0123456789abcdef")]
    public async Task Unsafe_names_are_rejected(string name)
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => _storage.SaveAsync(name, new MemoryStream(), CancellationToken.None));
        Assert.Throws<ArgumentException>(() => _storage.OpenRead(name));
        Assert.Throws<ArgumentException>(() => _storage.Exists(name));
        Assert.Throws<ArgumentException>(() => _storage.Delete(name));
    }

    [Fact]
    public void Missing_file_is_reported_without_errors()
    {
        Assert.Null(_storage.OpenRead(_name));
        Assert.False(_storage.Exists(_name));
        _storage.Delete(_name);
    }

    [Fact]
    public async Task Delete_removes_the_file()
    {
        await SaveAsync(TestFiles.Pdf());

        _storage.Delete(_name);

        Assert.False(_storage.Exists(_name));
    }

    private Task SaveAsync(byte[] content) =>
        _storage.SaveAsync(_name, new MemoryStream(content), CancellationToken.None);

    private byte[] ReadAll()
    {
        using var stream = _storage.OpenRead(_name);
        Assert.NotNull(stream);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private sealed class FailingStream : MemoryStream
    {
        public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken) =>
            throw new IOException("Simulated read failure.");
    }
}
