# Document Management API

C# ASP.NET Core REST API for uploading, listing, downloading and deleting documents, with SQL Server metadata and secure file storage.

---

## 1. Overview

Clients can upload a document, list documents, read one document's metadata, download its file and delete it. Metadata (original filename, stored filename, content type, size, upload time) is stored in SQL Server through Entity Framework Core. File contents are stored on disk in a configured folder, never in the database.

Key behaviour:

- Uploads are limited to 10 MB and to an allow-list of file types (PDF, DOCX, XLSX, TXT, PNG, JPG/JPEG). The file's leading bytes must match its extension.
- Files are saved under a server-generated GUID name, never the client's filename, which prevents collisions and path traversal.
- The database and the storage folder are kept consistent on upload and delete (see [Keeping the database and files consistent](#keeping-the-database-and-files-consistent)).
- All errors are returned as ProblemDetails JSON.

### Tech stack

- .NET 10 (.NET 8 is the minimum the design needs), ASP.NET Core Web API (controllers)
- Entity Framework Core 10 with SQL Server (LocalDB for development)
- Swagger / OpenAPI (Swashbuckle) for interactive docs
- xUnit, `WebApplicationFactory` and SQLite in-memory for tests

### Project structure

```
src/DocsManagement.Api/
  Controllers/   HTTP endpoints (DocumentsController)
  Services/      Business logic: upload, list, download, delete
  Storage/       IFileStorage and the local-disk implementation
  Validation/    File type rules, file validator, filename sanitiser
  Data/          EF Core DbContext and migrations
  Models/        Document entity and response DTOs
  Options/       Strongly typed configuration
  Errors/        Global exception handler and the oversized-upload filter
tests/DocsManagement.Api.Tests/
  Unit/          Validator, sanitiser and storage tests
  Integration/   End-to-end HTTP tests for every endpoint
  TestFiles.cs   Builds sample file bytes in memory
docs/
  localdb-troubleshooting.md
```

## 2. Prerequisites and setup

### Prerequisites

- [.NET SDK](https://dotnet.microsoft.com/download) 10.0.404 or a newer 10.0 SDK. The project targets `net10.0`, and `global.json` pins the SDK it was built with while allowing newer 10.0 releases. .NET 8 is the minimum the code itself needs (it uses `TimeProvider` and `IExceptionHandler`), so retargeting means changing the target framework, the `Microsoft.*` package versions and `global.json` together.
- SQL Server LocalDB, or any other SQL Server instance. See [Database configuration and setup](#3-database-configuration-and-setup).
- EF Core CLI tool, with the same major version as the target framework.

### Setup

```powershell
git clone https://github.com/jamesgabriel-github/DocumentManagement_Gabriel_James.git
cd DocumentManagement_Gabriel_James

# install the EF Core CLI (once per machine)
dotnet tool install --global dotnet-ef --version 10.*

# trust the local HTTPS development certificate (once per machine)
dotnet dev-certs https --trust

# restore packages and build the solution
dotnet build
```

## 3. Database configuration and setup

### SQL Server LocalDB

LocalDB is installed with Visual Studio's "ASP.NET and web development" workload, or with the SQL Server Express installer. Check it with:

```powershell
sqllocaldb info
```

You do not need WAMP/XAMPP or any server running: LocalDB starts automatically when the app connects.

If LocalDB reports "SQL Server process failed to start" and its `error.log` mentions *misaligned log IOs*, your disk reports a sector size larger than 4 KB, which SQL Server does not support. Follow [Fixing LocalDB on disks with sectors larger than 4 KB](docs/localdb-troubleshooting.md).

### Connection string

The connection string is in `src/DocsManagement.Api/appsettings.json`:

```json
"ConnectionStrings": {
  "DefaultConnection": "Server=(localdb)\\MSSQLLocalDB;Database=DocsManagementDb;Trusted_Connection=True;TrustServerCertificate=True"
}
```

To use another SQL Server instance, change `DefaultConnection`.

### Creating the database

The schema is defined by an EF Core migration in `src/DocsManagement.Api/Data/Migrations`. It creates the `DocsManagementDb` database with a `Documents` table, a unique index on `StoredFileName` and an index on `UploadedAtUtc`.

```powershell
dotnet ef database update --project src/DocsManagement.Api
```

When the app runs in the `Development` environment (the default for `dotnet run`), pending migrations are also applied automatically at startup, so this step is optional for local use.

### Other settings

All settings are in `src/DocsManagement.Api/appsettings.json`:

| Setting | Default | Meaning |
|---|---|---|
| `ConnectionStrings:DefaultConnection` | `Server=(localdb)\MSSQLLocalDB;Database=DocsManagementDb;...` | Database for document metadata |
| `Storage:RootPath` | `App_Data/uploads` | Folder for file contents. Relative paths are resolved from the API project folder. Created on startup. Ignored by git. |
| `Upload:MaxFileSizeBytes` | `10485760` (10 MB) | Maximum size of one uploaded file. The upload request as a whole is capped at 11 MB in `DocumentsController`, so raising this above 10 MB means raising that cap too. |

## 4. Running the application

```powershell
dotnet run --project src/DocsManagement.Api
```

The API listens on `https://localhost:7023` and `http://localhost:5151` (set in `src/DocsManagement.Api/Properties/launchSettings.json`). In Development, Swagger UI is available at:

```
https://localhost:7023/swagger
```

Use it to try every endpoint, including file upload. To run on HTTP only, use `dotnet run --project src/DocsManagement.Api --launch-profile http`.

## 5. Running automated tests

From the repository root:

```powershell
dotnet test
```

The suite contains:

- **Unit tests** (`tests/DocsManagement.Api.Tests/Unit`): file validator, filename sanitiser and local file storage, including path-safety checks.
- **Integration tests** (`tests/DocsManagement.Api.Tests/Integration`): the real HTTP pipeline for every endpoint through `WebApplicationFactory`, covering success cases, validation errors (400, 413, 415), paging, downloads, and the consistency rules for upload and delete when the database or the disk fails.

The tests use an in-memory SQLite database and a temporary storage folder, so they do not need SQL Server or LocalDB and leave nothing behind.

## 6. Implemented endpoints

| Method | Route | Description | Success | Errors |
|---|---|---|---|---|
| `POST` | `/api/documents` | Upload one file as `multipart/form-data` in the field `file` | `201 Created` + `Location` header + metadata | `400`, `413`, `415`, `500` |
| `GET` | `/api/documents?page=1&pageSize=20` | List document metadata, newest first (no file contents). `page` starts at 1; `pageSize` is 1 to 100, default 20 | `200 OK` | `400` (invalid paging), `500` |
| `GET` | `/api/documents/{id}` | Get one document's metadata | `200 OK` | `404`, `500` |
| `GET` | `/api/documents/{id}/download` | Download the file (range requests supported) | `200 OK` (file stream), `206 Partial Content` | `404` (no record, or file missing on disk), `416`, `500` |
| `DELETE` | `/api/documents/{id}` | Delete the record and its file | `204 No Content` | `404`, `500` |

Errors are returned as [RFC 7807 ProblemDetails](https://www.rfc-editor.org/rfc/rfc7807) JSON (`application/problem+json`) with a `traceId`. An upload that is not `multipart/form-data` gets `415`.

The list response has the shape `{ "items": [ ... ], "page": 1, "pageSize": 20, "totalCount": 42 }`.

### Example metadata response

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

### curl examples

```bash
# upload
curl -F "file=@report.pdf" https://localhost:7023/api/documents

# list
curl "https://localhost:7023/api/documents?page=1&pageSize=20"

# get metadata
curl https://localhost:7023/api/documents/<id>

# download (saves with the original filename)
curl -OJ https://localhost:7023/api/documents/<id>/download

# delete
curl -X DELETE https://localhost:7023/api/documents/<id>
```

### Upload validation and supported file types

Every upload is checked in this order:

| Check | Result if it fails |
|---|---|
| A file is present in the `file` field | `400 Bad Request` |
| The file is not empty | `400 Bad Request` |
| The file is at most 10 MB | `413 Payload Too Large` |
| The filename is usable after sanitising | `400 Bad Request` |
| The extension is on the allow-list | `415 Unsupported Media Type` |
| The file's first bytes match its extension | `415 Unsupported Media Type` |

| Type | Extensions | Content check |
|---|---|---|
| PDF | `.pdf` | Starts with `%PDF-` |
| Word | `.docx` | ZIP signature `PK\x03\x04` |
| Excel | `.xlsx` | ZIP signature `PK\x03\x04` |
| Text | `.txt` | No NUL bytes in the first 8 KB |
| PNG | `.png` | PNG signature `89 50 4E 47 0D 0A 1A 0A` |
| JPEG | `.jpg`, `.jpeg` | Starts with `FF D8 FF` |

## 7. Architecture, data access and file storage

### Architecture

The API is one ASP.NET Core project with folder-based layers. Each layer has one job and depends on the next one only through an interface, so every piece can be tested on its own.

```
HTTP request
   │
   ▼
DocumentsController      HTTP only: routing, model binding, status codes, ProblemDetails
   │  IDocumentService
   ▼
DocumentService          Business rules and the database/file consistency logic
   │            │            │
   │ IFileValidator  AppDbContext (EF Core)   IFileStorage
   ▼            ▼            ▼
FileValidator   SQL Server   LocalFileStorage (disk)
```

- **Controllers over minimal APIs.** The whole REST surface is readable in one class (`Controllers/DocumentsController.cs`) and maps cleanly to the brief. The controller holds no logic; it only turns service results into HTTP responses.
- **A service layer for the rules.** `Services/DocumentService.cs` owns upload, list, get, download and delete, including the order of database and file operations. Keeping this out of the controller keeps HTTP concerns and business rules apart.
- **Result objects for expected outcomes.** "Invalid file", "not found" and "file missing on disk" are normal outcomes, returned as small result types (`Services/Results.cs`) rather than exceptions. Exceptions are reserved for real failures, which `Errors/GlobalExceptionHandler.cs` turns into a `500` ProblemDetails without leaking internal details.
- **ProblemDetails everywhere.** Every error is `application/problem+json` with a `traceId`, so clients get one consistent, machine-readable error format.
- **Validation as its own component.** `Validation/FileValidator.cs` checks presence, size, filename, extension allow-list and magic bytes, and returns the status code to use (`400`, `413` or `415`).
- **Dependency injection and options.** Everything is registered in `Program.cs`. Settings are bound to typed options classes (`StorageOptions`, `UploadOptions`). `TimeProvider` is injected so timestamps are testable. The DbContext, validator and service are scoped (one per request); the storage class is a stateless singleton.
- **Not full Clean Architecture.** Separate projects for domain, application and infrastructure would be more ceremony than a five-endpoint API needs. The interfaces already give the same testability and replaceability.

### Data access approach

- **Entity Framework Core with SQL Server.** `Data/AppDbContext.cs` maps the `Document` entity (`Models/Document.cs`) to a `Documents` table using the Fluent API: required columns, maximum lengths, a unique index on `StoredFileName` and an index on `UploadedAtUtc` for sorting.
- **No repository layer.** `DbContext` already is a unit of work and `DbSet<T>` already is a repository. Wrapping them would add code without adding value at this size, and the service stays easy to read.
- **Migrations.** The schema is versioned as an EF Core migration (`Data/Migrations`). It is applied with `dotnet ef database update`, or automatically at startup in Development.
- **Application-generated ids.** The GUID primary key is created by the app (`ValueGeneratedNever`), because the stored filename needs it before the row exists.
- **Read queries.** List and get use `AsNoTracking()` and project straight into the response DTO, so EF does no change tracking and only fetches the needed columns. The list is ordered newest first, with the id as a tie-breaker so paging is stable.
- **Transactions.** Delete runs inside a database transaction so the row can be restored if deleting the file fails (see below).
- **UTC timestamps.** A value converter marks dates read back from the database as UTC. Timestamps are `DateTime` because SQLite, used in the tests, cannot order by `DateTimeOffset`.

### File storage approach

File contents live on disk in `Storage:RootPath` (`App_Data/uploads` by default), never in the database. This keeps the database small and lets downloads be streamed straight from disk.

- **Behind `IFileStorage`.** `Storage/LocalFileStorage.cs` is the only class that builds file paths or touches the disk. It can be faked in tests and replaced with Azure Blob Storage or S3 without changing the service.
- **GUID filenames.** Files are saved as `{documentId}{extension}`, for example `3f2c5b0e8a414c1e9d7a0a3b1c2d4e5f.pdf`. The client's filename never reaches a path, which rules out collisions and path traversal.
- **Path checks.** Before any read, write or delete, the stored name must match a strict pattern (32 hex characters, a dot and a short extension), and the resolved full path must still be inside the storage root.
- **No overwrites.** Files are created with `FileMode.CreateNew`, so an existing file can never be replaced. A partially written file is deleted if the copy fails.
- **Safe original filenames.** The client's filename is sanitised (directory parts, control and invalid characters removed, length limited) and is only used for display and the download's `Content-Disposition` header.
- **Server-derived content type.** The stored and served content type comes from the validated extension. The client's `Content-Type` is ignored. Downloads send `X-Content-Type-Options: nosniff` and support range requests.
- **10 MB enforced twice.** Request size limits on the upload endpoint stop huge bodies early, and the validator checks the exact file length. Both return `413`.

#### Keeping the database and files consistent

- **Upload:** the file is written first, then the metadata row. If saving the row fails, the file is deleted and the client gets a `500`. A file without a row is invisible to clients, while a row without a file would be a broken record, so this order is the safer one.
- **Delete:** the row is deleted inside a database transaction, then the file is deleted, then the transaction is committed. If the file can't be deleted (locked, no permission), the transaction rolls back, both the row and the file remain, and the client gets a `500` and can retry. A file that is already missing counts as deleted.
- Once a file has been written or deleted, the step that finishes the job (saving the new row, or committing the delete) is not cancelled if the client disconnects.
- If two requests delete the same document at once, one gets `204` and the other `404`.

## 8. Known limitations, assumptions and incomplete requirements

### Incomplete requirements

None. All five endpoints, the 10 MB limit, safe filenames, path traversal protection, SQL Server metadata storage, disk file storage and database/file consistency on upload and delete are implemented and covered by tests.

### Assumptions

- Supported types are PDF, DOCX, XLSX, TXT, PNG and JPG/JPEG. Everything else is rejected with `415`.
- The client's `Content-Type` for a file is ignored; the server derives it from the validated extension.
- 10 MB means 10 × 1024 × 1024 = 10,485,760 bytes.
- One file per upload request, sent in the form field `file`.
- A `.txt` file is accepted if it has no NUL bytes in its first 8 KB.
- The stored file keeps the validated extension in lowercase (`.jpeg` stays `.jpeg`).
- Uploading the same content twice creates two separate documents.
- An id that is not a valid GUID returns `404`.
- A record whose file is missing returns `404` with the title "Document file not found" on download, and can still be deleted.
- Delete is permanent (no soft delete or recycle bin).
- No authentication or authorization, as stated in the brief.

### Known limitations

- **Two size limits to keep in step.** The upload request is capped at 11 MB by a constant in `DocumentsController`, while the 10 MB file limit is configurable. Raising `Upload:MaxFileSizeBytes` above about 11 MB also needs that constant raised.
- **DOCX and XLSX are only checked as ZIP files.** Content validation reads the leading "magic bytes"; it is not a full format parser, so any ZIP renamed to `.docx` or `.xlsx` is accepted.
- **No virus scanning** of uploaded files.
- **Local disk storage doesn't scale out.** Several API instances would each have their own folder. A shared store (Azure Blob Storage, S3) would be needed, and can be added as another `IFileStorage`.
- **LocalDB is for Windows development only.** Production or another OS needs a full SQL Server instance and its own connection string.
- **Orphan files after a crash.** If the process stops between writing a file and saving its row, the file stays on disk. It is harmless (no row points to it), but there is no cleanup job yet. Likewise, if the delete commit fails after the file was removed, a row without a file remains; downloading it returns `404` and deleting it again removes the row.
- **Tests run on SQLite, not SQL Server.** The integration tests use a real relational database with transactions, but SQL Server–specific behaviour and the migration itself are not exercised by them.
- **Migrations run automatically only in Development.** Other environments need `dotnet ef database update` as a deployment step.
- **Uploads are buffered by ASP.NET Core** before validation rather than streamed, which is fine for 10 MB files but not for very large ones.

### Possible improvements

- Background job to remove orphan files
- Virus scanning of uploads
- Azure Blob Storage or S3 implementation of `IFileStorage`
- Streaming uploads for large files
- SHA-256 checksums for integrity checks and duplicate detection
- Authentication, authorization and rate limiting
- Soft delete with a retention period
- Docker Compose setup with SQL Server

## 9. AI-Assisted Development

I used Claude throughout this project. I started with Claude Desktop (Opus) to break down the requirements and write an implementation guide. Its first plan went well beyond what the assignment asked for, with things like authentication, folders and document versioning, so I pulled it back to the simplest design that still covered every requirement. Once I was happy with the guide, I gave it to Claude Code in VS Code to build the project. I also used Claude to help with the README and to walk me through the finished code.

After it was built, I went through the whole codebase: how a request flows through the app, the controller and service, how files are stored and named, filename validation, the DbContext and entity, error handling, startup and configuration, and the tests. Along the way I made a few changes myself, such as setting .NET 8 as the minimum version instead of locking the project to it, and reorganizing the README.

There are a few areas I'm less confident about. For .docx and .xlsx files, the validation only checks that the file is a ZIP, not that it's a real Office document. The overall request size limit is hard-coded, while the 10 MB file limit comes from config, so the two could drift apart. If the app crashed right after saving a file but before saving its database record, that file would be left behind. And the tests run on an in-memory SQLite database rather than SQL Server, so anything specific to SQL Server isn't tested.
