# CLAUDE.md

This folder holds a technical assessment: a RESTful **Document Management API** in C# / ASP.NET Core (**.NET 8 or newer**), EF Core with SQL Server LocalDB, and xUnit tests.

**Read `IMPLEMENTATION_GUIDE.md` before doing anything.** It is the spec and the build plan. Follow its phases in order and check each phase's "Done when" list before moving on.

## Ground rules

- Keep the solution simple and explainable. The author has to defend every decision in an interview, so do not add things the guide does not ask for (no auth, no MediatR, no repository-over-EF layer, no CQRS, no Docker).
- `README.md` already exists. Never overwrite or regenerate it; edit it in place in Phase 9 so it matches what was built.
- Never use a client-supplied filename as a filesystem path. Files are stored as `{documentId:N}{ext}` under the configured storage root.
- All error responses are RFC 7807 ProblemDetails.
- Use UTC `DateTime` for timestamps (not `DateTimeOffset`; SQLite in the tests cannot order by it).
- Run `dotnet build` and `dotnet test` at the end of every phase. Do not move on with failing tests, and never skip or delete a test to get green.
- .NET 8 is the **minimum**, not a fixed version. Target the newest installed SDK that is 8 or later (e.g. `net8.0`, `net9.0`, `net10.0`), and keep every `Microsoft.*` package (EF Core, Mvc.Testing) and the `dotnet-ef` tool on that same major version. See section 2 of the guide.
- If no .NET SDK 8 or later is installed, or LocalDB is missing, stop and tell the user rather than switching stack.
- Commit after each phase with a short, descriptive message (if git is initialised).

## Useful commands

```powershell
dotnet build
dotnet test
dotnet run --project src/DocsManagement.Api
dotnet ef migrations add <Name> --project src/DocsManagement.Api
dotnet ef database update --project src/DocsManagement.Api
```
