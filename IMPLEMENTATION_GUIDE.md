# Implementation Guide: Document Management API

This guide is the complete spec and build plan for a technical assessment. Whoever implements it (a person or an AI coding agent) should be able to work from this file alone. Work through the phases in order. Each phase ends with a **Done when** list; run `dotnet build` and `dotnet test` and confirm every item before moving on.

---

## 0. The brief (summary)

Build a RESTful API that lets clients upload, list, inspect, download and delete documents.

- **Metadata** lives in a relational database (SQL Server).
- **File contents** live on disk in a configured storage folder, never in the database.
- Language C#, framework ASP.NET Core, data access of our choice.
- No authentication or authorization.
- Prioritise correctness, clarity, maintainability and a solution sized to the assignment. Every decision must be explainable.

| # | Method & route | Purpose |
|---|---|---|
| 4.1 | `POST /api/documents` | Upload one file (multipart/form-data) |
| 4.2 | `GET /api/documents` | List document metadata (no file contents) |
| 4.3 | `GET /api/documents/{id}` | Get one document's metadata |
| 4.4 | `GET /api/documents/{id}/download` | Download the stored file |
| 4.5 | `DELETE /api/documents/{id}` | Delete the record and its file |

Required safeguards: 10 MB maximum per file; validate inputs and files; reject unsupported uploads; never use user-supplied filenames as filesystem paths; prevent filename collisions and path traversal; correct status codes with useful error bodies; document assumptions about file types and validation.

---

## 1. Decisions at a glance

These are fixed. Do not substitute alternatives.

| Area | Decision | Why (for the README) |
|---|---|---|
| Runtime | **.NET 8 or newer** (the newest SDK installed that is ≥ 8), ASP.NET Core Web API with **controllers** | .NET 8 is the minimum because the design uses `TimeProvider` and `IExceptionHandler`, both added in .NET 8. Controllers make the REST surface easy to read and explain. |
| Data access | EF Core (same major version as the target framework) + `Microsoft.EntityFrameworkCore.SqlServer`, code-first migrations | Standard, minimal boilerplate, migrations make schema reproducible. No repository layer on top: `DbContext` already is a unit of work + repository. |
| Database | SQL Server **LocalDB** for development | Ships with Visual Studio, nothing to start manually. Any SQL Server works by changing the connection string. |
| Structure | One API project with folders (Controllers, Services, Storage, Validation, Data, Models, Errors) + one test project | Clear separation of concerns without Clean Architecture ceremony for a 5-endpoint API. |
| File storage | `IFileStorage` interface, `LocalFileStorage` implementation | Isolates disk I/O, makes it testable, and allows swapping to blob storage later. |
| Stored filename | `{documentId:N}{ext}` (e.g. `3f2c...9a.pdf`), lowercase extension from the allow-list | GUIDs make collisions practically impossible, and no user input reaches the path. |
| Path safety | Resolve full path and verify it stays inside the storage root; open with `FileMode.CreateNew` | Defence in depth against traversal and accidental overwrite. |
| Validation | Size ≤ 10 MB, non-empty, extension allow-list, **magic-byte (signature) check**, sanitised original name | The client's `Content-Type` and filename can't be trusted. |
| Content type | Stored content type is **derived on the server from the validated extension**, not taken from the client | Prevents a client lying about the type. |
| Errors | RFC 7807 **ProblemDetails** for every error, plus a global `IExceptionHandler` for unexpected errors | Consistent, machine-readable errors; no stack traces leak. |
| Expected failures | Services return result objects, not exceptions | Exceptions are for the unexpected; "not found" and "invalid file" are normal outcomes. |
| Consistency | Upload: file first, then DB, delete file if DB fails. Delete: DB delete inside a transaction, delete file, then commit | Explained in section 8. |
| Time | `TimeProvider` injected, timestamps stored as UTC `DateTime` | Testable; SQLite (used in tests) can't order `DateTimeOffset`. |
| Docs | Swagger UI in Development | Easy manual testing for reviewers. |
| Tests | xUnit, unit tests + integration tests via `WebApplicationFactory` with **SQLite in-memory** and a temp storage folder | Real HTTP pipeline and real relational behaviour (transactions) without needing SQL Server in CI. |

---

## 2. Prerequisites (check first)

Run in a terminal in `D:\DocsManagementAPI`:

```powershell
dotnet --list-sdks        # need at least one SDK with major version 8 or higher
sqllocaldb info           # should list MSSQLLocalDB
```

**Choose the target version.** .NET 8 is the minimum, not a fixed requirement. From `dotnet --list-sdks`, pick the **highest major version that is 8 or later** and call it `<MAJOR>` (e.g. `8`, `9`, `10`). Then use it consistently everywhere below:

| Placeholder | Example for .NET 8 | Example for .NET 9 | Example for .NET 10 |
|---|---|---|---|
| Target framework `net<MAJOR>.0` | `net8.0` | `net9.0` | `net10.0` |
| EF Core / ASP.NET packages `<MAJOR>.0.*` | `8.0.*` | `9.0.*` | `10.0.*` |
| `dotnet-ef` tool `<MAJOR>.*` | `8.*` | `9.*` | `10.*` |

Rules: all `Microsoft.EntityFrameworkCore.*` and `Microsoft.AspNetCore.*` packages and the `dotnet-ef` tool must share the target's major version (mixing majors causes build or runtime errors). Prefer a released (non-preview) SDK. Tell the user which version you picked.

- If no SDK with major version 8 or later is listed, **stop and ask the user** to install one (https://dotnet.microsoft.com/download; .NET 8 or any newer release is fine).
- If `sqllocaldb` is not found, **stop and ask the user** to install LocalDB (Visual Studio Installer → "ASP.NET and web development" workload, or the SQL Server Express installer → "LocalDB"). Build and tests do not need it, so you may continue phases 3 to 9 and only defer running migrations.
- Install the EF CLI tool if `dotnet ef --version` fails:

```powershell
dotnet tool install --global dotnet-ef --version <MAJOR>.*
```

If `dotnet-ef` is already installed with a different major version, run `dotnet tool update --global dotnet-ef --version <MAJOR>.*`.

Pin a `global.json` so the build always uses the chosen SDK, even if other SDKs are installed:

```powershell
dotnet new globaljson --sdk-version <the full SDK version you chose, e.g. 8.0.404> --roll-forward latestFeature
```

---

## 3. Phase 1: Solution scaffold

```powershell
cd D:\DocsManagementAPI
git init
dotnet new gitignore
dotnet new sln -n DocsManagementAPI
dotnet new webapi -n DocsManagement.Api -o src/DocsManagement.Api --framework net<MAJOR>.0 --use-controllers
dotnet new xunit -n DocsManagement.Api.Tests -o tests/DocsManagement.Api.Tests --framework net<MAJOR>.0
dotnet sln add src/DocsManagement.Api tests/DocsManagement.Api.Tests
dotnet add tests/DocsManagement.Api.Tests reference src/DocsManagement.Api
```

Packages (use the latest **`<MAJOR>.0.x`** patch, matching the target framework):

```powershell
dotnet add src/DocsManagement.Api package Microsoft.EntityFrameworkCore.SqlServer --version <MAJOR>.0.*
dotnet add src/DocsManagement.Api package Microsoft.EntityFrameworkCore.Design --version <MAJOR>.0.*

dotnet add tests/DocsManagement.Api.Tests package Microsoft.AspNetCore.Mvc.Testing --version <MAJOR>.0.*
dotnet add tests/DocsManagement.Api.Tests package Microsoft.EntityFrameworkCore.Sqlite --version <MAJOR>.0.*
```

Swagger UI: the .NET 8 template already includes `Swashbuckle.AspNetCore`; keep it. From .NET 9 the template uses `Microsoft.AspNetCore.OpenApi` instead and has no Swagger UI, so add it yourself:

```powershell
dotnet add src/DocsManagement.Api package Swashbuckle.AspNetCore   # latest stable, only if not already referenced
```

Either way, wire it up with `AddSwaggerGen()` / `UseSwagger()` / `UseSwaggerUI()` as in section 9, and remove the template's `AddOpenApi()` / `MapOpenApi()` calls if present so there is only one OpenAPI setup.

Notes for newer SDKs: `dotnet new sln` may create a `.slnx` file instead of `.sln` (both are fine). If the generated `Program.cs` already makes `Program` accessible to tests, the `public partial class Program { }` line below is still harmless.

Delete the template's `WeatherForecast` controller and model.

Add to `.gitignore`:

```
# Uploaded files
**/App_Data/
```

Make `Program` visible to the test project by adding this line at the bottom of `Program.cs`:

```csharp
public partial class Program { }
```

Target folder layout (create folders as you go):

```
DocsManagementAPI/
├─ CLAUDE.md
├─ IMPLEMENTATION_GUIDE.md
├─ README.md        (already exists: update, never overwrite)
├─ global.json
├─ DocsManagementAPI.sln (or .slnx)
├─ src/DocsManagement.Api/
│  ├─ Controllers/DocumentsController.cs
│  ├─ Data/AppDbContext.cs
│  ├─ Data/Migrations/...
│  ├─ Errors/GlobalExceptionHandler.cs
│  ├─ Models/Document.cs                 (entity)
│  ├─ Models/Dtos/DocumentResponse.cs
│  ├─ Models/Dtos/PagedResponse.cs
│  ├─ Options/StorageOptions.cs
│  ├─ Options/UploadOptions.cs
│  ├─ Services/IDocumentService.cs
│  ├─ Services/DocumentService.cs
│  ├─ Services/Results.cs                (UploadResult, DownloadResult, ...)
│  ├─ Storage/IFileStorage.cs
│  ├─ Storage/LocalFileStorage.cs
│  ├─ Validation/FileTypeDefinitions.cs
│  ├─ Validation/IFileValidator.cs
│  ├─ Validation/FileValidator.cs
│  ├─ Validation/FileNameSanitizer.cs
│  ├─ Program.cs
│  └─ appsettings.json
└─ tests/DocsManagement.Api.Tests/
   ├─ Unit/FileValidatorTests.cs
   ├─ Unit/FileNameSanitizerTests.cs
   ├─ Unit/LocalFileStorageTests.cs
   ├─ Integration/ApiFactory.cs
   ├─ Integration/DocumentsEndpointsTests.cs
   └─ TestFiles.cs                        (helpers that build valid/invalid file bytes)
```

**Done when**
- [ ] `dotnet build` succeeds for the solution.
- [ ] `dotnet test` runs (the template test passes or is deleted).
- [ ] No WeatherForecast code remains.

---

## 4. Phase 2: Configuration and options

`appsettings.json`:

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Server=(localdb)\\MSSQLLocalDB;Database=DocsManagementDb;Trusted_Connection=True;TrustServerCertificate=True"
  },
  "Storage": {
    "RootPath": "App_Data/uploads"
  },
  "Upload": {
    "MaxFileSizeBytes": 10485760
  },
  "Logging": { "LogLevel": { "Default": "Information", "Microsoft.AspNetCore": "Warning" } },
  "AllowedHosts": "*"
}
```

- `StorageOptions { string RootPath }`. A relative path is resolved against `IWebHostEnvironment.ContentRootPath`. Absolute paths are used as is.
- `UploadOptions { long MaxFileSizeBytes = 10 * 1024 * 1024 }`.
- Bind both with `builder.Services.Configure<T>(builder.Configuration.GetSection(...))`.
- At startup, resolve the storage root to a full path and `Directory.CreateDirectory` it.

**Done when**
- [ ] The app starts and creates `src/DocsManagement.Api/App_Data/uploads` on first run.

---

## 5. Phase 3: Entity, DbContext, migration

### Entity `Document`

| Property | Type | DB constraints | Notes |
|---|---|---|---|
| `Id` | `Guid` | PK | Generated by the service with `Guid.NewGuid()` (not by the DB), so the same value can name the file before the row exists. |
| `OriginalFileName` | `string` | required, max 255 | Sanitised client filename, for display and `Content-Disposition` only. |
| `StoredFileName` | `string` | required, max 100, **unique index** | `{Id:N}{ext}`. Only this value is ever used to build a path. |
| `ContentType` | `string` | required, max 100 | Server-derived MIME type. |
| `SizeBytes` | `long` | required | |
| `UploadedAtUtc` | `DateTime` | required, indexed | Always UTC (from `TimeProvider.GetUtcNow().UtcDateTime`). |

Configure it in `AppDbContext.OnModelCreating` with the Fluent API (table name `Documents`). When reading `UploadedAtUtc` back, make sure it is returned with `DateTimeKind.Utc` (use a value converter: `v => DateTime.SpecifyKind(v, DateTimeKind.Utc)`), so the JSON ends in `Z`.

### Registration

```csharp
builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));
```

### Migration

```powershell
dotnet ef migrations add InitialCreate --project src/DocsManagement.Api --output-dir Data/Migrations
dotnet ef database update --project src/DocsManagement.Api
```

Also apply migrations automatically on startup **only when the environment is `Development`** (`db.Database.Migrate()` in a scope), so a reviewer can just `dotnet run`. Never do this in the `Testing` environment (the tests use `EnsureCreated` on SQLite).

**Done when**
- [ ] The migration exists under `Data/Migrations`.
- [ ] `dotnet ef database update` creates `DocsManagementDb` with a `Documents` table and the unique index on `StoredFileName` (skip if LocalDB is unavailable and say so).

---

## 6. Phase 4: File type rules and validation

### Supported types (allow-list)

Define these in one place, `FileTypeDefinitions`, as a dictionary keyed by lowercase extension.

| Extension | Stored content type | Signature check (first bytes) |
|---|---|---|
| `.pdf` | `application/pdf` | `25 50 44 46 2D` (`%PDF-`) |
| `.png` | `image/png` | `89 50 4E 47 0D 0A 1A 0A` |
| `.jpg`, `.jpeg` | `image/jpeg` | `FF D8 FF` |
| `.docx` | `application/vnd.openxmlformats-officedocument.wordprocessingml.document` | `50 4B 03 04` (ZIP) |
| `.xlsx` | `application/vnd.openxmlformats-officedocument.spreadsheetml.sheet` | `50 4B 03 04` (ZIP) |
| `.txt` | `text/plain` | No signature. Reject if the first 8 KB contain a NUL (`0x00`) byte, which is a strong sign of binary content. |

Normalise `.jpeg` to stored extension `.jpg` or keep `.jpeg`; either is fine, but be consistent.

### `FileNameSanitizer`

`string? Sanitize(string? rawFileName)`:
1. Return `null` if null/whitespace.
2. Take `Path.GetFileName(raw)` **after** replacing `\` with `/` (so `..\..\evil.pdf` and `../../evil.pdf` both become `evil.pdf` on any OS).
3. Remove control characters and characters from `Path.GetInvalidFileNameChars()` plus `"<>:|?*`.
4. Trim spaces and dots from the ends.
5. If longer than 255 characters, shorten the name part and keep the extension.
6. Return `null` if nothing is left.

The sanitised name is only for display and the download header. It is **never** used in a path.

### `IFileValidator`

```csharp
public interface IFileValidator
{
    Task<FileValidationResult> ValidateAsync(IFormFile? file, CancellationToken ct);
}
```

`FileValidationResult` holds either success (with the sanitised original name, the normalised extension and the server content type) or a failure (HTTP status, title, detail). Checks, in this order:

| # | Check | Failure status | Example detail |
|---|---|---|---|
| 1 | File present (`file` not null) | 400 | `A file must be provided in the 'file' form field.` |
| 2 | `Length > 0` | 400 | `The uploaded file is empty.` |
| 3 | `Length <= MaxFileSizeBytes` | **413** | `The file exceeds the maximum allowed size of 10 MB.` |
| 4 | Sanitised filename not null | 400 | `The file name is invalid.` |
| 5 | Extension present and in allow-list | **415** | `File type '.exe' is not supported. Allowed: .pdf, .docx, .xlsx, .txt, .png, .jpg, .jpeg.` |
| 6 | Content signature matches the extension | **415** | `The file content does not match its '.pdf' extension.` |

Read the signature with `file.OpenReadStream()` (read up to 8 KB, handle short reads). Do not trust `file.ContentType`.

**Done when** (unit tests in `FileValidatorTests` / `FileNameSanitizerTests`)
- [ ] Valid PDF/PNG/JPG/DOCX/XLSX/TXT samples pass and get the right content type.
- [ ] Null file → 400; empty file → 400; 10 MB + 1 byte → 413; exactly 10 MB → passes the size check.
- [ ] `.exe`, no extension, and `.pdf.exe` → 415.
- [ ] A `.pdf` whose bytes are PNG → 415; a `.txt` with NUL bytes → 415.
- [ ] Extension matching is case-insensitive (`REPORT.PDF` is accepted).
- [ ] Sanitizer: `../../etc/passwd` → `passwd`; `..\..\a.pdf` → `a.pdf`; `   ` → null; a 300-char name → ≤ 255 chars keeping its extension.

---

## 7. Phase 5: File storage

```csharp
public interface IFileStorage
{
    Task SaveAsync(string storedFileName, Stream content, CancellationToken ct);
    Stream? OpenRead(string storedFileName);          // null if the file does not exist
    bool Exists(string storedFileName);
    void Delete(string storedFileName);               // no-op if the file does not exist
}
```

`LocalFileStorage` (registered as a **singleton**):
- Computes the full storage root once: `Path.GetFullPath(root)` and ensures it ends with a directory separator.
- `GetSafePath(storedFileName)`:
  1. Reject (throw `ArgumentException`) unless the name matches `^[a-f0-9]{32}\.[a-z0-9]{1,10}$`.
  2. `var full = Path.GetFullPath(Path.Combine(root, storedFileName));`
  3. Throw `UnauthorizedAccessException` unless `full.StartsWith(root, StringComparison.OrdinalIgnoreCase)`.
- `SaveAsync` opens with `FileMode.CreateNew`, `FileAccess.Write`, `FileShare.None`, async, and copies the stream. If the copy fails, delete the partial file and rethrow.
- `OpenRead` returns a `FileStream` with `FileOptions.Asynchronous | FileOptions.SequentialScan`, or `null` when missing (catch `FileNotFoundException` / `DirectoryNotFoundException` too, for the race where the file disappears after `Exists`).
- `Delete` uses `File.Delete` (which is already a no-op when the file is missing). Let real I/O errors (locked file, permissions) propagate.

**Done when** (unit tests in `LocalFileStorageTests`, using a temp directory cleaned up in `Dispose`)
- [ ] Save, then OpenRead returns the same bytes.
- [ ] Saving the same name twice throws `IOException` (no overwrite).
- [ ] Names like `../x.pdf`, `..\\x.pdf`, `C:\\x.pdf`, `abc.pdf` are rejected.
- [ ] `OpenRead` / `Exists` on a missing file return null / false; `Delete` on a missing file does not throw.

---

## 8. Phase 6: Document service and consistency rules

```csharp
public interface IDocumentService
{
    Task<UploadResult> UploadAsync(IFormFile? file, CancellationToken ct);
    Task<PagedResponse<DocumentResponse>> ListAsync(int page, int pageSize, CancellationToken ct);
    Task<DocumentResponse?> GetAsync(Guid id, CancellationToken ct);
    Task<DownloadResult> OpenDownloadAsync(Guid id, CancellationToken ct);
    Task<bool> DeleteAsync(Guid id, CancellationToken ct);   // false = not found
}
```

Register `DocumentService` and `FileValidator` as **scoped**, and `TimeProvider.System` as a singleton.

`DownloadResult` has three outcomes: `Success(Stream, contentType, fileName)`, `RecordNotFound`, `FileMissing`.

### Upload algorithm

1. `validator.ValidateAsync(file)`. On failure return the failure (no file written, no row written).
2. `id = Guid.NewGuid()`, `storedFileName = $"{id:N}{ext}"`.
3. `storage.SaveAsync(storedFileName, file.OpenReadStream())`.
4. Add the `Document` entity and `SaveChangesAsync`.
5. If step 4 throws: log the error, `storage.Delete(storedFileName)` inside its own try/catch (log, don't mask the original error), then rethrow so the global handler returns 500.
6. Return success with the `DocumentResponse`.

Why file first: a file without a row is invisible to clients and harmless (just disk usage), while a row without a file is a broken record clients can see. On the rare crash between steps 3 and 4 an orphan file remains; note "orphan file cleanup job" as future work in the README.

### Delete algorithm

1. Find the document. If none, return `false`.
2. `await using var tx = await db.Database.BeginTransactionAsync(ct);`
3. Remove the entity and `SaveChangesAsync` (the row is deleted but not yet committed).
4. `storage.Delete(storedFileName)`. A missing file counts as success (already gone).
5. `await tx.CommitAsync(ct)`.
6. If step 4 throws (locked file, permissions): roll back (disposing the transaction does it) and rethrow, so the row and file both stay and the client gets a 500 and can retry. Nothing is left inconsistent.
7. If step 3 throws `DbUpdateConcurrencyException` (another request deleted it first), return `false` → 404.

Residual risk to document in the README: if the commit itself fails after the file was deleted, a row remains whose file is gone. The download endpoint already reports that clearly (see 4.4), and a repeated DELETE removes the row because a missing file counts as deleted, so the system can recover.

### Mapping

`DocumentResponse` (returned by POST, GET list items, GET by id):

```json
{
  "id": "3f2c5b0e-8a41-4c1e-9d7a-0a3b1c2d4e5f",
  "originalFileName": "report.pdf",
  "storedFileName": "3f2c5b0e8a414c1e9d7a0a3b1c2d4e5f.pdf",
  "contentType": "application/pdf",
  "sizeBytes": 48213,
  "uploadedAtUtc": "2026-12-03T09:15:22.123Z",
  "downloadUrl": "/api/documents/3f2c5b0e-8a41-4c1e-9d7a-0a3b1c2d4e5f/download"
}
```

Use `AsNoTracking()` for reads. Project to the DTO in the query (`Select`) for the list so file contents are never loaded (they are not in the DB anyway, but this keeps the query lean).

**Done when**
- [ ] Service compiles and is registered in DI.
- [ ] Integration tests in phase 8 cover the consistency rules (failed DB save leaves no file; failed file delete leaves the row).

---

## 9. Phase 7: Controller, errors, Program.cs

### Controller

`[ApiController]`, `[Route("api/documents")]`, `[Produces("application/json")]`. Use `{id:guid}` route constraints. Add `[ProducesResponseType]` attributes for every status code so Swagger documents them.

Upload action signature:

```csharp
[HttpPost]
[Consumes("multipart/form-data")]
[RequestSizeLimit(11 * 1024 * 1024)]                                // 10 MB file + multipart overhead
[RequestFormLimits(MultipartBodyLengthLimit = 11 * 1024 * 1024)]
public async Task<IActionResult> Upload(IFormFile? file, CancellationToken ct)
```

The form field name is **`file`**. The exact 10 MB rule is enforced by the validator (413). The 11 MB request limits stop oversized bodies early. Make `file` nullable and do the "missing file" check in the validator so the error message is ours, not the default model-binding text.

Return errors with `Problem(statusCode: ..., title: ..., detail: ...)` so they are ProblemDetails.

### Endpoint contracts and acceptance criteria

#### 4.1 `POST /api/documents`

| Case | Status | Body |
|---|---|---|
| Valid file | **201 Created**, `Location: /api/documents/{id}` | `DocumentResponse` |
| No `file` field / empty file / bad filename | 400 | ProblemDetails |
| Not multipart (e.g. JSON body) | 415 | ProblemDetails (framework default via `[Consumes]`) |
| File > 10 MB | 413 | ProblemDetails |
| Extension not allowed, or content doesn't match extension | 415 | ProblemDetails |
| Unexpected error (DB down, disk full) | 500 | ProblemDetails, no stack trace, includes `traceId` |

Acceptance:
- [ ] A valid PDF returns 201, a `Location` header that resolves via GET, and all six required metadata fields.
- [ ] A file exists in the storage root named exactly `storedFileName`, with identical bytes, and the name is not derived from the client filename.
- [ ] Uploading the same file twice gives two different ids and two different stored files.
- [ ] A filename of `../../evil.pdf` is stored as `originalFileName: "evil.pdf"` and the file lands inside the storage root.
- [ ] A client `Content-Type` of `image/png` on a real PDF still stores `application/pdf`.
- [ ] Every rejected upload leaves no row and no file behind.

#### 4.2 `GET /api/documents`

Query: `page` (default 1, min 1), `pageSize` (default 20, min 1, max 100). Order by `UploadedAtUtc` descending, then `Id`.

Response 200:

```json
{ "items": [ /* DocumentResponse */ ], "page": 1, "pageSize": 20, "totalCount": 42 }
```

Acceptance:
- [ ] Empty DB returns 200 with `items: []` and `totalCount: 0`.
- [ ] After 3 uploads, returns 3 items, newest first.
- [ ] `pageSize=2&page=2` returns the third item only.
- [ ] `page=0` or `pageSize=101` returns 400 ProblemDetails (validate in the controller).
- [ ] No file bytes in the response.

#### 4.3 `GET /api/documents/{id}`

Acceptance:
- [ ] Existing id → 200 with `DocumentResponse`.
- [ ] Unknown GUID → 404 ProblemDetails with detail `Document '{id}' was not found.`
- [ ] Non-GUID id (e.g. `/api/documents/abc`) → 404 (route constraint doesn't match). Note this in the README.

#### 4.4 `GET /api/documents/{id}/download`

Success: 200, body is the file stream, `Content-Type` = stored content type, `Content-Disposition: attachment; filename=...; filename*=UTF-8''...` using the original filename. Use `File(stream, contentType, originalFileName, enableRangeProcessing: true)`; ASP.NET Core encodes the header and disposes the stream. Add `X-Content-Type-Options: nosniff`.

| Case | Status | ProblemDetails title |
|---|---|---|
| No record | 404 | `Document not found` |
| Record exists, file missing on disk | 404 | `Document file not found`, and log a **warning** with the id and stored name (it signals an inconsistency an operator should look at) |

Acceptance:
- [ ] Downloaded bytes equal the uploaded bytes; content type and filename are correct.
- [ ] Unknown id → 404 "Document not found".
- [ ] Manually deleting the physical file then downloading → 404 "Document file not found" (distinct title from the previous case).
- [ ] A Unicode filename (e.g. `résumé.pdf`) downloads with a correct `filename*` header.

#### 4.5 `DELETE /api/documents/{id}`

Acceptance:
- [ ] Existing id → 204 No Content; the row is gone and the file is gone.
- [ ] Unknown id → 404 ProblemDetails.
- [ ] Deleting twice → 204 then 404.
- [ ] Row exists but file already missing → 204 and the row is removed.
- [ ] If file deletion throws (simulate with a fake `IFileStorage` in tests) → 500, and the row **still exists** (rollback worked).

### Global error handling

- `builder.Services.AddProblemDetails();` and customise to always include `traceId` (`options.CustomizeProblemDetails = ctx => ctx.ProblemDetails.Extensions["traceId"] = Activity.Current?.Id ?? ctx.HttpContext.TraceIdentifier;`).
- `GlobalExceptionHandler : IExceptionHandler` maps:
  - `BadHttpRequestException` with `StatusCode == 413` → 413 "Payload too large" (request body over Kestrel's limit).
  - `OperationCanceledException` when `RequestAborted` is cancelled → no body needed (client went away); log at Information.
  - Anything else → 500 "An unexpected error occurred." Log the exception at Error. Never include exception messages or stack traces in the response.
- `app.UseExceptionHandler();` and `app.UseStatusCodePages();` (so bare 404/405/415 from the framework also get ProblemDetails bodies).
- `[ApiController]` automatic 400 responses already produce `ValidationProblemDetails`; keep them.

### Program.cs order (outline)

```csharp
var builder = WebApplication.CreateBuilder(args);

// options, DbContext, TimeProvider, IFileStorage (singleton), IFileValidator, IDocumentService (scoped)
// AddControllers, AddProblemDetails, AddExceptionHandler<GlobalExceptionHandler>
// AddEndpointsApiExplorer, AddSwaggerGen

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
    // apply migrations (scope -> db.Database.Migrate())
}

app.UseHttpsRedirection();
app.MapControllers();
app.Run();

public partial class Program { }
```

Swagger: make sure the upload operation shows a file picker (an `IFormFile` parameter with `[Consumes("multipart/form-data")]` usually does this in Swashbuckle; if not, wrap it in a small `UploadDocumentRequest { IFormFile? File }` class bound with `[FromForm]`).

**Done when**
- [ ] `dotnet run --project src/DocsManagement.Api` starts, Swagger opens at `/swagger`, and all five endpoints work by hand against LocalDB.

---

## 10. Phase 8: Integration tests

### `ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime`

- `builder.UseEnvironment("Testing")`.
- Remove the SQL Server `DbContextOptions<AppDbContext>` registration and add SQLite in-memory with a **single shared open `SqliteConnection`** (in-memory SQLite lives only while the connection is open). Call `db.Database.EnsureCreated()` once.
- Override `Storage:RootPath` to a unique temp directory (`Path.Combine(Path.GetTempPath(), "docs-tests", Guid.NewGuid().ToString("N"))`); delete it on dispose.
- Expose helpers: `StorageRoot`, `CreateDbScope()`.
- Allow tests to swap in a fake `IFileStorage` via `WithWebHostBuilder(b => b.ConfigureTestServices(...))` for the failure-path tests.

### `TestFiles` helpers

Build in-memory samples instead of committing binaries: a minimal PDF (`%PDF-1.4\n...%%EOF`), PNG signature + a few bytes, `FF D8 FF E0` JPEG, `PK\x03\x04` + padding for DOCX/XLSX, UTF-8 text, and a `MultipartFormDataContent` builder that lets a test set filename and client content type.

### Required integration tests (`DocumentsEndpointsTests`)

Cover every acceptance-criteria checkbox in section 9, at minimum:

1. Upload valid PDF → 201, Location, metadata, file on disk.
2. Upload with no file → 400; empty file → 400; 10 MB + 1 byte → 413; `.exe` → 415; PNG bytes named `.pdf` → 415; JSON body → 415. For each, assert no row and no file were created.
3. Path traversal filename → stored safely inside the root, `originalFileName` sanitised.
4. Two uploads of the same file → different ids and stored names.
5. List: empty, ordering, paging, invalid paging → 400.
6. Get by id: 200, 404 for unknown GUID.
7. Download: bytes match and headers correct; unknown → 404; physical file removed → 404 "Document file not found".
8. Delete: 204 removes row and file; second delete 404; file already missing → 204.
9. Delete when `IFileStorage.Delete` throws → 500 and the row still exists.
10. Upload when the DB save fails (e.g. a fake `IFileStorage` records saves, and drop the `Documents` table or use a `SaveChangesInterceptor` that throws) → 500 and no file remains.
11. A 500 response body is ProblemDetails with `traceId` and no exception text.

**Done when**
- [ ] `dotnet test` is green with all unit and integration tests.
- [ ] Tests do not require LocalDB and leave no files behind in the temp folder.

---

## 11. Phase 9: Update README.md

**`README.md` already exists at the repository root.** It is written assuming .NET 8; replace `.NET 8` / `EF Core 8` / `8.*` with the version you actually targeted, keeping the note that .NET 8 is the minimum. **Do not overwrite or regenerate it.** Edit it in place: keep its description line, structure and wording, and only correct details that differ from what was actually built (ports, commands, file types, status codes, folder names). Remove the "Status: in development" note and every _(to confirm)_ marker once the content is verified. It must cover the sections below; add any that are missing. Write in plain language the author can defend in an interview.

1. **Overview**: what the API does, in two or three sentences.
2. **Tech stack**: .NET <MAJOR> (minimum .NET 8), ASP.NET Core Web API, EF Core <MAJOR>, SQL Server LocalDB, Swagger, xUnit.
3. **Getting started**
   - Prerequisites: .NET 8 SDK or newer, LocalDB (or any SQL Server: change `ConnectionStrings:DefaultConnection`).
   - `dotnet tool install --global dotnet-ef --version <MAJOR>.*` (matching the target framework)
   - `dotnet ef database update --project src/DocsManagement.Api` (or just run in Development, which migrates automatically)
   - `dotnet run --project src/DocsManagement.Api` → open `https://localhost:<port>/swagger`
   - `dotnet test`
4. **Configuration**: `Storage:RootPath`, `Upload:MaxFileSizeBytes`, connection string.
5. **API reference**: table of the five endpoints, status codes, sample `curl` for upload/download:
   ```bash
   curl -F "file=@report.pdf" https://localhost:7001/api/documents
   curl -OJ https://localhost:7001/api/documents/{id}/download
   ```
6. **Project structure**: the folder tree with one line per folder.
7. **Design decisions**: the "Decisions at a glance" table reasoning, in prose (why controllers, why no repository layer, why `IFileStorage`, why result objects, why GUID filenames).
8. **File storage and security**: GUID names, allow-list, signature check, server-side content type, sanitised original names, root-path check, `CreateNew`, `nosniff`, size limits at two layers.
9. **Consistency on upload and delete**: the two algorithms from section 8 and the residual risks.
10. **Assumptions** (required by the brief), at least:
    - Supported types are PDF, DOCX, XLSX, TXT, PNG, JPG/JPEG. Others are rejected with 415.
    - Validation checks the extension plus the leading "magic bytes"; it is not a full format parser or antivirus scan. DOCX/XLSX are only checked as ZIP containers.
    - TXT is accepted if it has no NUL bytes in the first 8 KB.
    - 10 MB means 10 × 1024 × 1024 bytes.
    - One file per upload request, in the form field `file`.
    - The client's `Content-Type` is ignored; the server derives it from the validated extension.
    - Duplicate content is allowed; each upload is a new document.
    - A non-GUID id returns 404.
    - A record whose file is missing returns 404 with a distinct title on download, and can still be deleted.
    - Delete is a hard delete (no soft delete or recycle bin).
    - No authentication, as stated in the brief.
11. **Possible improvements**: background job to remove orphan files, antivirus scanning, blob storage (Azure/S3) implementation of `IFileStorage`, streaming uploads for large files, auth, rate limiting, soft delete, checksums (SHA-256) for integrity/deduplication, Docker compose with SQL Server.

**Done when**
- [ ] A reviewer can clone, follow the README, and have the API running and tests passing.

---

## 12. Final checklist

- [ ] All five endpoints meet their acceptance criteria.
- [ ] `dotnet build` has no warnings that matter (nullable warnings fixed).
- [ ] `dotnet test` green.
- [ ] No user filename is ever used in a path (search the code for `OriginalFileName` and confirm it only appears in the entity, DTO mapping and `Content-Disposition`).
- [ ] No `WeatherForecast`, no unused packages, no commented-out code.
- [ ] `App_Data/` and `bin/obj` are git-ignored; no uploaded files committed.
- [ ] README complete, including assumptions.
- [ ] Final commit made.
