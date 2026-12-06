using GatedTask.Core.Enums;
using GatedTask.Core.Interfaces;
using GatedTask.Core.Models;
using GatedTask.Core.Services;
using Microsoft.Extensions.Logging;

namespace GatedTask.Infrastructure.Persistence;

/// <summary>
/// Initializes the relational SQLite schema on startup and seeds realistic academic demo data
/// when the database is newly created.
/// </summary>
public sealed class DbInitializer
{
    private readonly AppDbContext _db;
    private readonly IProofStorage _storage;
    private readonly ILogger<DbInitializer> _logger;

    /// <summary>SQLite DDL statement creating all six normalized tables and indexes idempotently.</summary>
    public const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS ProjectGroups (
            Id TEXT PRIMARY KEY,
            Name TEXT NOT NULL,
            CourseCode TEXT NOT NULL,
            Description TEXT NOT NULL DEFAULT '',
            RepositorySlug TEXT NOT NULL,
            BackgroundPhoto TEXT NULL,
            CreatedAtUtc TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS GroupMembers (
            Id TEXT PRIMARY KEY,
            GroupId TEXT NOT NULL,
            FullName TEXT NOT NULL,
            Email TEXT NOT NULL,
            Role TEXT NOT NULL,
            AvatarInitials TEXT NOT NULL,
            JoinedAtUtc TEXT NOT NULL,
            FOREIGN KEY (GroupId) REFERENCES ProjectGroups(Id) ON DELETE CASCADE
        );

        CREATE TABLE IF NOT EXISTS GroupTasks (
            Id TEXT PRIMARY KEY,
            GroupId TEXT NOT NULL,
            TaskNumber INTEGER NOT NULL,
            Title TEXT NOT NULL,
            Description TEXT NOT NULL DEFAULT '',
            Status INTEGER NOT NULL,
            Priority TEXT NOT NULL,
            AssignedMemberId TEXT NULL,
            DueDateUtc TEXT NULL,
            CreatedAtUtc TEXT NOT NULL,
            UpdatedAtUtc TEXT NOT NULL,
            CompletedAtUtc TEXT NULL,
            UNIQUE (GroupId, TaskNumber),
            FOREIGN KEY (GroupId) REFERENCES ProjectGroups(Id) ON DELETE CASCADE,
            FOREIGN KEY (AssignedMemberId) REFERENCES GroupMembers(Id) ON DELETE SET NULL
        );

        CREATE TABLE IF NOT EXISTS TaskRequirements (
            Id TEXT PRIMARY KEY,
            TaskId TEXT NOT NULL,
            Kind INTEGER NOT NULL,
            Title TEXT NOT NULL,
            Description TEXT NOT NULL DEFAULT '',
            IsMandatory INTEGER NOT NULL,
            OrderIndex INTEGER NOT NULL,
            AllowedExtensionsCsv TEXT NULL,
            MaxFileSizeBytes INTEGER NULL,
            RequiredHostPrefix TEXT NULL,
            MinimumCharacterCount INTEGER NULL,
            RequiredApprovals INTEGER NULL,
            RequiredReviewerRole TEXT NULL,
            RequireReviewerVerification INTEGER NOT NULL DEFAULT 0,
            CreatedAtUtc TEXT NOT NULL,
            FOREIGN KEY (TaskId) REFERENCES GroupTasks(Id) ON DELETE CASCADE
        );

        CREATE TABLE IF NOT EXISTS ProofSubmissions (
            Id TEXT PRIMARY KEY,
            TaskId TEXT NOT NULL,
            RequirementId TEXT NOT NULL,
            SubmittedByMemberId TEXT NOT NULL,
            Kind INTEGER NOT NULL,
            ArtifactType INTEGER NOT NULL DEFAULT 0,
            Title TEXT NULL,
            CodeLanguage TEXT NULL,
            TextContent TEXT NULL,
            PreviousTextContent TEXT NULL,
            ExternalUrl TEXT NULL,
            OriginalFileName TEXT NULL,
            StoredFilePath TEXT NULL,
            ContentType TEXT NULL,
            FileSizeBytes INTEGER NULL,
            VerificationStatus INTEGER NOT NULL,
            VerifiedByMemberId TEXT NULL,
            VerificationNotes TEXT NULL,
            SubmittedAtUtc TEXT NOT NULL,
            UpdatedAtUtc TEXT NULL,
            VerifiedAtUtc TEXT NULL,
            FOREIGN KEY (TaskId) REFERENCES GroupTasks(Id) ON DELETE CASCADE,
            FOREIGN KEY (RequirementId) REFERENCES TaskRequirements(Id) ON DELETE CASCADE,
            FOREIGN KEY (SubmittedByMemberId) REFERENCES GroupMembers(Id) ON DELETE CASCADE,
            FOREIGN KEY (VerifiedByMemberId) REFERENCES GroupMembers(Id) ON DELETE SET NULL
        );

        CREATE TABLE IF NOT EXISTS TimelineEvents (
            Id TEXT PRIMARY KEY,
            GroupId TEXT NOT NULL,
            TaskId TEXT NULL,
            ActorMemberId TEXT NULL,
            ActorName TEXT NOT NULL,
            EventType INTEGER NOT NULL,
            Summary TEXT NOT NULL,
            MetadataJson TEXT NULL,
            CreatedAtUtc TEXT NOT NULL,
            FOREIGN KEY (GroupId) REFERENCES ProjectGroups(Id) ON DELETE CASCADE,
            FOREIGN KEY (TaskId) REFERENCES GroupTasks(Id) ON DELETE CASCADE,
            FOREIGN KEY (ActorMemberId) REFERENCES GroupMembers(Id) ON DELETE SET NULL
        );

        CREATE TABLE IF NOT EXISTS ProofAnnotations (
            Id TEXT PRIMARY KEY,
            SubmissionId TEXT NOT NULL,
            TaskId TEXT NOT NULL,
            AuthorMemberId TEXT NOT NULL,
            AuthorName TEXT NOT NULL,
            AnnotationKind TEXT NOT NULL,
            HighlightColor TEXT NOT NULL DEFAULT 'yellow',
            SelectedText TEXT NULL,
            FileId TEXT NULL,
            FileType TEXT NULL,
            CommentThreadId TEXT NULL,
            PageOrBlockIndex INTEGER NULL,
            StartOffset INTEGER NULL,
            EndOffset INTEGER NULL,
            StartLine INTEGER NULL,
            StartCol INTEGER NULL,
            EndLine INTEGER NULL,
            EndCol INTEGER NULL,
            BoundingRectsJson TEXT NULL,
            CommentBody TEXT NULL,
            CreatedAtUtc TEXT NOT NULL,
            FOREIGN KEY (SubmissionId) REFERENCES ProofSubmissions(Id) ON DELETE CASCADE,
            FOREIGN KEY (TaskId) REFERENCES GroupTasks(Id) ON DELETE CASCADE,
            FOREIGN KEY (AuthorMemberId) REFERENCES GroupMembers(Id) ON DELETE CASCADE
        );

        CREATE TABLE IF NOT EXISTS TaskAttachments (
            Id TEXT PRIMARY KEY,
            TaskId TEXT NOT NULL,
            AttachmentKind TEXT NOT NULL DEFAULT 'reference',
            FileName TEXT NOT NULL,
            StoredFilePath TEXT NOT NULL,
            ContentType TEXT NOT NULL,
            FileSizeBytes INTEGER NOT NULL,
            UploadedByMemberId TEXT NULL,
            UploadedByName TEXT NOT NULL,
            UploadedAtUtc TEXT NOT NULL,
            FOREIGN KEY (TaskId) REFERENCES GroupTasks(Id) ON DELETE CASCADE,
            FOREIGN KEY (UploadedByMemberId) REFERENCES GroupMembers(Id) ON DELETE SET NULL
        );

        CREATE TABLE IF NOT EXISTS Users (
            Id TEXT PRIMARY KEY,
            FullName TEXT NOT NULL,
            Email TEXT NOT NULL UNIQUE,
            PasswordHash TEXT NOT NULL,
            DefaultRole TEXT NOT NULL DEFAULT 'Contributor',
            AvatarInitials TEXT NOT NULL,
            CreatedAtUtc TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS UserSessions (
            Token TEXT PRIMARY KEY,
            UserId TEXT NOT NULL,
            ExpiresAtUtc TEXT NOT NULL,
            CreatedAtUtc TEXT NOT NULL,
            FOREIGN KEY (UserId) REFERENCES Users(Id) ON DELETE CASCADE
        );

        CREATE TABLE IF NOT EXISTS CommentThreadReplies (
            Id TEXT PRIMARY KEY,
            ThreadRootId TEXT NOT NULL,
            ThreadKind TEXT NOT NULL DEFAULT 'annotation',
            TaskId TEXT NOT NULL,
            SubmissionId TEXT NULL,
            AuthorMemberId TEXT NULL,
            AuthorName TEXT NOT NULL,
            MessageBody TEXT NULL,
            AttachmentFileName TEXT NULL,
            AttachmentStoredPath TEXT NULL,
            AttachmentContentType TEXT NULL,
            AttachmentSizeBytes INTEGER NULL,
            CodeLanguage TEXT NULL,
            LinkedTaskId TEXT NULL,
            LinkedRequirementId TEXT NULL,
            LinkedModuleTitle TEXT NULL,
            CreatedAtUtc TEXT NOT NULL,
            FOREIGN KEY (TaskId) REFERENCES GroupTasks(Id) ON DELETE CASCADE,
            FOREIGN KEY (SubmissionId) REFERENCES ProofSubmissions(Id) ON DELETE CASCADE
        );

        CREATE INDEX IF NOT EXISTS IX_GroupMembers_GroupId ON GroupMembers(GroupId);
        CREATE INDEX IF NOT EXISTS IX_GroupTasks_GroupId_Status ON GroupTasks(GroupId, Status);
        CREATE INDEX IF NOT EXISTS IX_TaskRequirements_TaskId ON TaskRequirements(TaskId, OrderIndex);
        CREATE INDEX IF NOT EXISTS IX_ProofSubmissions_TaskId_ReqId ON ProofSubmissions(TaskId, RequirementId);
        CREATE INDEX IF NOT EXISTS IX_TimelineEvents_TaskId_CreatedAt ON TimelineEvents(TaskId, CreatedAtUtc);
        CREATE INDEX IF NOT EXISTS IX_ProofAnnotations_SubmissionId ON ProofAnnotations(SubmissionId, CreatedAtUtc);
        CREATE INDEX IF NOT EXISTS IX_TaskAttachments_TaskId ON TaskAttachments(TaskId, AttachmentKind, UploadedAtUtc);
        CREATE INDEX IF NOT EXISTS IX_UserSessions_UserId ON UserSessions(UserId, ExpiresAtUtc);
        CREATE INDEX IF NOT EXISTS IX_CommentThreadReplies_Root ON CommentThreadReplies(ThreadRootId, CreatedAtUtc);
        CREATE INDEX IF NOT EXISTS IX_CommentThreadReplies_Task ON CommentThreadReplies(TaskId, ThreadRootId);
        """;

    /// <summary>Initializes a new <see cref="DbInitializer"/>.</summary>
    public DbInitializer(AppDbContext db, IProofStorage storage, ILogger<DbInitializer> logger)
    {
        _db = db;
        _storage = storage;
        _logger = logger;
    }

    /// <summary>
    /// Ensures schema tables exist and populates initial demo groups/tasks if the database is empty.
    /// </summary>
    public async Task InitializeAsync(bool seedDemoData = true, CancellationToken cancellationToken = default)
    {
        await using (var connection = await _db.OpenConnectionAsync(cancellationToken))
        {
            await using var schemaCmd = connection.CreateCommand();
            schemaCmd.CommandText = SchemaSql;
            await schemaCmd.ExecuteNonQueryAsync(cancellationToken);

            // Idempotently add newer ProofSubmissions columns if upgrading an existing SQLite file.
            await EnsureProofSubmissionColumnsAsync(connection, cancellationToken);
            await EnsureProofAnnotationColumnsAsync(connection, cancellationToken);
        }

        if (!seedDemoData)
        {
            return;
        }

        await using var checkConnection = await _db.OpenConnectionAsync(cancellationToken);
        await EnsureSeedUsersAsync(checkConnection, cancellationToken);

        await using var countCmd = checkConnection.CreateCommand();
        countCmd.CommandText = "SELECT COUNT(*) FROM ProjectGroups;";
        var existingCount = Convert.ToInt64(await countCmd.ExecuteScalarAsync(cancellationToken));

        if (existingCount > 0)
        {
            _logger.LogInformation("Database already contains {GroupCount} group(s); skipping demo seed.", existingCount);
            return;
        }

        _logger.LogInformation("Seeding initial GatedTask demo data into SQLite database.");
        await SeedAsync(cancellationToken);
    }

    private static async Task EnsureSeedUsersAsync(Microsoft.Data.Sqlite.SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var userCountCmd = connection.CreateCommand();
        userCountCmd.CommandText = "SELECT COUNT(*) FROM Users;";
        var userCount = Convert.ToInt64(await userCountCmd.ExecuteScalarAsync(cancellationToken));
        if (userCount > 0)
        {
            return;
        }

        var demoUsers = new[]
        {
            new UserAccount(Guid.Parse("99999999-9999-9999-9999-999999999901"), "Maya Lin", "maya.lin@university.edu", PasswordHasher.Hash("Password123!"), "Lead"),
            new UserAccount(Guid.Parse("99999999-9999-9999-9999-999999999902"), "Devon Brooks", "devon.brooks@university.edu", PasswordHasher.Hash("Password123!"), "Reviewer")
        };

        foreach (var u in demoUsers)
        {
            await using var cmd = AppDbContext.CreateCommand(connection, null,
                """
                INSERT OR IGNORE INTO Users (Id, FullName, Email, PasswordHash, DefaultRole, AvatarInitials, CreatedAtUtc)
                VALUES (@Id, @FullName, @Email, @PasswordHash, @DefaultRole, @AvatarInitials, @CreatedAtUtc);
                """,
                ("@Id", u.Id.ToString()),
                ("@FullName", u.FullName),
                ("@Email", u.Email),
                ("@PasswordHash", u.PasswordHash),
                ("@DefaultRole", u.DefaultRole),
                ("@AvatarInitials", u.AvatarInitials),
                ("@CreatedAtUtc", u.CreatedAtUtc.ToUniversalTime().ToString("O")));
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async Task EnsureProofSubmissionColumnsAsync(Microsoft.Data.Sqlite.SqliteConnection connection, CancellationToken cancellationToken)
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var pragmaCmd = connection.CreateCommand())
        {
            pragmaCmd.CommandText = "PRAGMA table_info(ProofSubmissions);";
            await using var reader = await pragmaCmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                existing.Add(reader.GetString(1));
            }
        }

        var missingColumns = new (string Name, string Definition)[]
        {
            ("ArtifactType", "INTEGER NOT NULL DEFAULT 0"),
            ("Title", "TEXT NULL"),
            ("CodeLanguage", "TEXT NULL"),
            ("PreviousTextContent", "TEXT NULL"),
            ("UpdatedAtUtc", "TEXT NULL")
        };

        foreach (var (name, def) in missingColumns)
        {
            if (existing.Contains(name))
            {
                continue;
            }

            await using var alterCmd = connection.CreateCommand();
            alterCmd.CommandText = $"ALTER TABLE ProofSubmissions ADD COLUMN {name} {def};";
            await alterCmd.ExecuteNonQueryAsync(cancellationToken);
        }

        // Idempotently add ProjectGroups.BackgroundPhoto for older SQLite databases.
        var existingGroupCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var grpPragma = connection.CreateCommand())
        {
            grpPragma.CommandText = "PRAGMA table_info(ProjectGroups);";
            await using var reader = await grpPragma.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                existingGroupCols.Add(reader.GetString(1));
            }
        }

        if (!existingGroupCols.Contains("BackgroundPhoto"))
        {
            await using var alterGrp = connection.CreateCommand();
            alterGrp.CommandText = "ALTER TABLE ProjectGroups ADD COLUMN BackgroundPhoto TEXT NULL;";
            await alterGrp.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async Task EnsureProofAnnotationColumnsAsync(Microsoft.Data.Sqlite.SqliteConnection connection, CancellationToken cancellationToken)
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var pragmaCmd = connection.CreateCommand())
        {
            pragmaCmd.CommandText = "PRAGMA table_info(ProofAnnotations);";
            await using var reader = await pragmaCmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                existing.Add(reader.GetString(1));
            }
        }

        var missingColumns = new (string Name, string Definition)[]
        {
            ("FileId", "TEXT NULL"),
            ("FileType", "TEXT NULL"),
            ("CommentThreadId", "TEXT NULL"),
            ("StartLine", "INTEGER NULL"),
            ("StartCol", "INTEGER NULL"),
            ("EndLine", "INTEGER NULL"),
            ("EndCol", "INTEGER NULL"),
            ("BoundingRectsJson", "TEXT NULL")
        };

        foreach (var (name, definition) in missingColumns)
        {
            if (existing.Contains(name))
            {
                continue;
            }

            await using var alterCmd = connection.CreateCommand();
            alterCmd.CommandText = $"ALTER TABLE ProofAnnotations ADD COLUMN {name} {definition};";
            await alterCmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var backfillCmd = connection.CreateCommand();
        backfillCmd.CommandText = """
            UPDATE ProofAnnotations
            SET CommentThreadId = Id
            WHERE CommentThreadId IS NULL OR CommentThreadId = '';
            """;
        await backfillCmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task SeedAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;

        // Group 1: CS-401 Capstone Team Alpha
        var alphaGroup = new ProjectGroup(
            Guid.Parse("11111111-1111-1111-1111-111111111101"),
            "Capstone Team Alpha",
            "CS-401",
            "Senior software engineering capstone building the GatedTask proof-verified collaboration platform.",
            "cs401-alpha/gated-task",
            now.AddDays(-7));

        var maya = new GroupMember(Guid.Parse("22222222-2222-2222-2222-222222222201"), alphaGroup.Id, "Maya Lin", "maya.lin@university.edu", "Lead", now.AddDays(-7));
        var devon = new GroupMember(Guid.Parse("22222222-2222-2222-2222-222222222202"), alphaGroup.Id, "Devon Brooks", "devon.brooks@university.edu", "Reviewer", now.AddDays(-7));
        var priya = new GroupMember(Guid.Parse("22222222-2222-2222-2222-222222222203"), alphaGroup.Id, "Priya Nair", "priya.nair@university.edu", "Developer", now.AddDays(-6));
        var jordan = new GroupMember(Guid.Parse("22222222-2222-2222-2222-222222222204"), alphaGroup.Id, "Jordan Cruz", "jordan.cruz@university.edu", "Developer", now.AddDays(-6));

        // Task #1: Completed example showing all polymorphic gates satisfied
        var task1 = new GroupTask(
            Guid.Parse("33333333-3333-3333-3333-333333333301"),
            alphaGroup.Id,
            1,
            "Finalize Relational ERD & Domain Model",
            "Design normalized SQLite tables, foreign-key constraints, and polymorphic TaskRequirement hierarchy.",
            TaskLifecycleStatus.Completed,
            "High",
            maya.Id,
            now.AddDays(-2),
            now.AddDays(-6),
            now.AddDays(-2),
            now.AddDays(-2));

        var t1ReqNote = new TextNoteRequirement(
            Guid.Parse("44444444-4444-4444-4444-444444444401"),
            task1.Id,
            "Document schema normalization rationale",
            "Summarize 3NF table relationships and cascade behavior.",
            true,
            1,
            minimumCharacterCount: 40,
            requireReviewerVerification: false,
            now.AddDays(-6));

        var t1ReqApproval = new ReviewerSignOffRequirement(
            Guid.Parse("44444444-4444-4444-4444-444444444402"),
            task1.Id,
            "Reviewer architecture sign-off",
            "Requires verification from a Reviewer or Lead before closing.",
            true,
            2,
            requiredApprovals: 1,
            requiredReviewerRole: "Reviewer",
            now.AddDays(-6));

        var t1SubNote = new ProofSubmission(
            Guid.Parse("55555555-5555-5555-5555-555555555501"),
            task1.Id,
            t1ReqNote.Id,
            maya.Id,
            RequirementKind.TextNote,
            textContent: "Normalized across 6 tables (ProjectGroups, GroupMembers, GroupTasks, TaskRequirements, ProofSubmissions, TimelineEvents) with foreign keys enabled and TPH columns for polymorphic requirement evaluation.",
            verificationStatus: ProofVerificationStatus.Verified,
            verifiedByMemberId: devon.Id,
            verificationNotes: "Clean 3NF structure confirmed.",
            submittedAtUtc: now.AddDays(-3),
            verifiedAtUtc: now.AddDays(-2));

        var t1SubApproval = new ProofSubmission(
            Guid.Parse("55555555-5555-5555-5555-555555555502"),
            task1.Id,
            t1ReqApproval.Id,
            devon.Id,
            RequirementKind.Approval,
            textContent: "Reviewed ERD and foreign-key cascades; approved for implementation.",
            verificationStatus: ProofVerificationStatus.Verified,
            verifiedByMemberId: devon.Id,
            verificationNotes: "Approved by Reviewer.",
            submittedAtUtc: now.AddDays(-2),
            verifiedAtUtc: now.AddDays(-2));

        // Task #2: SubmittedForReview with 2/3 requirements met and 1 pending reviewer approval (demonstrates 409 gate block!)
        var task2 = new GroupTask(
            Guid.Parse("33333333-3333-3333-3333-333333333302"),
            alphaGroup.Id,
            2,
            "Implement Requirement-Gated Completion Engine",
            "Build TaskCompletionGate and polymorphic requirement subclasses with unit tests and verification evidence.",
            TaskLifecycleStatus.SubmittedForReview,
            "Critical",
            priya.Id,
            now.AddDays(2),
            now.AddDays(-4),
            now.AddHours(-3),
            null);

        // Store a real seed proof artifact on disk so file download works cleanly out of the box.
        using var sampleStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            "GatedTask Verification Test Log\n============================\nPassed: TaskCompletionGateTests (6/6)\nPassed: PolymorphicRequirementTests (8/8)\n"));
        var (storedPath, byteCount) = await _storage.SaveFileAsync(task2.Id, "gate-test-results.txt", sampleStream, cancellationToken);

        var t2ReqFile = new FileUploadRequirement(
            Guid.Parse("44444444-4444-4444-4444-444444444403"),
            task2.Id,
            "Attach automated test execution log",
            "Upload .txt or .pdf verification summary from xUnit test run.",
            true,
            1,
            allowedExtensionsCsv: ".txt,.pdf,.log",
            maxFileSizeBytes: 5 * 1024 * 1024,
            requireReviewerVerification: false,
            now.AddDays(-4));

        var t2ReqLink = new LinkProofRequirement(
            Guid.Parse("44444444-4444-4444-4444-444444444404"),
            task2.Id,
            "Link pull request or commit diff",
            "Provide the repository PR URL containing the completion gate logic.",
            true,
            2,
            requiredHostPrefix: "github.com",
            requireReviewerVerification: false,
            now.AddDays(-4));

        var t2ReqApproval = new ReviewerSignOffRequirement(
            Guid.Parse("44444444-4444-4444-4444-444444444405"),
            task2.Id,
            "Peer reviewer gate sign-off",
            "A Reviewer or Lead must verify the test log and PR before task completion.",
            true,
            3,
            requiredApprovals: 1,
            requiredReviewerRole: "Reviewer",
            now.AddDays(-4));

        var t2SubFile = new ProofSubmission(
            Guid.Parse("55555555-5555-5555-5555-555555555503"),
            task2.Id,
            t2ReqFile.Id,
            priya.Id,
            RequirementKind.File,
            textContent: "Automated unit test transcript attached.",
            originalFileName: "gate-test-results.txt",
            storedFilePath: storedPath,
            contentType: "text/plain",
            fileSizeBytes: byteCount,
            verificationStatus: ProofVerificationStatus.Verified,
            verifiedByMemberId: maya.Id,
            verificationNotes: "Log verified.",
            submittedAtUtc: now.AddHours(-5),
            verifiedAtUtc: now.AddHours(-4));

        var t2SubLink = new ProofSubmission(
            Guid.Parse("55555555-5555-5555-5555-555555555504"),
            task2.Id,
            t2ReqLink.Id,
            priya.Id,
            RequirementKind.Link,
            textContent: "PR #14 implements TaskCompletionGate and custom 409 blocker responses.",
            externalUrl: "https://github.com/cs401-alpha/gated-task/pull/14",
            verificationStatus: ProofVerificationStatus.Pending,
            submittedAtUtc: now.AddHours(-3));

        // Task #3: InProgress with 0/2 satisfied requirements
        var task3 = new GroupTask(
            Guid.Parse("33333333-3333-3333-3333-333333333303"),
            alphaGroup.Id,
            3,
            "Prepare Academic Defense Report & Slides",
            "Compile final architecture report PDF, member role contributions, and oral defense walkthrough notes.",
            TaskLifecycleStatus.InProgress,
            "Medium",
            jordan.Id,
            now.AddDays(5),
            now.AddDays(-1),
            now.AddHours(-1),
            null);

        var t3ReqFile = new FileUploadRequirement(
            Guid.Parse("44444444-4444-4444-4444-444444444406"),
            task3.Id,
            "Upload exported project report PDF",
            "Must be a .pdf or .docx document ready for grading submission.",
            true,
            1,
            allowedExtensionsCsv: ".pdf,.docx",
            maxFileSizeBytes: 10 * 1024 * 1024,
            requireReviewerVerification: true,
            now.AddDays(-1));

        var t3ReqNote = new TextNoteRequirement(
            Guid.Parse("44444444-4444-4444-4444-444444444407"),
            task3.Id,
            "Record defense readiness checklist note",
            "Confirm each member can explain OOP polymorphism, SQLite transactions, and 409 blocking.",
            true,
            2,
            minimumCharacterCount: 30,
            requireReviewerVerification: false,
            now.AddDays(-1));

        // Group 2: SE-302 Distributed Systems Lab
        var labGroup = new ProjectGroup(
            Guid.Parse("11111111-1111-1111-1111-111111111102"),
            "Distributed Systems Lab 4",
            "SE-302",
            "Fault-tolerant consensus simulation and lab benchmark verification.",
            "se302-lab4/raft-consensus",
            now.AddDays(-3));

        var elena = new GroupMember(Guid.Parse("22222222-2222-2222-2222-222222222205"), labGroup.Id, "Elena Vance", "elena.vance@university.edu", "Lead", now.AddDays(-3));
        var sam = new GroupMember(Guid.Parse("22222222-2222-2222-2222-222222222206"), labGroup.Id, "Samir Patel", "samir.patel@university.edu", "Developer", now.AddDays(-3));

        var labTask1 = new GroupTask(
            Guid.Parse("33333333-3333-3333-3333-333333333304"),
            labGroup.Id,
            1,
            "Benchmark Leader Election Latency",
            "Measure election recovery across 5-node cluster under packet loss.",
            TaskLifecycleStatus.Open,
            "High",
            sam.Id,
            now.AddDays(4),
            now.AddDays(-2),
            now.AddDays(-2),
            null);

        var labReqLink = new LinkProofRequirement(
            Guid.Parse("44444444-4444-4444-4444-444444444408"),
            labTask1.Id,
            "Link benchmark repository tag",
            "Submit link to tagged release with reproducible benchmark scripts.",
            true,
            1,
            requiredHostPrefix: null,
            requireReviewerVerification: false,
            now.AddDays(-2));

        var events = new[]
        {
            new TimelineEvent(Guid.NewGuid(), alphaGroup.Id, task1.Id, maya.Id, maya.FullName, TimelineEventType.TaskCreated, "Created task #1: Finalize Relational ERD & Domain Model", null, now.AddDays(-6)),
            new TimelineEvent(Guid.NewGuid(), alphaGroup.Id, task1.Id, maya.Id, maya.FullName, TimelineEventType.ProofSubmitted, "Submitted written proof for 'Document schema normalization rationale'.", null, now.AddDays(-3)),
            new TimelineEvent(Guid.NewGuid(), alphaGroup.Id, task1.Id, devon.Id, devon.FullName, TimelineEventType.TaskCompleted, "Verified reviewer sign-off and completed task #1 (100% requirements satisfied).", null, now.AddDays(-2)),

            new TimelineEvent(Guid.NewGuid(), alphaGroup.Id, task2.Id, priya.Id, priya.FullName, TimelineEventType.TaskCreated, "Created task #2: Implement Requirement-Gated Completion Engine", null, now.AddDays(-4)),
            new TimelineEvent(Guid.NewGuid(), alphaGroup.Id, task2.Id, priya.Id, priya.FullName, TimelineEventType.ProofSubmitted, "Uploaded file 'gate-test-results.txt' for automated test execution log.", null, now.AddHours(-5)),
            new TimelineEvent(Guid.NewGuid(), alphaGroup.Id, task2.Id, priya.Id, priya.FullName, TimelineEventType.ProofSubmitted, "Submitted PR link https://github.com/cs401-alpha/gated-task/pull/14 and moved task to SubmittedForReview.", null, now.AddHours(-3)),

            new TimelineEvent(Guid.NewGuid(), alphaGroup.Id, task3.Id, jordan.Id, jordan.FullName, TimelineEventType.TaskCreated, "Created task #3: Prepare Academic Defense Report & Slides", null, now.AddDays(-1)),
            new TimelineEvent(Guid.NewGuid(), labGroup.Id, labTask1.Id, elena.Id, elena.FullName, TimelineEventType.TaskCreated, "Created task #1: Benchmark Leader Election Latency", null, now.AddDays(-2))
        };

        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            foreach (var g in new[] { alphaGroup, labGroup })
            {
                await EfTaskRepository.InsertGroupInternalAsync(conn, tx, g, cancellationToken);
            }

            foreach (var m in new[] { maya, devon, priya, jordan, elena, sam })
            {
                await EfTaskRepository.InsertMemberInternalAsync(conn, tx, m, cancellationToken);
            }

            foreach (var t in new[] { task1, task2, task3, labTask1 })
            {
                await EfTaskRepository.InsertTaskInternalAsync(conn, tx, t, cancellationToken);
            }

            foreach (TaskRequirement r in new TaskRequirement[]
            {
                t1ReqNote, t1ReqApproval,
                t2ReqFile, t2ReqLink, t2ReqApproval,
                t3ReqFile, t3ReqNote,
                labReqLink
            })
            {
                await EfTaskRepository.InsertRequirementInternalAsync(conn, tx, r, cancellationToken);
            }

            foreach (var s in new[] { t1SubNote, t1SubApproval, t2SubFile, t2SubLink })
            {
                await EfTaskRepository.InsertSubmissionInternalAsync(conn, tx, s, cancellationToken);
            }

            foreach (var e in events)
            {
                await EfTaskRepository.InsertTimelineEventInternalAsync(conn, tx, e, cancellationToken);
            }
        }, cancellationToken);
    }
}
