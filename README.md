# GatedTask

**GatedTask** is a `.NET 11` (`net11.0`) Clean Architecture task-tracking and proof-verification platform built around server-enforced completion gates. Tasks define polymorphic requirement checklists (`File`, `Link`, `TextNote`, `Approval`), and state transitions to `Completed` are blocked at both the domain and database-transaction boundary (`HTTP 409 Conflict`) until every mandatory requirement passes evaluation.

---

## Tech Stack

| Layer | Technology / Implementation |
|---|---|
| Runtime & Web Host | `.NET 11` (`net11.0`), ASP.NET Core Minimal APIs, static SPA shell |
| Domain Core | Zero-dependency C# models, polymorphic `TaskRequirement` hierarchy, `TaskCompletionGate`, `CodeLanguageDetector` |
| Persistence | SQLite via `Microsoft.Data.Sqlite` (`11.0.0`), `PRAGMA foreign_keys = ON`, WAL mode, `IsolationLevel.Serializable` transactions |
| Document & Archive Inspection | `DocumentFormat.OpenXml` (`3.5.1`) for `.docx`, `UglyToad.PdfPig` (`1.7.0-custom-5`) for `.pdf`, `System.IO.Compression.ZipArchive` (read-only) for `.zip` |
| Frontend | Framework-free ES modules/IIFE JS (`wwwroot/js/app.js`), modular CSS design tokens (`wwwroot/css/variables.css`, `wwwroot/css/app.css`), semantic HTML (`wwwroot/index.html`) |
| Testing | xUnit (`2.7.0`) covering domain gate invariants, polymorphic evaluation, archive/document extractors, and SQLite restart persistence |

---

## Solution Layout

```text
GatedTask/
├── GatedTask.slnx
├── database/
│   └── schema.sql                      # Canonical SQLite DDL (8 tables + indexes)
├── src/
│   ├── GatedTask.Core/
│   │   ├── Enums/                      # TaskLifecycleStatus, RequirementKind, ProofArtifactType, ProofVerificationStatus, TimelineEventType
│   │   ├── Interfaces/                 # IGatedTaskRepository, IProofStorage, ITaskCompletionGate, domain exceptions
│   │   ├── Models/                     # ProjectGroup, GroupMember, GroupTask, TaskRequirement+, ProofSubmission, ProofAnnotation, TaskAttachment, TimelineEvent
│   │   └── Services/                   # TaskCompletionGate, CodeLanguageDetector
│   ├── GatedTask.Infrastructure/
│   │   ├── Persistence/                # AppDbContext, DbInitializer, EfTaskRepository
│   │   └── Storage/                    # LocalProofStorage, DocxPreviewExtractor, PdfPreviewExtractor, ZipArchiveInspector
│   └── GatedTask.Web/
│       ├── Program.cs                  # Minimal API endpoints, DTO mapping, exception middleware
│       ├── appsettings.json            # Connection string, DB provider, storage path, seed toggle
│       └── wwwroot/                    # index.html, css/{variables,app}.css, js/app.js
└── tests/
    └── GatedTask.Tests/                # PolymorphicRequirementTests, TaskCompletionGateTests
```

---

## Architecture & Core Invariants

### 1. Domain Model & Completion Gate (`GatedTask.Core`)
- **Encapsulated State:** Domain aggregates (`ProjectGroup`, `GroupTask`, `TaskRequirement`, `ProofSubmission`, `ProofAnnotation`, `TaskAttachment`, `TimelineEvent`) expose read-only collections and `private set` properties, mutating only through validated constructors and domain methods (`TransitionStatus`, `Verify`, `Reject`, `UpdateProof`, `UpdateBackgroundPhoto`).
- **Polymorphic Evaluation (`TaskRequirement`):** `EvaluateCompletion(...)` is overridden by four concrete requirement types stored via Table-Per-Hierarchy (TPH) in `TaskRequirements`:
  - `FileUploadRequirement`: Enforces `AllowedExtensions`, `MaxFileSizeBytes`, non-empty stored file metadata (or valid linked/code artifacts), and optional `RequireReviewerVerification`.
  - `LinkProofRequirement`: Validates absolute `http`/`https` URIs and optional `RequiredHostPrefix` matching.
  - `TextNoteRequirement`: Validates `MinimumCharacterCount` over non-whitespace characters (or valid code snippets).
  - `ReviewerSignOffRequirement`: Enforces distinct verified sign-offs (`RequiredApprovals`) and optional role authority (`Reviewer` or `Lead`).
- **Gate Enforcement (`TaskCompletionGate` & `EfTaskRepository`):** Evaluating `Completed` runs inside `IsolationLevel.Serializable`. Unmet mandatory gates reject the transition, persist a `CompletionBlocked` audit record in `TimelineEvents`, and return `HTTP 409 Conflict` with per-requirement blocker diagnostics.

### 2. Persistence & Schema (`GatedTask.Infrastructure`)
`DbInitializer` creates and migrates eight normalized SQLite tables idempotently on startup (`database/schema.sql`):
- `ProjectGroups` (includes `BackgroundPhoto` storing space thumbnail keys)
- `GroupMembers`
- `GroupTasks`
- `TaskRequirements` (ordered newest-first by `CreatedAtUtc DESC, OrderIndex DESC`)
- `ProofSubmissions` (tracks `ArtifactType`, `CodeLanguage`, `PreviousTextContent` for diffs, and verification state)
- `TaskAttachments` (starter reference files and optional singleton `cover` thumbnails per task)
- `ProofAnnotations` (persisted text highlights and anchored comments on PDFs, DOCX files, and proofs)
- `TimelineEvents`

#### Configuration (`src/GatedTask.Web/appsettings.json`)
```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Data Source=data/GatedTask.db"
  },
  "Database": {
    "Provider": "Sqlite",
    "SeedDemoData": true
  },
  "Storage": {
    "ProofRootPath": "data/uploads"
  }
}
```

### 3. Inline Proof & Artifact Inspection
- **Storage Isolation (`LocalProofStorage`):** Sanitizes uploaded filenames, blocks path traversal outside `ProofRootPath`, enforces configurable per-requirement bounds up to a `25 MB` hard cap, and cleans up partial/orphaned files on rollback or deletion.
- **Zero-Extract Inspection:**
  - **Code & Text Files / Snippets:** Automatic extension + content language detection (`CodeLanguageDetector`), client-side formatting, Indent Rainbow depth guides, Bracket Pair Colorization with partner hover, line-number/wrap toggles, and revision line diffing.
  - **`.zip` Archives (`ZipArchiveInspector`):** Opened read-only via `ZipArchive` to return hierarchical directory/file trees (`path`, `isDirectory`, `sizeBytes`, `depth`) and stream individual entries on demand without extracting to disk.
  - **`.docx` & `.pdf` Documents:** Structured text extraction (`DocxPreviewExtractor` / `PdfPreviewExtractor`) enabling color-swatched text highlights and anchored comments persisted in `ProofAnnotations`.

### 4. Global Error Handling Contract
Exceptions thrown from domain or infrastructure boundaries map deterministically in `Program.cs`:
- `DomainValidationException` → `400 Bad Request` (`{ code: "VALIDATION_ERROR", error }`)
- `ResourceNotFoundException` → `404 Not Found` (`{ code: "NOT_FOUND", error }`)
- `TaskCompletionBlockedException` → `409 Conflict` (`{ code: "COMPLETION_BLOCKED", error, blockers }`)
- Unhandled exceptions → `500 Internal Server Error` (`{ code: "INTERNAL_ERROR", error }`) with structured `ILogger` logging.

---

## REST API Reference

| Resource | Endpoints |
|---|---|
| Health | `GET /api/health` |
| Spaces (Groups) | `GET /api/groups`, `GET /api/groups/{groupId}`, `POST /api/groups`, `PUT/PATCH /api/groups/{groupId}`, `DELETE /api/groups/{groupId}` |
| Space Thumbnails | `GET/POST/PUT/DELETE /api/groups/{groupId}/thumbnail`, `GET/POST/PUT/DELETE /api/groups/{groupId}/background` |
| Members | `POST /api/groups/{groupId}/members`, `DELETE /api/groups/{groupId}/members/{memberId}` |
| Tasks & Gate | `GET /api/groups/{groupId}/tasks?status=...`, `POST /api/groups/{groupId}/tasks`, `GET/PUT/PATCH/DELETE /api/tasks/{taskId}`, `POST/PUT/PATCH /api/tasks/{taskId}/status` |
| Task Attachments | `GET/POST/PUT /api/tasks/{taskId}/attachments`, `GET /api/tasks/{taskId}/attachments/{attId}/content`, `GET .../inspect`, `DELETE .../{attId}` |
| Requirements | `POST /api/tasks/{taskId}/requirements`, `PUT /api/tasks/{taskId}/requirements/{reqId}`, `DELETE /api/tasks/{taskId}/requirements/{reqId}` |
| Proof Submissions | `POST /api/tasks/{taskId}/submissions/{file\|link\|code\|text\|approval}`, `PUT/PATCH /api/tasks/{taskId}/submissions/{subId}`, `POST .../verify`, `POST .../reject`, `DELETE .../{subId}` |
| Proof Inspection | `GET /api/proofs/{subId}/inspect`, `GET /api/proofs/{subId}/content`, `GET /api/proofs/{subId}/zip-entry?path=...`, `GET /api/proofs/{subId}/zip-entry/content?path=...`, `GET /api/submissions/{subId}/download` |
| Proof Annotations | `GET/POST /api/proofs/{subId}/annotations`, `DELETE /api/proofs/{subId}/annotations/{annId}` |
| Timeline | `GET/POST /api/tasks/{taskId}/timeline` |

---

## Build, Test, and Run

### Prerequisites
- [.NET 11 SDK](https://dotnet.microsoft.com/) (`11.0.100` or later)

### Commands
```powershell
# Restore, build, and execute all xUnit tests
dotnet test GatedTask.slnx

# Run the ASP.NET Core web host
dotnet run --project src/GatedTask.Web/GatedTask.Web.csproj
```

To bind an explicit local URL or override storage paths cleanly via CLI arguments:
```powershell
dotnet run --project src/GatedTask.Web --urls http://localhost:5050
```
