# GatedTask — Requirement-Gated Task & Proof-of-Completion Tracker

**GatedTask** is a GitHub-inspired `.NET 11` (`net11.0`) web application built for student and engineering project groups. Every task carries an explicit checklist of polymorphic proof requirements (`File`, `Link`, `TextNote`, `Approval`), and the system **blocks completion (`HTTP 409 Conflict`)** until every mandatory requirement is satisfied and verified.

---

## Quick Start

### Prerequisites
- [.NET 11 SDK](https://dotnet.microsoft.com/) (`11.0.100` or newer)

### Build, Test, and Run
```powershell
# 1. Restore, build, and run all automated xUnit tests
dotnet test GatedTask.slnx

# 2. Run the ASP.NET Core web application
dotnet run --project src/GatedTask.Web/GatedTask.Web.csproj
```
Once running, open the displayed local URL (e.g., `http://localhost:5000` or `https://localhost:5001`). On first launch, `DbInitializer` automatically creates `src/GatedTask.Web/data/GatedTask.db` (or relative `data/GatedTask.db`) and seeds demo groups, tasks, proof files, and timeline events.

---

## Solution Structure

```text
GatedTask/
├── GatedTask.slnx
├── .gitignore
├── README.md
├── ROLES.md
├── database/
│   └── schema.sql                  # Normalized SQLite DDL + portability notes
├── docs/
│   └── project-report.md           # Academic report + PDF export instructions
├── src/
│   ├── GatedTask.Core/             # Domain models, enums, interfaces, TaskCompletionGate
│   ├── GatedTask.Infrastructure/   # SQLite AppDbContext, DbInitializer, EfTaskRepository, LocalProofStorage
│   └── GatedTask.Web/              # REST API, global exception middleware, wwwroot UI
└── tests/
    └── GatedTask.Tests/            # Polymorphic requirement & SQLite persistence tests
```

---

## Architecture & Defense Guide

### 1. OOP Design (`GatedTask.Core`)
- **Encapsulation:** Every domain entity (`ProjectGroup`, `GroupMember`, `GroupTask`, `ProofSubmission`, `TimelineEvent`) protects its state with `private set` properties, validated constructors, and explicit mutation methods (`UpdateDetails`, `TransitionStatus`, `Verify`, `Reject`).
- **Inheritance & Polymorphism:** `TaskRequirement` is an `abstract` base class declaring `EvaluateCompletion(...)`. Four concrete subclasses override it:
  - `FileUploadRequirement`: checks non-empty file, allowed extensions, max size, and optional reviewer verification.
  - `LinkProofRequirement`: checks valid HTTP/HTTPS URI and optional host prefix (e.g. `github.com`).
  - `TextNoteRequirement`: checks minimum non-whitespace character length.
  - `ReviewerSignOffRequirement`: checks distinct verified sign-offs and optional `Reviewer`/`Lead` role authority.
- **Gate Service (`TaskCompletionGate`):** Evaluates all requirements polymorphically and outputs `CanComplete`, `ProgressPercentage`, and `Blockers`.

### 2. Database Persistence Across Restarts (`GatedTask.Infrastructure`)
- Uses **SQLite** via `Microsoft.Data.Sqlite` (`AppDbContext` + `EfTaskRepository` + `DbInitializer`) with `PRAGMA foreign_keys = ON` and WAL journaling.
- Configuration lives in `src/GatedTask.Web/appsettings.json` (`ConnectionStrings:DefaultConnection`, `Database:Provider`, `Storage:ProofRootPath`).
- All multi-table writes (such as creating a task with initial requirements or completing a task + logging its audit event) run inside `AppDbContext.ExecuteInTransactionAsync(...)` with `IsolationLevel.Serializable`.
- Switching to SQL Server, PostgreSQL, or MySQL only requires updating the provider/driver and mapping the column types noted in `database/schema.sql`.

### 3. System Reliability & Edge Cases
- **HTTP Status Mapping:** Global middleware in `Program.cs` catches:
  - `DomainValidationException` → `400 Bad Request`
  - `ResourceNotFoundException` → `404 Not Found`
  - `TaskCompletionBlockedException` → `409 Conflict` with `{ code: "COMPLETION_BLOCKED", blockers: [...] }`
  - Unexpected exceptions → `500 Internal Server Error` logged with `ILogger` without leaking stack traces.
- **File Safety (`LocalProofStorage`):** Sanitizes filenames, blocks path-traversal attacks, enforces hard byte limits, removes partial files on error, and returns `404` cleanly if a referenced file is missing on disk.
- **Blocked Audit Trail:** Failed attempts to complete a gated task record a `CompletionBlocked` event in `TimelineEvents` so reviewers can audit when and why completion was denied.

---

## REST API Overview

| Area | Endpoints |
|---|---|
| Health | `GET /api/health` |
| Groups | `GET /api/groups`, `GET /api/groups/{id}`, `POST /api/groups`, `PUT /api/groups/{id}`, `DELETE /api/groups/{id}` |
| Members | `POST /api/groups/{id}/members`, `DELETE /api/groups/{id}/members/{memberId}` |
| Tasks & Gate | `GET /api/groups/{id}/tasks?status=...`, `POST /api/groups/{id}/tasks`, `GET/PUT/DELETE /api/tasks/{id}`, `POST /api/tasks/{id}/status` |
| Requirements | `POST /api/tasks/{id}/requirements`, `PUT /api/tasks/{id}/requirements/{reqId}`, `DELETE /api/tasks/{id}/requirements/{reqId}` |
| Proofs | `POST /api/tasks/{id}/submissions/{file|link|text|approval}`, `POST .../verify`, `POST .../reject`, `DELETE ...`, `GET /api/submissions/{id}/download` |
| Timeline | `GET /api/tasks/{id}/timeline`, `POST /api/tasks/{id}/timeline` |

---

## Common Oral Defense Q&A

1. **Q: Why use an abstract `TaskRequirement` class instead of a single class with a `switch` statement?**  
   *A:* Polymorphism enforces Open/Closed design—each requirement subclass encapsulates its own validation fields (`AllowedExtensions`, `RequiredHostPrefix`, `MinimumCharacterCount`, `RequiredApprovals`) and `EvaluateCompletion()` logic. `TaskCompletionGate` evaluates all requirements uniformly without `if/else` branching.
2. **Q: How do you guarantee a task cannot be marked `Completed` by bypassing the frontend?**  
   *A:* Gate enforcement happens both in the `GroupTask.TransitionStatus(...)` domain method and inside `EfTaskRepository.TransitionTaskStatusAsync(...)` on the server. Calling `POST /api/tasks/{id}/status` directly with `Completed` when mandatory proofs are missing returns `409 Conflict` and leaves the database untouched.
3. **Q: How is data preserved if the application restarts or crashes mid-operation?**  
   *A:* State is persisted to `data/GatedTask.db` (SQLite with `WAL` mode and `PRAGMA foreign_keys = ON`) inside serializable transactions that commit all changes together or roll back atomically.
4. **Q: What happens if a proof file on disk is deleted manually?**  
   *A:* `LocalProofStorage.OpenReadAsync` detects the missing file, logs a warning, and throws `ResourceNotFoundException`, which the global middleware turns into a clean `404 Not Found` JSON error instead of an unhandled server crash.
