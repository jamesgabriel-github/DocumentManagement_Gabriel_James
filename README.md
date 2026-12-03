# Document Management API

C# ASP.NET Core REST API for uploading, listing, downloading and deleting documents, with SQL Server metadata and secure file storage.

> **Status:** in development. Sections marked _(to confirm)_ will be checked against the finished code.

---

## Tech stack

- .NET 8 (LTS), ASP.NET Core Web API (controllers)
- Entity Framework Core 8 with SQL Server (LocalDB for development)
- Swagger / OpenAPI (Swashbuckle) for interactive docs
- xUnit, `WebApplicationFactory` and SQLite in-memory for tests

## Prerequisites

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- SQL Server LocalDB. It is installed with Visual Studio's "ASP.NET and web development" workload, or with the SQL Server Express installer. Check it with `sqllocaldb info`. You do not need WAMP/XAMPP or any server running: LocalDB starts automatically when the app connects.
  - Any other SQL Server instance works too. Change `ConnectionStrings:DefaultConnection` in `src/DocsManagement.Api/appsettings.json`.
- EF Core CLI tool:

  ```powershell
  dotnet tool install --global dotnet-ef --version 8.*
  ```

## Getting started

```powershell
git clone <repo-url>
cd DocsManagementAPI

# create the database (also done automatically when running in Development)
dotnet ef database update --project src/DocsManagement.Api

# run the API
dotnet run --project src/DocsManagement.Api
```

Then open `https://localhost:<port>/swagger` (the port is printed in the console) to try the endpoints.

### Running the tests

```powershell
dotnet test
```

The tests use an in-memory SQLite database and a temporary storage folder, so they do not need SQL Server and leave nothing behind.

## Configuration

`src/DocsManagement.Api/appsettings.json`:

| Setting | Default | Meaning |
|---|---|---|
| `ConnectionStrings:DefaultConnection` | `Server=(localdb)\MSSQLLocalDB;Database=DocsManagementDb;...` | Database for document metadata |
| `Storage:RootPath` | `App_Data/uploads` | Folder for file contents. Relative paths are resolved from the API project folder. Created on startup. |
| `Upload:MaxFileSizeBytes` | `10485760` (10 MB) | Maximum size of one uploaded file |

## API reference

| Method | Route | Description | Success | Errors |
|---|---|---|---|---|
| `POST` | `/api/documents` | Upload one file as `multipart/form-data` in the field `file` | `201 Created` + `Location` header + metadata | `400`, `413`, `415`, `500` |
| `GET` | `/api/documents?page=1&pageSize=20` | List document metadata, newest first (no file contents) | `200 OK` | `400` (invalid paging) |
| `GET` | `/api/documents/{id}` | Get one document's metadata | `200 OK` | `404` |
| `GET` | `/api/documents/{id}/download` | Download the file | `200 OK` (file stream) | `404` (no record, or file missing on disk) |
| `DELETE` | `/api/documents/{id}` | Delete the record and its file | `204 No Content` | `404`, `500` |

All errors are returned as [RFC 7807 ProblemDetails](https://www.rfc-editor.org/rfc/rfc7807) JSON with a `traceId`.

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
curl -F "file=@report.pdf" https://localhost:<port>/api/documents

# list
curl "https://localhost:<port>/api/documents?page=1&pageSize=20"

# download (saves with the original filename)
curl -OJ https://localhost:<port>/api/documents/<id>/download

# delete
curl -X DELETE https://localhost:<port>/api/documents/<id>
```

## Project structure

```
src/DocsManagement.Api/
  Controllers/   HTTP endpoints (DocumentsController)
  Services/      Business logic: upload, list, download, delete
  Storage/       IFileStorage and the local-disk implementation
  Validation/    File type rules, file validator, filename sanitiser
  Data/          EF Core DbContext and migrations
  Models/        Document entity and response DTOs
  Options/       Strongly typed configuration
  Errors/        Global exception handler (ProblemDetails)
tests/DocsManagement.Api.Tests/
  Unit/          Validator, sanitiser and storage tests
  Integration/   End-to-end HTTP tests for every endpoint
```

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

## Design decisions

- **Controllers over minimal APIs.** The REST surface is easy to read in one place and maps cleanly to the brief.
- **EF Core without a repository layer.** `DbContext` already acts as a unit of work and repository; an extra layer would add code without adding value at this size.
- **Simple folder-based layering in one project.** Controllers stay thin, the service holds the logic, storage and validation are separate and testable. Full Clean Architecture would be more ceremony than a five-endpoint API needs.
- **`IFileStorage` abstraction.** Disk access is isolated behind an interface, so it can be tested and later replaced with Azure Blob Storage or S3 without touching the service.
- **Result objects for expected outcomes.** "Not found" and "invalid file" are normal results, not exceptions. Exceptions are reserved for unexpected failures, which the global handler turns into a `500` ProblemDetails.
- **ProblemDetails everywhere.** Clients get one consistent, machine-readable error format.
- **`TimeProvider` and UTC timestamps.** Makes time testable and avoids time-zone ambiguity.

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

**Remaining edge cases:** if the process crashes between writing a file and saving its row, an orphan file stays on disk (harmless, and a cleanup job could remove it). If the commit fails after the file was deleted, a row without a file remains; downloading it returns `404 Document file not found`, and deleting it again removes the row.

## Assumptions

- Supported types are PDF, DOCX, XLSX, TXT, PNG and JPG/JPEG. Everything else is rejected with `415`.
- Content validation checks the extension and the file's leading "magic bytes". It is not a full format parser or a virus scan. DOCX and XLSX are only checked as ZIP containers.
- A `.txt` file is accepted if it has no NUL bytes in its first 8 KB.
- 10 MB means 10 × 1024 × 1024 = 10,485,760 bytes.
- One file per upload request, sent in the form field `file`.
- Uploading the same content twice creates two separate documents.
- An id that is not a valid GUID returns `404`.
- A record whose file is missing returns `404` with the title "Document file not found" on download, and can still be deleted.
- Delete is permanent (no soft delete or recycle bin).
- No authentication or authorization, as stated in the brief.

## Possible improvements

- Background job to remove orphan files
- Virus scanning of uploads
- Azure Blob Storage or S3 implementation of `IFileStorage`
- SHA-256 checksums for integrity checks and duplicate detection
- Authentication, authorization and rate limiting
- Soft delete with a retention period
- Docker Compose setup with SQL Server
