# GatedTask

**GatedTask** is a `.NET 11` (`net11.0`) Clean Architecture task-tracking, workspace collaboration, and proof-verification platform built around server-enforced completion gates. Tasks define polymorphic requirement checklists (`File`, `Link`, `TextNote`, `Approval`), and state transitions to `Completed` are blocked at both the domain and database-transaction boundary (`HTTP 409 Conflict`) until every mandatory requirement passes evaluation.

---

## Tech Stack

| Layer | Technology / Implementation |
|---|---|
| Runtime & Web Host | `.NET 11` (`net11.0`), ASP.NET Core Minimal APIs, static SPA shell |
| Domain Core | Zero-dependency C# models, polymorphic `TaskRequirement` hierarchy, `TaskCompletionGate`, `CodeLanguageDetector`, `PasswordHasher` |
| Persistence | SQLite via `Microsoft.Data.Sqlite` (`11.0.0`), `PRAGMA foreign_keys = ON`, WAL mode, `IsolationLevel.Serializable` transactions |
| Document & Archive Inspection | `DocumentFormat.OpenXml` (`3.5.1`) for `.docx`, `UglyToad.PdfPig` (`1.7.0-custom-5`) for `.pdf`, `System.IO.Compression.ZipArchive` (read-only) for `.zip` |
| Frontend | Framework-free vanilla JavaScript (`wwwroot/js/app.js`), modular Light/Dark CSS design tokens (`wwwroot/css/variables.css`, `wwwroot/css/app.css`), semantic HTML (`wwwroot/index.html`) |
| Testing | xUnit (`2.7.0`) covering domain gate invariants, polymorphic evaluation, archive/document extractors, and SQLite restart persistence |

---

## Solution Layout

```text
GatedTask/
├── GatedTask.slnx
├── database/
│   └── schema.sql                      # Canonical SQLite DDL reference
├── src/
│   ├── GatedTask.Core/
│   │   ├── Enums/                      # TaskLifecycleStatus, RequirementKind, ProofArtifactType, ProofVerificationStatus, TimelineEventType
│   │   ├── Interfaces/                 # IGatedTaskRepository, IProofStorage, ITaskCompletionGate, domain exceptions
│   │   ├── Models/                     # ProjectGroup, GroupMember, GroupTask, TaskRequirement+, ProofSubmission, ProofAnnotation, CommentThreadReply, TaskAttachment, TimelineEvent, UserAccount, AuthSession
│   │   └── Services/                   # TaskCompletionGate, CodeLanguageDetector, PasswordHasher
│   ├── GatedTask.Infrastructure/
│   │   ├── Persistence/                # AppDbContext, DbInitializer, EfTaskRepository
│   │   └── Storage/                    # LocalProofStorage, DocxPreviewExtractor, PdfPreviewExtractor, ZipArchiveInspector
│   └── GatedTask.Web/
│       ├── Program.cs                  # Minimal API endpoints, session middleware, DTO mapping, global error handling
│       ├── appsettings.json            # Connection string, DB provider, proof storage root, seed toggle
│       └── wwwroot/                    # index.html, css/{variables,app}.css, js/app.js
└── tests/
    └── GatedTask.Tests/                # PolymorphicRequirementTests, TaskCompletionGateTests
```

---

## Architecture & Core Invariants

### 1. Domain Model & Completion Gate (`GatedTask.Core`)
- **Encapsulated State:** Domain aggregates (`ProjectGroup`, `GroupTask`, `TaskRequirement`, `ProofSubmission`, `ProofAnnotation`, `CommentThreadReply`, `TaskAttachment`, `TimelineEvent`, `UserAccount`, `AuthSession`) expose read-only collections and `private set` properties, mutating through validated constructors and domain methods (`TransitionStatus`, `Verify`, `Reject`, `UpdateProof`, `UpdateBackgroundPhoto`).
- **Polymorphic Evaluation (`TaskRequirement`):** `EvaluateCompletion(...)` is overridden by four concrete requirement subclasses stored via Table-Per-Hierarchy (TPH) in `TaskRequirements`:
  - `FileUploadRequirement`: Enforces `AllowedExtensions`, `MaxFileSizeBytes`, non-empty stored file metadata (or valid linked/code artifacts), optional `RequireReviewerVerification`, and concise category summaries in `RuleDescription`.
  - `LinkProofRequirement`: Validates absolute `http`/`https` URIs and optional `RequiredHostPrefix` matching.
  - `TextNoteRequirement`: Validates `MinimumCharacterCount` over non-whitespace characters (or valid code snippets).
  - `ReviewerSignOffRequirement`: Enforces distinct verified sign-offs (`RequiredApprovals`) and optional role authority (`Reviewer` or `Lead`).
- **Gate Enforcement (`TaskCompletionGate` & `EfTaskRepository`):** Evaluating `Completed` runs inside `IsolationLevel.Serializable`. Unmet mandatory gates reject the transition, persist a `CompletionBlocked` audit record in `TimelineEvents`, and return `HTTP 409 Conflict` with per-requirement blocker diagnostics.

### 2. Authentication & Session Attribution (`Users` & `UserSessions`)
- Cookie-backed authentication (`gatedtask_session`) with salted PBKDF2 password hashing via `PasswordHasher`.
- Supports account registration, sign-in, session lookup (`/api/auth/me`), and logout revocation.
- When authenticated, `ResolveSessionActorAsync` / `ResolveSessionActorStrictAsync` automatically attributes task actions, submissions, reviews, annotations, and thread replies to the signed-in user (enrolling them into the active Space roster if needed).

### 3. Persistence & Schema (`GatedTask.Infrastructure`)
`DbInitializer` creates and migrates eleven normalized SQLite tables idempotently on startup:
- `ProjectGroups` (includes `BackgroundPhoto` storing space thumbnail keys)
- `GroupMembers`
- `GroupTasks`
- `TaskRequirements` (ordered newest-first by `CreatedAtUtc DESC, OrderIndex DESC`)
- `ProofSubmissions` (tracks `ArtifactType`, `CodeLanguage`, `PreviousTextContent` for revision diffs, and verification state)
- `TaskAttachments` (starter reference files and optional singleton `cover` thumbnail per task)
- `ProofAnnotations` (persisted color-coded text/code highlights and anchored comments)
- `CommentThreadReplies` (persisted threaded discussions attached to `ProofAnnotations` or `TimelineEvents`, with optional inline-viewable file uploads and clickable module/requirement links)
- `TimelineEvents`
- `Users`
- `UserSessions`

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

### 4. Inline Proof Inspection, Highlighting & Comment Threads
- **Storage Isolation (`LocalProofStorage`):** Sanitizes uploaded filenames, blocks path traversal outside `ProofRootPath`, enforces per-requirement bounds up to a `25 MB` cap, and deletes orphaned files on rollback or removal.
- **Zero-Extract Proof & Reply Inspection:**
  - **Code & Text Files / Snippets:** Extension + content language detection (`CodeLanguageDetector`), client-side code formatting, depth-tinted indent guides, bracket-pair colorization with matching partner highlight, line-number/wrap toggles, line-by-line revision diffs, and DOM text-node `<mark>` highlighting.
  - **`.zip` Archives (`ZipArchiveInspector`):** Opened read-only via `ZipArchive` to render hierarchical directory/file trees (`path`, `isDirectory`, `sizeBytes`, `depth`) and preview entries inline without extracting to disk.
  - **`.docx` & `.pdf` Documents:** Structured extraction (`DocxPreviewExtractor` / `PdfPreviewExtractor`) supporting automatic highlight bar capture on selection, color-swatched highlights, and bidirectional highlight-to-comment scroll synchronization.
- **Comment Threads & Workspace UX:**
  - Clicking any proof comment or activity entry opens a focused slide-over Comment Thread drawer displaying an anchored starter quote, flat reply stream with author avatars, inline file attachment upload + layered inline previewer, and clickable module reference chips that jump straight to the linked task/requirement.
  - Multi-view navigation shell (`Workspace`, `Calendar`, `Spaces`) with Space switcher popover, activity category filter tabs (`All`, `Proofs`, `Reviews`, `Requirements`, `Notes`), multi-choice file extension selector with category presets in requirement creation, explicit **Module Description** fields, and Light/Dark custom scrollbar theming (`variables.css` + `app.css`).

### 5. Global Error Handling Contract
Exceptions thrown from domain or infrastructure boundaries map deterministically in `Program.cs`:
- `DomainValidationException` -> `400 Bad Request` (`{ code: "VALIDATION_ERROR", error }`)
- `ResourceNotFoundException` -> `404 Not Found` (`{ code: "NOT_FOUND", error }`)
- `TaskCompletionBlockedException` -> `409 Conflict` (`{ code: "COMPLETION_BLOCKED", error, blockers }`)
- Unhandled exceptions -> `500 Internal Server Error` (`{ code: "INTERNAL_ERROR", error }`) with structured `ILogger` logging.

---

## REST API Reference

| Resource | Endpoints |
|---|---|
| Health | `GET /api/health` |
| Authentication | `GET /api/auth/me`, `POST /api/auth/register`, `POST /api/auth/login`, `POST /api/auth/logout` |
| Spaces (Groups) | `GET /api/groups`, `GET /api/groups/{groupId}`, `POST /api/groups`, `PUT/PATCH /api/groups/{groupId}`, `DELETE /api/groups/{groupId}` |
| Space Thumbnails | `GET/POST/PUT/DELETE /api/groups/{groupId}/thumbnail`, `GET/POST/PUT/DELETE /api/groups/{groupId}/background` |
| Members | `POST /api/groups/{groupId}/members`, `DELETE /api/groups/{groupId}/members/{memberId}` |
| Tasks & Gate | `GET /api/groups/{groupId}/tasks?status=...`, `POST /api/groups/{groupId}/tasks`, `GET/PUT/PATCH/DELETE /api/tasks/{taskId}`, `POST/PUT/PATCH /api/tasks/{taskId}/status` |
| Task Attachments | `GET/POST/PUT /api/tasks/{taskId}/attachments`, `GET /api/tasks/{taskId}/attachments/{attId}/content`, `GET .../inspect`, `DELETE .../{attId}` |
| Requirements | `POST /api/tasks/{taskId}/requirements`, `PUT /api/tasks/{taskId}/requirements/{reqId}`, `DELETE /api/tasks/{taskId}/requirements/{reqId}` |
| Proof Submissions | `POST /api/tasks/{taskId}/submissions/{file\|link\|code\|text\|approval}`, `PUT/PATCH /api/tasks/{taskId}/submissions/{subId}`, `POST .../verify`, `POST .../reject`, `DELETE .../{subId}` |
| Proof Inspection | `GET /api/proofs/{subId}/inspect`, `GET /api/proofs/{subId}/content`, `GET /api/proofs/{subId}/zip-entry?path=...`, `GET /api/proofs/{subId}/zip-entry/content?path=...`, `GET /api/submissions/{subId}/download` |
| Proof Annotations | `GET/POST/PUT/PATCH /api/proofs/{subId}/annotations`, `DELETE /api/proofs/{subId}/annotations/{annId}` |
| Comment Threads | `GET/POST/PUT /api/threads/{threadRootId}/replies`, `DELETE /api/threads/replies/{replyId}`, `GET /api/threads/replies/{replyId}/content`, `GET .../inspect`, `GET .../zip-entry?path=...`, `GET .../zip-entry/content?path=...` |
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

To bind an explicit local URL cleanly via CLI arguments:
```powershell
dotnet run --project src/GatedTask.Web --urls http://localhost:5050
```

### Resetting Local Data
Stop the running server (`Ctrl + C`) so SQLite releases locks on `GatedTask.db`, then delete `src\GatedTask.Web\data`:
```powershell
Remove-Item -Recurse -Force src\GatedTask.Web\data
```
Set `"SeedDemoData": false` in `src/GatedTask.Web/appsettings.json` before restarting if you want an empty workspace without demo seed data.
