using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DocsManagement.Api.Data;
using DocsManagement.Api.Models.Dtos;
using DocsManagement.Api.Storage;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DocsManagement.Api.Tests.Integration;

public sealed class DocumentsEndpointsTests : IAsyncLifetime
{
    private const string Url = "/api/documents";
    private const int TenMegabytes = 10 * 1024 * 1024;

    private readonly ApiFactory _factory = new();
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        await _factory.InitializeAsync();
        _client = _factory.CreateClient();
    }

    public Task DisposeAsync() => ((IAsyncLifetime)_factory).DisposeAsync();

    // ---- Upload ----

    [Fact]
    public async Task Upload_valid_pdf_returns_201_with_location_and_metadata()
    {
        var response = await PostAsync(TestFiles.Pdf(), "report.pdf");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var document = await ReadAsync<DocumentResponse>(response);
        Assert.NotEqual(Guid.Empty, document.Id);
        Assert.Equal("report.pdf", document.OriginalFileName);
        Assert.Equal($"{document.Id:N}.pdf", document.StoredFileName);
        Assert.Equal("application/pdf", document.ContentType);
        Assert.Equal(TestFiles.Pdf().Length, document.SizeBytes);
        Assert.Equal(DateTimeKind.Utc, document.UploadedAtUtc.Kind);
        Assert.Equal($"{Url}/{document.Id}/download", document.DownloadUrl);

        Assert.Equal($"{Url}/{document.Id}", response.Headers.Location?.OriginalString);
        var fetched = await _client.GetFromJsonAsync<DocumentResponse>(response.Headers.Location);
        Assert.Equal(document, fetched);
    }

    [Fact]
    public async Task Upload_writes_identical_bytes_under_the_server_generated_name()
    {
        var document = await UploadAsync(TestFiles.Pdf(), "report.pdf");

        var file = Assert.Single(StoredFiles());
        Assert.Equal(document.StoredFileName, Path.GetFileName(file));
        Assert.Equal(TestFiles.Pdf(), await File.ReadAllBytesAsync(file));
    }

    [Fact]
    public async Task Uploading_the_same_file_twice_creates_two_documents()
    {
        var first = await UploadAsync(TestFiles.Pdf(), "report.pdf");
        var second = await UploadAsync(TestFiles.Pdf(), "report.pdf");

        Assert.NotEqual(first.Id, second.Id);
        Assert.NotEqual(first.StoredFileName, second.StoredFileName);
        Assert.Equal(2, StoredFiles().Length);
    }

    [Theory]
    [InlineData("../../evil.pdf")]
    [InlineData(@"..\..\evil.pdf")]
    public async Task Upload_with_a_traversal_file_name_stays_inside_the_storage_root(string fileName)
    {
        var document = await UploadAsync(TestFiles.Pdf(), fileName);

        Assert.Equal("evil.pdf", document.OriginalFileName);
        var file = Assert.Single(StoredFiles());
        Assert.Equal(Path.Combine(_factory.StorageRoot, document.StoredFileName), file);
    }

    [Fact]
    public async Task Upload_ignores_the_client_content_type()
    {
        var response = await _client.PostAsync(Url, TestFiles.Multipart(TestFiles.Pdf(), "report.pdf", "image/png"));

        var document = await ReadAsync<DocumentResponse>(response);
        Assert.Equal("application/pdf", document.ContentType);
    }

    [Fact]
    public async Task Upload_without_a_file_field_is_400()
    {
        var content = new MultipartFormDataContent { { new StringContent("value"), "other" } };

        var problem = await AssertRejectedAsync(content, HttpStatusCode.BadRequest);

        Assert.Equal("A file must be provided in the 'file' form field.", problem.Detail);
    }

    [Fact]
    public async Task Upload_of_an_empty_file_is_400() =>
        await AssertRejectedAsync(TestFiles.Multipart([], "empty.pdf"), HttpStatusCode.BadRequest);

    [Fact]
    public async Task Upload_with_an_unusable_file_name_is_400() =>
        await AssertRejectedAsync(TestFiles.Multipart(TestFiles.Pdf(), "..."), HttpStatusCode.BadRequest);

    [Fact]
    public async Task Upload_over_10_megabytes_is_413() =>
        await AssertRejectedAsync(
            TestFiles.Multipart(TestFiles.PdfOfSize(TenMegabytes + 1), "big.pdf"),
            HttpStatusCode.RequestEntityTooLarge);

    /// <summary>Runs on a real Kestrel server, because the in-memory test server has no request size limit.</summary>
    [Fact]
    public async Task Upload_over_the_request_size_limit_is_413()
    {
        var factory = new ApiFactory();
        factory.UseKestrel(0);
        try
        {
            await factory.InitializeAsync();
            using var client = factory.CreateClient();
            using var request = new HttpRequestMessage(HttpMethod.Post, Url)
            {
                Content = TestFiles.Multipart(TestFiles.PdfOfSize(20 * 1024 * 1024), "huge.pdf")
            };
            // Wait for the server's answer before sending a body it is going to refuse.
            request.Headers.ExpectContinue = true;

            var response = await client.SendAsync(request);

            await AssertProblemAsync(response, HttpStatusCode.RequestEntityTooLarge);
            Assert.Empty(Directory.GetFiles(factory.StorageRoot));
        }
        finally
        {
            await ((IAsyncLifetime)factory).DisposeAsync();
        }
    }

    [Fact]
    public async Task Upload_of_exactly_10_megabytes_is_accepted()
    {
        var document = await UploadAsync(TestFiles.PdfOfSize(TenMegabytes), "limit.pdf");

        Assert.Equal(TenMegabytes, document.SizeBytes);
    }

    [Fact]
    public async Task Upload_of_an_unsupported_extension_is_415() =>
        await AssertRejectedAsync(
            TestFiles.Multipart(TestFiles.Pdf(), "setup.exe"), HttpStatusCode.UnsupportedMediaType);

    [Fact]
    public async Task Upload_with_content_not_matching_the_extension_is_415() =>
        await AssertRejectedAsync(
            TestFiles.Multipart(TestFiles.Png(), "image.pdf"), HttpStatusCode.UnsupportedMediaType);

    [Fact]
    public async Task Upload_of_a_malformed_multipart_body_is_400()
    {
        var content = new StringContent("this is not multipart");
        content.Headers.ContentType = MediaTypeHeaderValue.Parse("multipart/form-data; boundary=abc");

        await AssertRejectedAsync(content, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Upload_of_a_json_body_is_415() =>
        await AssertRejectedAsync(
            new StringContent("{}", Encoding.UTF8, "application/json"), HttpStatusCode.UnsupportedMediaType);

    // ---- List ----

    [Fact]
    public async Task List_of_an_empty_database_returns_no_items()
    {
        var page = await _client.GetFromJsonAsync<PagedResponse<DocumentResponse>>(Url);

        Assert.NotNull(page);
        Assert.Empty(page.Items);
        Assert.Equal(0, page.TotalCount);
        Assert.Equal(1, page.Page);
        Assert.Equal(20, page.PageSize);
    }

    [Fact]
    public async Task List_returns_newest_first_and_supports_paging()
    {
        var first = await UploadAsync(TestFiles.Pdf(), "first.pdf");
        var second = await UploadAsync(TestFiles.Png(), "second.png");
        var third = await UploadAsync(TestFiles.Text(), "third.txt");

        var all = await _client.GetFromJsonAsync<PagedResponse<DocumentResponse>>(Url);
        var secondPage = await _client.GetFromJsonAsync<PagedResponse<DocumentResponse>>($"{Url}?pageSize=2&page=2");

        Assert.NotNull(all);
        Assert.Equal([third.Id, second.Id, first.Id], all.Items.Select(d => d.Id));
        Assert.Equal(3, all.TotalCount);
        Assert.All(all.Items, d => Assert.Equal(DateTimeKind.Utc, d.UploadedAtUtc.Kind));
        Assert.NotNull(secondPage);
        Assert.Equal(first.Id, Assert.Single(secondPage.Items).Id);
        Assert.Equal(3, secondPage.TotalCount);
    }

    [Fact]
    public async Task List_returns_metadata_only()
    {
        await UploadAsync(TestFiles.Text(), "notes.txt");

        using var json = JsonDocument.Parse(await _client.GetStringAsync(Url));

        var fields = json.RootElement.GetProperty("items")[0].EnumerateObject().Select(p => p.Name);
        Assert.Equal(
            ["id", "originalFileName", "storedFileName", "contentType", "sizeBytes", "uploadedAtUtc", "downloadUrl"],
            fields);
    }

    [Fact]
    public async Task List_page_beyond_the_end_is_empty()
    {
        await UploadAsync(TestFiles.Pdf(), "a.pdf");

        var page = await _client.GetFromJsonAsync<PagedResponse<DocumentResponse>>(
            $"{Url}?page={int.MaxValue}&pageSize=100");

        Assert.NotNull(page);
        Assert.Empty(page.Items);
        Assert.Equal(1, page.TotalCount);
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=101")]
    [InlineData("page=abc")]
    public async Task List_with_invalid_paging_is_400(string query)
    {
        var response = await _client.GetAsync($"{Url}?{query}");

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
    }

    // ---- Get by id ----

    [Fact]
    public async Task Get_returns_the_document()
    {
        var uploaded = await UploadAsync(TestFiles.Pdf(), "report.pdf");

        var fetched = await _client.GetFromJsonAsync<DocumentResponse>($"{Url}/{uploaded.Id}");

        Assert.Equal(uploaded, fetched);
    }

    [Fact]
    public async Task Get_of_an_unknown_id_is_404()
    {
        var id = Guid.NewGuid();

        var problem = await AssertProblemAsync(await _client.GetAsync($"{Url}/{id}"), HttpStatusCode.NotFound);

        Assert.Equal($"Document '{id}' was not found.", problem.Detail);
    }

    [Fact]
    public async Task Get_of_a_non_guid_id_is_404() =>
        await AssertProblemAsync(await _client.GetAsync($"{Url}/abc"), HttpStatusCode.NotFound);

    // ---- Download ----

    [Fact]
    public async Task Download_returns_the_bytes_and_headers()
    {
        var document = await UploadAsync(TestFiles.Png(), "picture.png");

        var response = await _client.GetAsync(document.DownloadUrl);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(TestFiles.Png(), await response.Content.ReadAsByteArrayAsync());
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("picture.png", response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
    }

    [Fact]
    public async Task Download_encodes_a_unicode_file_name()
    {
        var document = await UploadAsync(TestFiles.Pdf(), "résumé.pdf");

        var response = await _client.GetAsync(document.DownloadUrl);

        Assert.Equal("résumé.pdf", response.Content.Headers.ContentDisposition?.FileNameStar);
        var header = Assert.Single(response.Content.Headers.GetValues("Content-Disposition"));
        Assert.Contains("filename*=UTF-8''r%C3%A9sum%C3%A9.pdf", header);
    }

    [Fact]
    public async Task Download_of_an_unknown_id_is_404()
    {
        var response = await _client.GetAsync($"{Url}/{Guid.NewGuid()}/download");

        var problem = await AssertProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("Document not found", problem.Title);
    }

    [Fact]
    public async Task Download_when_the_file_is_missing_is_404_with_its_own_title()
    {
        var document = await UploadAsync(TestFiles.Pdf(), "report.pdf");
        File.Delete(Assert.Single(StoredFiles()));

        var response = await _client.GetAsync(document.DownloadUrl);

        var problem = await AssertProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("Document file not found", problem.Title);
    }

    // ---- Delete ----

    [Fact]
    public async Task Delete_removes_the_row_and_the_file()
    {
        var document = await UploadAsync(TestFiles.Pdf(), "report.pdf");

        var response = await _client.DeleteAsync($"{Url}/{document.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await CountRowsAsync());
        Assert.Empty(StoredFiles());
    }

    [Fact]
    public async Task Delete_of_an_unknown_id_is_404() =>
        await AssertProblemAsync(await _client.DeleteAsync($"{Url}/{Guid.NewGuid()}"), HttpStatusCode.NotFound);

    [Fact]
    public async Task Deleting_twice_returns_204_then_404()
    {
        var document = await UploadAsync(TestFiles.Pdf(), "report.pdf");

        var first = await _client.DeleteAsync($"{Url}/{document.Id}");
        var second = await _client.DeleteAsync($"{Url}/{document.Id}");

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, second.StatusCode);
    }

    [Fact]
    public async Task Delete_succeeds_when_the_file_is_already_missing()
    {
        var document = await UploadAsync(TestFiles.Pdf(), "report.pdf");
        File.Delete(Assert.Single(StoredFiles()));

        var response = await _client.DeleteAsync($"{Url}/{document.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await CountRowsAsync());
    }

    // ---- Consistency and error handling ----

    [Fact]
    public async Task Delete_keeps_the_row_when_the_file_cannot_be_deleted()
    {
        var document = await UploadAsync(TestFiles.Pdf(), "report.pdf");
        var storage = new SpyFileStorage(_factory.CreateDiskStorage()) { FailOnDelete = true };
        var client = CreateClient(services => UseStorage(services, storage));

        var response = await client.DeleteAsync($"{Url}/{document.Id}");

        await AssertProblemAsync(response, HttpStatusCode.InternalServerError);
        Assert.Equal(1, await CountRowsAsync());
        Assert.Single(StoredFiles());
    }

    [Fact]
    public async Task Upload_removes_the_file_when_saving_the_row_fails()
    {
        var storage = new SpyFileStorage(_factory.CreateDiskStorage());
        var client = CreateClient(services =>
        {
            UseStorage(services, storage);
            FailOnSave(services, new InvalidOperationException("secret-database-detail"));
        });

        var response = await client.PostAsync(Url, TestFiles.Multipart(TestFiles.Pdf(), "report.pdf"));

        await AssertProblemAsync(response, HttpStatusCode.InternalServerError);
        var saved = Assert.Single(storage.Saved);
        Assert.Equal(saved, Assert.Single(storage.Deleted));
        Assert.Empty(StoredFiles());
        Assert.Equal(0, await CountRowsAsync());
    }

    [Fact]
    public async Task Unexpected_errors_return_problem_details_without_internal_information()
    {
        var client = CreateClient(services =>
            FailOnSave(services, new InvalidOperationException("secret-database-detail")));

        var response = await client.PostAsync(Url, TestFiles.Multipart(TestFiles.Pdf(), "report.pdf"));

        var problem = await AssertProblemAsync(response, HttpStatusCode.InternalServerError);
        Assert.Equal("An unexpected error occurred.", problem.Title);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("secret-database-detail", body);
        Assert.DoesNotContain(nameof(InvalidOperationException), body);
        Assert.DoesNotContain("   at ", body);
    }

    [Fact]
    public async Task Delete_returns_404_when_another_request_deleted_the_row_first()
    {
        var document = await UploadAsync(TestFiles.Pdf(), "report.pdf");
        var client = CreateClient(services => FailOnSave(services, new DbUpdateConcurrencyException()));

        var response = await client.DeleteAsync($"{Url}/{document.Id}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---- Helpers ----

    private Task<HttpResponseMessage> PostAsync(byte[] content, string fileName) =>
        _client.PostAsync(Url, TestFiles.Multipart(content, fileName));

    private async Task<DocumentResponse> UploadAsync(byte[] content, string fileName)
    {
        var response = await PostAsync(content, fileName);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadAsync<DocumentResponse>(response);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        var value = await response.Content.ReadFromJsonAsync<T>();
        Assert.NotNull(value);
        return value;
    }

    private static async Task<ProblemDetails> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await ReadAsync<ProblemDetails>(response);
        Assert.Equal((int)status, problem.Status);
        Assert.True(problem.Extensions.ContainsKey("traceId"));
        return problem;
    }

    private async Task<ProblemDetails> AssertRejectedAsync(HttpContent content, HttpStatusCode status)
    {
        var problem = await AssertProblemAsync(await _client.PostAsync(Url, content), status);
        Assert.Equal(0, await CountRowsAsync());
        Assert.Empty(StoredFiles());
        return problem;
    }

    private string[] StoredFiles() => Directory.GetFiles(_factory.StorageRoot);

    private async Task<int> CountRowsAsync()
    {
        using var scope = _factory.CreateDbScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Documents.CountAsync();
    }

    private HttpClient CreateClient(Action<IServiceCollection> configure) =>
        _factory.WithWebHostBuilder(b => b.ConfigureTestServices(configure)).CreateClient();

    private static void UseStorage(IServiceCollection services, IFileStorage storage)
    {
        services.RemoveAll<IFileStorage>();
        services.AddSingleton(storage);
    }

    private static void FailOnSave(IServiceCollection services, Exception exception) =>
        services.AddDbContext<AppDbContext>(o => o.AddInterceptors(new ThrowingSaveInterceptor(exception)));

    private sealed class ThrowingSaveInterceptor(Exception exception) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            throw exception;
    }

    /// <summary>Real disk storage that records calls and can simulate a delete failure.</summary>
    private sealed class SpyFileStorage(IFileStorage inner) : IFileStorage
    {
        public List<string> Saved { get; } = [];

        public List<string> Deleted { get; } = [];

        public bool FailOnDelete { get; init; }

        public Task SaveAsync(string storedFileName, Stream content, CancellationToken ct)
        {
            Saved.Add(storedFileName);
            return inner.SaveAsync(storedFileName, content, ct);
        }

        public Stream? OpenRead(string storedFileName) => inner.OpenRead(storedFileName);

        public bool Exists(string storedFileName) => inner.Exists(storedFileName);

        public void Delete(string storedFileName)
        {
            if (FailOnDelete)
            {
                throw new IOException("Simulated locked file.");
            }

            Deleted.Add(storedFileName);
            inner.Delete(storedFileName);
        }
    }
}
