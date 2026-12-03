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
git clone <repo-url>
cd DocsManagementAPI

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

---

## Validation and supported file types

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

## File storage and security

- Files are saved as `{documentId}{extension}` (a GUID), never under the client's filename. This prevents collisions and path traversal.
- The full path is resolved and checked to stay inside the storage root before any read, write or delete.
- Files are created with `FileMode.CreateNew`, so an existing file can never be overwritten.
- The client's filename is sanitised (directory parts, control and invalid characters removed, length limited) and only used for display and the download's `Content-Disposition` header.
- The stored content type is derived on the server from the validated extension. The client's `Content-Type` is ignored.
- Downloads send `X-Content-Type-Options: nosniff`.
- The 10 MB limit is enforced twice: by request size limits on the endpoint (to stop huge bodies early) and by the validator (for a precise `413`).

## Keeping the database and files consistent

**Upload:** the file is written first, then the metadata row. If saving the row fails, the file is deleted and the client gets a `500`. A file without a row is invisible to clients, while a row without a file would be a broken record, so this order is the safer one.

**Delete:** the row is deleted inside a database transaction, then the file is deleted, then the transaction is committed. If the file can't be deleted (locked, no permission), the transaction rolls back, both the row and the file remain, and the client gets a `500` and can retry. A file that is already missing counts as deleted.

Once a file has been written or deleted, the step that finishes the job (saving the new row, or committing the delete) is not cancelled if the client disconnects.

If two requests delete the same document at once, one gets `204` and the other `404`.

**Remaining edge cases:** if the process crashes between writing a file and saving its row, an orphan file stays on disk (harmless, and a cleanup job could remove it). If the commit fails after the file was deleted, a row without a file remains; downloading it returns `404 Document file not found`, and deleting it again removes the row.

## Design decisions

- **Controllers over minimal APIs.** The REST surface is easy to read in one place and maps cleanly to the brief.
- **EF Core without a repository layer.** `DbContext` already acts as a unit of work and repository; an extra layer would add code without adding value at this size.
- **Simple folder-based layering in one project.** Controllers stay thin, the service holds the logic, storage and validation are separate and testable. Full Clean Architecture would be more ceremony than a five-endpoint API needs.
- **`IFileStorage` abstraction.** Disk access is isolated behind an interface, so it can be tested and later replaced with Azure Blob Storage or S3 without touching the service.
- **Result objects for expected outcomes.** "Not found" and "invalid file" are normal results, not exceptions. Exceptions are reserved for unexpected failures, which the global handler turns into a `500` ProblemDetails.
- **ProblemDetails everywhere.** Clients get one consistent, machine-readable error format.
- **`TimeProvider` and UTC timestamps.** Makes time testable and avoids time-zone ambiguity. Timestamps are `DateTime` because SQLite, used in the tests, cannot order by `DateTimeOffset`.
- **GUID filenames.** The id is generated by the application, so it can name the file before the row exists. Collisions are practically impossible and no user input reaches a path.
- **SQLite in the tests.** The integration tests run the real HTTP pipeline against a real relational database, including transactions, without needing SQL Server. The SQL Server migration itself is not exercised by them.
- **A filter for oversized uploads.** Left alone, MVC reports a body over the request cap as `400`. `ReportOversizedForm` reads the form before model binding so the client gets the correct `413`.

## Assumptions

- Supported types are PDF, DOCX, XLSX, TXT, PNG and JPG/JPEG. Everything else is rejected with `415`.
- Content validation checks the extension and the file's leading "magic bytes". It is not a full format parser or a virus scan. DOCX and XLSX are only checked as ZIP containers.
- A `.txt` file is accepted if it has no NUL bytes in its first 8 KB.
- 10 MB means 10 × 1024 × 1024 = 10,485,760 bytes.
- One file per upload request, sent in the form field `file`.
- The client's `Content-Type` for a file is ignored; the server derives it from the validated extension.
- The stored file keeps the validated extension in lowercase (`.jpeg` stays `.jpeg`).
- Uploading the same content twice creates two separate documents.
- An id that is not a valid GUID returns `404`.
- A record whose file is missing returns `404` with the title "Document file not found" on download, and can still be deleted.
- Delete is permanent (no soft delete or recycle bin).
- No authentication or authorization, as stated in the brief.

## Possible improvements

- Background job to remove orphan files
- Virus scanning of uploads
- Azure Blob Storage or S3 implementation of `IFileStorage`
- Streaming uploads for large files
- SHA-256 checksums for integrity checks and duplicate detection
- Authentication, authorization and rate limiting
- Soft delete with a retention period
- Docker Compose setup with SQL Server
