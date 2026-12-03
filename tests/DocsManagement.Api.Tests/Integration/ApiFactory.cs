using DocsManagement.Api.Data;
using DocsManagement.Api.Options;
using DocsManagement.Api.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DocsManagement.Api.Tests.Integration;

/// <summary>The real API with SQLite in-memory instead of SQL Server and a temporary storage folder.</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    // An in-memory SQLite database lives only while its connection is open.
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public string StorageRoot { get; } =
        Path.Combine(Path.GetTempPath(), "docs-tests", Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Storage:RootPath", StorageRoot);
        builder.ConfigureLogging(logging => logging.ClearProviders());

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(o => o.UseSqlite(_connection));
        });
    }

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        using var scope = CreateDbScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreatedAsync();
    }

    public IServiceScope CreateDbScope() => Services.CreateScope();

    /// <summary>A real disk storage on the same folder, for fakes to delegate to.</summary>
    public IFileStorage CreateDiskStorage() => new LocalFileStorage(
        Microsoft.Extensions.Options.Options.Create(new StorageOptions { RootPath = StorageRoot }),
        NullLogger<LocalFileStorage>.Instance);

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        await _connection.DisposeAsync();

        if (Directory.Exists(StorageRoot))
        {
            Directory.Delete(StorageRoot, recursive: true);
        }
    }
}
