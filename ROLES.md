# Team Roles & Contribution Matrix (`ROLES.md`)

Use this matrix to record each student's concrete module ownership, commits/tasks completed, and oral defense responsibilities.

## Member Role Assignments

| Member Name | Group Role | Primary Module Ownership | Key Files / Deliverables | Oral Defense Focus |
|---|---|---|---|---|
| **Member 1 (Lead)** | `Lead` | Domain Architecture & Gate Engine | `GatedTask.Core/Models/*`, `TaskCompletionGate.cs` | OOP encapsulation, polymorphic `TaskRequirement.EvaluateCompletion()`, `409` gate blocking |
| **Member 2 (Backend)** | `Developer` | Relational Persistence & File Storage | `AppDbContext.cs`, `DbInitializer.cs`, `EfTaskRepository.cs`, `LocalProofStorage.cs`, `database/schema.sql` | SQLite relational schema, foreign keys, atomic transactions, restart persistence |
| **Member 3 (API & Reliability)** | `Reviewer` | REST API Endpoints & Verification | `Program.cs`, `appsettings.json`, `tests/GatedTask.Tests/*` | Global exception middleware (`400`/`404`/`409`/`500`), role-based proof verification, xUnit tests |
| **Member 4 (Frontend & Docs)** | `Contributor` | GitHub-Inspired UI & Documentation | `wwwroot/index.html`, `css/*.css`, `js/app.js`, `README.md`, `docs/project-report.md` | Separation of HTML/CSS/JS, checklist progress UX, blocker feedback, report & PDF export |

## Contribution Verification Checklist (For Submission)

- [ ] Replace placeholder names above with your group's actual student names and university IDs.
- [ ] Verify every team member can walk through at least one file in their assigned column during the 30-point individual defense.
- [ ] Attach this signed table or link it inside `docs/project-report.md`.
