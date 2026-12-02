# GatedTask — Academic Project Report

**Course / Track:** Software Engineering & Object-Oriented Systems  
**Target Runtime:** .NET 11 (`net11.0`) · ASP.NET Core Minimal API · SQLite (`Microsoft.Data.Sqlite`)  
**Repository Layout:** Clean 3-Layer Solution (`GatedTask.Core`, `GatedTask.Infrastructure`, `GatedTask.Web`, `GatedTask.Tests`)

---

## 1. Executive Summary

**GatedTask** is a GitHub-inspired requirement-gated task and proof-of-completion tracker designed for student capstone and engineering teams. Unlike conventional to-do boards where any member can mark a task "Done" prematurely, GatedTask enforces a **domain-level completion gate**: a `GroupTask` cannot transition to `Completed` until every mandatory `TaskRequirement` attached to it evaluates as satisfied against verified `ProofSubmission` artifacts.

---

## 2. System Architecture

The solution follows Clean Architecture dependency rules where `GatedTask.Core` has zero external dependencies:

```text
GatedTask.Web (API + Static UI + Exception Middleware)
       │
       ├──► GatedTask.Infrastructure (SQLite AppDbContext, EfTaskRepository, LocalProofStorage)
       │          │
       └──────────┴──► GatedTask.Core (Domain Entities, Polymorphic TaskRequirement, TaskCompletionGate)
```

---

## 3. Object-Oriented Design (OOP)

1. **Encapsulation & Domain Invariants:**
   - Entities (`ProjectGroup`, `GroupMember`, `GroupTask`, `ProofSubmission`, `TimelineEvent`) expose `private set` properties and validate state inside constructors and domain methods (`GroupTask.TransitionStatus`, `ProofSubmission.Verify`, `ProofSubmission.Reject`).
2. **Inheritance & Polymorphism (`TaskRequirement`):**
   - Abstract base class `TaskRequirement` defines `abstract RequirementKind Kind` and `abstract RequirementEvaluationResult EvaluateCompletion(...)`, plus shared helper `GetActiveSubmissions(...)`.
   - Four concrete subclasses override `EvaluateCompletion(...)` with type-specific verification rules:
     - `FileUploadRequirement` (extension whitelist, byte ceiling, optional reviewer verification)
     - `LinkProofRequirement` (absolute HTTP/HTTPS URI validation, optional host prefix)
     - `TextNoteRequirement` (minimum non-whitespace character count)
     - `ReviewerSignOffRequirement` (distinct verified sign-offs + optional `Reviewer`/`Lead` role check)
   - `TaskCompletionGate.Evaluate()` iterates `task.Requirements` polymorphically without switching on concrete types.

---

## 4. Relational Database Integration

- **Engine:** SQLite (`Data Source=data/GatedTask.db` in `appsettings.json`) accessed via `Microsoft.Data.Sqlite` inside `AppDbContext` and `EfTaskRepository`.
- **Schema (`database/schema.sql`):** 6 normalized tables (`ProjectGroups`, `GroupMembers`, `GroupTasks`, `TaskRequirements`, `ProofSubmissions`, `TimelineEvents`) with `PRAGMA foreign_keys = ON`, `ON DELETE CASCADE`, `UNIQUE(GroupId, TaskNumber)`, and WAL journaling.
- **Persistence Across Restarts:** Verified by automated integration testing (`SqlitePersistence_BlocksUnmetCompletion_AndSurvivesAppRestart`), which closes the first context, instantiates a fresh `AppDbContext` against the same `.db` file, and confirms tasks, submissions, and timeline events persist intact.
- **Provider Portability:** `appsettings.json` externalizes `ConnectionStrings:DefaultConnection` and `Database:Provider`; `database/schema.sql` documents equivalent column types for SQL Server, PostgreSQL, and MySQL.

---

## 5. System Reliability & Error Handling

- **Structured Exception Middleware (`Program.cs`):** Maps `DomainValidationException` → `400 Bad Request`, `ResourceNotFoundException` → `404 Not Found`, `TaskCompletionBlockedException` → `409 Conflict` (returning the exact `blockers` array), and unexpected faults → `500 Internal Server Error` logged via `ILogger`.
- **Atomic Transactions:** `AppDbContext.ExecuteInTransactionAsync` wraps multi-step writes (creating tasks with initial requirements, submitting proof + updating status, completing a task + writing audit timeline) in `IsolationLevel.Serializable` transactions with automatic rollback on failure.
- **Safe File Handling (`LocalProofStorage`):** Sanitizes uploaded filenames, prevents path traversal outside `Storage:ProofRootPath`, enforces upload size bounds, cleans up partial files on write failure, and throws `ResourceNotFoundException` (`404`) when a file is missing on disk.

---

## 6. UI / UX Separation

- Strictly separated `wwwroot/index.html` (semantic markup), `wwwroot/css/variables.css` (design tokens), `wwwroot/css/app.css` (responsive layout & badges), and `wwwroot/js/app.js` (REST API client & modal workflows).
- Displays live checklist readiness percentages, distinct status badges (`Open`, `InProgress`, `SubmittedForReview`, `ChangesRequested`, `Completed`), and an explicit HTTP `409` blocker banner explaining every unmet requirement when completion is locked.

---

## 7. Exporting This Report to PDF

Choose any of the following options to generate `docs/project-report.pdf`:

### Option A — Pandoc (Recommended)
```powershell
pandoc docs/project-report.md -o docs/project-report.pdf --pdf-engine=xelatex -V geometry:margin=1in
```

### Option B — PowerShell + Microsoft Edge / Chrome Headless
```powershell
# Convert Markdown to HTML via VS Code / Marked / Python, then print to PDF:
msedge --headless --disable-gpu --print-to-pdf="docs/project-report.pdf" "docs/project-report.html"
```

### Option C — VS Code "Markdown PDF" Extension
1. Open `docs/project-report.md` in VS Code.
2. Open the Command Palette (`Ctrl+Shift+P`) and run **`Markdown PDF: Export (pdf)`**.
