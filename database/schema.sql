-- ============================================================================
-- GatedTask Relational Database Schema (SQLite 3.x Primary Dialect)
-- Executed automatically at startup via DbInitializer, or manually with sqlite3.
-- Switching to SQL Server / PostgreSQL / MySQL:
--   1. Replace TEXT UUID columns with UNIQUEIDENTIFIER (SQL Server) / UUID (PostgreSQL) / CHAR(36) (MySQL).
--   2. Replace TEXT ISO-8601 timestamps with DATETIME2 / TIMESTAMPTZ / DATETIME(6).
--   3. Update ConnectionStrings:DefaultConnection and Database:Provider in appsettings.json.
-- ============================================================================

PRAGMA foreign_keys = ON;

-- 1. Project groups (course cohorts or team workspaces)
CREATE TABLE IF NOT EXISTS ProjectGroups (
    Id              TEXT PRIMARY KEY,
    Name            TEXT NOT NULL,
    CourseCode      TEXT NOT NULL,
    Description     TEXT NOT NULL DEFAULT '',
    RepositorySlug  TEXT NOT NULL,
    BackgroundPhoto TEXT NULL,
    CreatedAtUtc    TEXT NOT NULL
);

-- 2. Group members (actors with roles: Lead, Reviewer, Developer, Contributor)
CREATE TABLE IF NOT EXISTS GroupMembers (
    Id              TEXT PRIMARY KEY,
    GroupId         TEXT NOT NULL,
    FullName        TEXT NOT NULL,
    Email           TEXT NOT NULL,
    Role            TEXT NOT NULL,
    AvatarInitials  TEXT NOT NULL,
    JoinedAtUtc     TEXT NOT NULL,
    FOREIGN KEY (GroupId) REFERENCES ProjectGroups(Id) ON DELETE CASCADE
);

-- 3. Tracked group tasks with lifecycle status (0=Open .. 4=Completed)
CREATE TABLE IF NOT EXISTS GroupTasks (
    Id                TEXT PRIMARY KEY,
    GroupId           TEXT NOT NULL,
    TaskNumber        INTEGER NOT NULL,
    Title             TEXT NOT NULL,
    Description       TEXT NOT NULL DEFAULT '',
    Status            INTEGER NOT NULL,
    Priority          TEXT NOT NULL,
    AssignedMemberId  TEXT NULL,
    DueDateUtc        TEXT NULL,
    CreatedAtUtc      TEXT NOT NULL,
    UpdatedAtUtc      TEXT NOT NULL,
    CompletedAtUtc    TEXT NULL,
    UNIQUE (GroupId, TaskNumber),
    FOREIGN KEY (GroupId) REFERENCES ProjectGroups(Id) ON DELETE CASCADE,
    FOREIGN KEY (AssignedMemberId) REFERENCES GroupMembers(Id) ON DELETE SET NULL
);

-- 4. Table-Per-Hierarchy (TPH) storage for polymorphic TaskRequirement subclasses:
--    Kind: 0=FileUploadRequirement, 1=LinkProofRequirement, 2=TextNoteRequirement, 3=ReviewerSignOffRequirement
CREATE TABLE IF NOT EXISTS TaskRequirements (
    Id                          TEXT PRIMARY KEY,
    TaskId                      TEXT NOT NULL,
    Kind                        INTEGER NOT NULL,
    Title                       TEXT NOT NULL,
    Description                 TEXT NOT NULL DEFAULT '',
    IsMandatory                 INTEGER NOT NULL,
    OrderIndex                  INTEGER NOT NULL,
    AllowedExtensionsCsv        TEXT NULL,
    MaxFileSizeBytes            INTEGER NULL,
    RequiredHostPrefix          TEXT NULL,
    MinimumCharacterCount       INTEGER NULL,
    RequiredApprovals           INTEGER NULL,
    RequiredReviewerRole        TEXT NULL,
    RequireReviewerVerification INTEGER NOT NULL DEFAULT 0,
    CreatedAtUtc                TEXT NOT NULL,
    FOREIGN KEY (TaskId) REFERENCES GroupTasks(Id) ON DELETE CASCADE
);

-- 5. Submitted proof artifacts linked to requirements and reviewer sign-offs
--    ArtifactType: 0=File, 1=Link, 2=CodeSnippet, 3=TextNote, 4=Approval
--    VerificationStatus: 0=Pending, 1=Verified, 2=Rejected
CREATE TABLE IF NOT EXISTS ProofSubmissions (
    Id                  TEXT PRIMARY KEY,
    TaskId              TEXT NOT NULL,
    RequirementId       TEXT NOT NULL,
    SubmittedByMemberId TEXT NOT NULL,
    Kind                INTEGER NOT NULL,
    ArtifactType        INTEGER NOT NULL DEFAULT 0,
    Title               TEXT NULL,
    CodeLanguage        TEXT NULL,
    TextContent         TEXT NULL,
    PreviousTextContent TEXT NULL,
    ExternalUrl         TEXT NULL,
    OriginalFileName    TEXT NULL,
    StoredFilePath      TEXT NULL,
    ContentType         TEXT NULL,
    FileSizeBytes       INTEGER NULL,
    VerificationStatus  INTEGER NOT NULL,
    VerifiedByMemberId  TEXT NULL,
    VerificationNotes   TEXT NULL,
    SubmittedAtUtc      TEXT NOT NULL,
    UpdatedAtUtc        TEXT NULL,
    VerifiedAtUtc       TEXT NULL,
    FOREIGN KEY (TaskId) REFERENCES GroupTasks(Id) ON DELETE CASCADE,
    FOREIGN KEY (RequirementId) REFERENCES TaskRequirements(Id) ON DELETE CASCADE,
    FOREIGN KEY (SubmittedByMemberId) REFERENCES GroupMembers(Id) ON DELETE CASCADE,
    FOREIGN KEY (VerifiedByMemberId) REFERENCES GroupMembers(Id) ON DELETE SET NULL
);

-- 6. Immutable chronological timeline audit log (includes blocked completion attempts)
CREATE TABLE IF NOT EXISTS TimelineEvents (
    Id              TEXT PRIMARY KEY,
    GroupId         TEXT NOT NULL,
    TaskId          TEXT NULL,
    ActorMemberId   TEXT NULL,
    ActorName       TEXT NOT NULL,
    EventType       INTEGER NOT NULL,
    Summary         TEXT NOT NULL,
    MetadataJson    TEXT NULL,
    CreatedAtUtc    TEXT NOT NULL,
    FOREIGN KEY (GroupId) REFERENCES ProjectGroups(Id) ON DELETE CASCADE,
    FOREIGN KEY (TaskId) REFERENCES GroupTasks(Id) ON DELETE CASCADE,
    FOREIGN KEY (ActorMemberId) REFERENCES GroupMembers(Id) ON DELETE SET NULL
);

-- 7. Persisted PDF/DOCX highlight spans and anchored comments on proof submissions
CREATE TABLE IF NOT EXISTS ProofAnnotations (
    Id               TEXT PRIMARY KEY,
    SubmissionId     TEXT NOT NULL,
    TaskId           TEXT NOT NULL,
    AuthorMemberId   TEXT NOT NULL,
    AuthorName       TEXT NOT NULL,
    AnnotationKind   TEXT NOT NULL,
    HighlightColor   TEXT NOT NULL DEFAULT 'yellow',
    SelectedText     TEXT NULL,
    FileId           TEXT NULL,
    FileType         TEXT NULL,
    CommentThreadId  TEXT NULL,
    PageOrBlockIndex INTEGER NULL,
    StartOffset      INTEGER NULL,
    EndOffset        INTEGER NULL,
    StartLine        INTEGER NULL,
    StartCol         INTEGER NULL,
    EndLine          INTEGER NULL,
    EndCol            INTEGER NULL,
    BoundingRectsJson TEXT NULL,
    CommentBody      TEXT NULL,
    CreatedAtUtc     TEXT NOT NULL,
    FOREIGN KEY (SubmissionId) REFERENCES ProofSubmissions(Id) ON DELETE CASCADE,
    FOREIGN KEY (TaskId) REFERENCES GroupTasks(Id) ON DELETE CASCADE,
    FOREIGN KEY (AuthorMemberId) REFERENCES GroupMembers(Id) ON DELETE CASCADE
);

-- 8. Optional task starter reference files and cover photos (distinct from completion proof)
CREATE TABLE IF NOT EXISTS TaskAttachments (
    Id                 TEXT PRIMARY KEY,
    TaskId             TEXT NOT NULL,
    AttachmentKind     TEXT NOT NULL DEFAULT 'reference',
    FileName           TEXT NOT NULL,
    StoredFilePath     TEXT NOT NULL,
    ContentType        TEXT NOT NULL,
    FileSizeBytes      INTEGER NOT NULL,
    UploadedByMemberId TEXT NULL,
    UploadedByName     TEXT NOT NULL,
    UploadedAtUtc      TEXT NOT NULL,
    FOREIGN KEY (TaskId) REFERENCES GroupTasks(Id) ON DELETE CASCADE,
    FOREIGN KEY (UploadedByMemberId) REFERENCES GroupMembers(Id) ON DELETE SET NULL
);

-- 9. Registered user accounts for authenticated sessions
CREATE TABLE IF NOT EXISTS Users (
    Id             TEXT PRIMARY KEY,
    FullName       TEXT NOT NULL,
    Email          TEXT NOT NULL UNIQUE,
    PasswordHash   TEXT NOT NULL,
    DefaultRole    TEXT NOT NULL DEFAULT 'Contributor',
    AvatarInitials TEXT NOT NULL,
    CreatedAtUtc   TEXT NOT NULL
);

-- 10. Active cookie-backed login sessions
CREATE TABLE IF NOT EXISTS UserSessions (
    Token        TEXT PRIMARY KEY,
    UserId       TEXT NOT NULL,
    ExpiresAtUtc TEXT NOT NULL,
    CreatedAtUtc TEXT NOT NULL,
    FOREIGN KEY (UserId) REFERENCES Users(Id) ON DELETE CASCADE
);

-- Query optimization indexes
CREATE INDEX IF NOT EXISTS IX_GroupMembers_GroupId ON GroupMembers(GroupId);
CREATE INDEX IF NOT EXISTS IX_GroupTasks_GroupId_Status ON GroupTasks(GroupId, Status);
CREATE INDEX IF NOT EXISTS IX_TaskRequirements_TaskId ON TaskRequirements(TaskId, OrderIndex);
CREATE INDEX IF NOT EXISTS IX_ProofSubmissions_TaskId_ReqId ON ProofSubmissions(TaskId, RequirementId);
CREATE INDEX IF NOT EXISTS IX_TimelineEvents_TaskId_CreatedAt ON TimelineEvents(TaskId, CreatedAtUtc);
CREATE INDEX IF NOT EXISTS IX_ProofAnnotations_SubmissionId ON ProofAnnotations(SubmissionId, CreatedAtUtc);
CREATE INDEX IF NOT EXISTS IX_TaskAttachments_TaskId ON TaskAttachments(TaskId, AttachmentKind, UploadedAtUtc);
CREATE INDEX IF NOT EXISTS IX_UserSessions_UserId ON UserSessions(UserId, ExpiresAtUtc);
