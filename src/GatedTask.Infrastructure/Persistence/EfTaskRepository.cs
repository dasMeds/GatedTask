using System.Globalization;
using GatedTask.Core.Enums;
using GatedTask.Core.Interfaces;
using GatedTask.Core.Models;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace GatedTask.Infrastructure.Persistence;

/// <summary>
/// Relational SQLite repository implementing <see cref="IGatedTaskRepository"/> via parameterized ADO.NET
/// commands and atomic transactions through <see cref="AppDbContext"/>.
/// </summary>
public sealed class EfTaskRepository : IGatedTaskRepository
{
    private readonly AppDbContext _db;
    private readonly ILogger<EfTaskRepository> _logger;

    /// <summary>Initializes a new <see cref="EfTaskRepository"/>.</summary>
    public EfTaskRepository(AppDbContext db, ILogger<EfTaskRepository> logger)
    {
        _db = db;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ProjectGroup>> GetGroupsAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _db.OpenConnectionAsync(cancellationToken);

        var groups = new List<ProjectGroup>();
        var groupLookup = new Dictionary<Guid, ProjectGroup>();

        await using (var cmd = AppDbContext.CreateCommand(conn, null,
            "SELECT Id, Name, CourseCode, Description, RepositorySlug, BackgroundPhoto, CreatedAtUtc FROM ProjectGroups ORDER BY CreatedAtUtc ASC;"))
        await using (var reader = await cmd.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var group = MapGroup(reader);
                groups.Add(group);
                groupLookup[group.Id] = group;
            }
        }

        await using (var memberCmd = AppDbContext.CreateCommand(conn, null,
            "SELECT Id, GroupId, FullName, Email, Role, JoinedAtUtc FROM GroupMembers ORDER BY JoinedAtUtc ASC;"))
        await using (var reader = await memberCmd.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var member = MapMember(reader);
                if (groupLookup.TryGetValue(member.GroupId, out var group))
                {
                    group.AttachMember(member);
                }
            }
        }

        return groups;
    }

    /// <inheritdoc />
    public async Task<ProjectGroup?> GetGroupByIdAsync(Guid groupId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _db.OpenConnectionAsync(cancellationToken);
        return await GetGroupByIdInternalAsync(conn, null, groupId, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ProjectGroup> CreateGroupAsync(ProjectGroup group, CancellationToken cancellationToken = default)
    {
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            await InsertGroupInternalAsync(conn, tx, group, cancellationToken);
            var ev = TimelineEvent.Record(group.Id, null, null, "System", TimelineEventType.GroupCreated,
                $"Created project group '{group.Name}' ({group.CourseCode}).");
            await InsertTimelineEventInternalAsync(conn, tx, ev, cancellationToken);
        }, cancellationToken);

        _logger.LogInformation("Created project group {GroupId} ({GroupName}).", group.Id, group.Name);
        return group;
    }

    /// <inheritdoc />
    public async Task<ProjectGroup> UpdateGroupAsync(ProjectGroup group, CancellationToken cancellationToken = default)
    {
        var affected = await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            await using var cmd = AppDbContext.CreateCommand(conn, tx,
                """
                UPDATE ProjectGroups
                SET Name = @Name, CourseCode = @CourseCode, Description = @Description, RepositorySlug = @RepositorySlug
                WHERE Id = @Id;
                """,
                ("@Id", group.Id.ToString()),
                ("@Name", group.Name),
                ("@CourseCode", group.CourseCode),
                ("@Description", group.Description),
                ("@RepositorySlug", group.RepositorySlug));
            return await cmd.ExecuteNonQueryAsync(cancellationToken);
        }, cancellationToken);

        if (affected == 0)
        {
            throw new ResourceNotFoundException($"Project group '{group.Id}' was not found.");
        }

        return group;
    }

    /// <inheritdoc />
    public async Task DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken = default)
    {
        var affected = await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            await using var cmd = AppDbContext.CreateCommand(conn, tx,
                "DELETE FROM ProjectGroups WHERE Id = @Id;",
                ("@Id", groupId.ToString()));
            return await cmd.ExecuteNonQueryAsync(cancellationToken);
        }, cancellationToken);

        if (affected == 0)
        {
            throw new ResourceNotFoundException($"Project group '{groupId}' was not found.");
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, int>> GetGroupTaskCountsAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _db.OpenConnectionAsync(cancellationToken);
        await using var cmd = AppDbContext.CreateCommand(conn, null,
            "SELECT GroupId, COUNT(*) AS TaskCount FROM GroupTasks GROUP BY GroupId;");
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        var result = new Dictionary<Guid, int>();
        while (await reader.ReadAsync(cancellationToken))
        {
            result[Guid.Parse(reader.GetString(0))] = reader.GetInt32(1);
        }
        return result;
    }

    /// <inheritdoc />
    public async Task<ProjectGroup> UpdateGroupBackgroundAsync(Guid groupId, string? backgroundPhoto, CancellationToken cancellationToken = default)
    {
        var updated = await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            var existing = await GetGroupByIdInternalAsync(conn, tx, groupId, cancellationToken)
                ?? throw new ResourceNotFoundException($"Project group '{groupId}' was not found.");

            existing.UpdateBackgroundPhoto(backgroundPhoto);
            await using var cmd = AppDbContext.CreateCommand(conn, tx,
                "UPDATE ProjectGroups SET BackgroundPhoto = @BackgroundPhoto WHERE Id = @Id;",
                ("@Id", groupId.ToString()),
                ("@BackgroundPhoto", existing.BackgroundPhoto));
            await cmd.ExecuteNonQueryAsync(cancellationToken);
            return existing;
        }, cancellationToken);

        return updated;
    }

    /// <inheritdoc />
    public async Task<GroupMember> AddMemberAsync(GroupMember member, CancellationToken cancellationToken = default)
    {
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            var group = await GetGroupByIdInternalAsync(conn, tx, member.GroupId, cancellationToken)
                ?? throw new ResourceNotFoundException($"Project group '{member.GroupId}' was not found.");

            await InsertMemberInternalAsync(conn, tx, member, cancellationToken);
            var ev = TimelineEvent.Record(group.Id, null, member.Id, member.FullName, TimelineEventType.MemberAdded,
                $"Added {member.FullName} ({member.Role}) to {group.Name}.");
            await InsertTimelineEventInternalAsync(conn, tx, ev, cancellationToken);
        }, cancellationToken);

        return member;
    }

    /// <inheritdoc />
    public async Task DeleteMemberAsync(Guid groupId, Guid memberId, CancellationToken cancellationToken = default)
    {
        var affected = await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            await using var cmd = AppDbContext.CreateCommand(conn, tx,
                "DELETE FROM GroupMembers WHERE Id = @Id AND GroupId = @GroupId;",
                ("@Id", memberId.ToString()),
                ("@GroupId", groupId.ToString()));
            return await cmd.ExecuteNonQueryAsync(cancellationToken);
        }, cancellationToken);

        if (affected == 0)
        {
            throw new ResourceNotFoundException($"Member '{memberId}' was not found in group '{groupId}'.");
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<GroupTask>> GetTasksByGroupAsync(
        Guid groupId,
        TaskLifecycleStatus? statusFilter = null,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await _db.OpenConnectionAsync(cancellationToken);

        var sql = """
            SELECT Id, GroupId, TaskNumber, Title, Description, Status, Priority, AssignedMemberId, DueDateUtc, CreatedAtUtc, UpdatedAtUtc, CompletedAtUtc
            FROM GroupTasks
            WHERE GroupId = @GroupId
            """;

        var parameters = new List<(string, object?)> { ("@GroupId", groupId.ToString()) };
        if (statusFilter.HasValue)
        {
            sql += " AND Status = @Status";
            parameters.Add(("@Status", (int)statusFilter.Value));
        }

        sql += " ORDER BY TaskNumber DESC;";

        var tasks = new List<GroupTask>();
        var taskLookup = new Dictionary<Guid, GroupTask>();

        await using (var cmd = AppDbContext.CreateCommand(conn, null, sql, parameters.ToArray()))
        await using (var reader = await cmd.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var task = MapTask(reader);
                tasks.Add(task);
                taskLookup[task.Id] = task;
            }
        }

        if (tasks.Count == 0)
        {
            return tasks;
        }

        // Load requirements and submissions for all tasks in this group so checklist progress renders efficiently.
        await using (var reqCmd = AppDbContext.CreateCommand(conn, null,
            """
            SELECT r.* FROM TaskRequirements r
            INNER JOIN GroupTasks t ON t.Id = r.TaskId
            WHERE t.GroupId = @GroupId
            ORDER BY r.CreatedAtUtc DESC, r.OrderIndex DESC;
            """, ("@GroupId", groupId.ToString())))
        await using (var reader = await reqCmd.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var req = MapRequirement(reader);
                if (taskLookup.TryGetValue(req.TaskId, out var parent))
                {
                    parent.AttachRequirement(req);
                }
            }
        }

        await using (var subCmd = AppDbContext.CreateCommand(conn, null,
            """
            SELECT s.* FROM ProofSubmissions s
            INNER JOIN GroupTasks t ON t.Id = s.TaskId
            WHERE t.GroupId = @GroupId
            ORDER BY s.SubmittedAtUtc DESC;
            """, ("@GroupId", groupId.ToString())))
        await using (var reader = await subCmd.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var sub = MapSubmission(reader);
                if (taskLookup.TryGetValue(sub.TaskId, out var parent))
                {
                    parent.AttachSubmission(sub);
                }
            }
        }

        await using (var attCmd = AppDbContext.CreateCommand(conn, null,
            """
            SELECT a.* FROM TaskAttachments a
            INNER JOIN GroupTasks t ON t.Id = a.TaskId
            WHERE t.GroupId = @GroupId
            ORDER BY a.UploadedAtUtc DESC;
            """, ("@GroupId", groupId.ToString())))
        await using (var reader = await attCmd.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var attachment = MapTaskAttachment(reader);
                if (taskLookup.TryGetValue(attachment.TaskId, out var parent))
                {
                    parent.AttachTaskAttachment(attachment);
                }
            }
        }

        return tasks;
    }

    /// <inheritdoc />
    public async Task<GroupTask?> GetTaskAggregateAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _db.OpenConnectionAsync(cancellationToken);
        return await GetTaskAggregateInternalAsync(conn, null, taskId, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<int> GetNextTaskNumberAsync(Guid groupId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _db.OpenConnectionAsync(cancellationToken);
        await using var cmd = AppDbContext.CreateCommand(conn, null,
            "SELECT COALESCE(MAX(TaskNumber), 0) + 1 FROM GroupTasks WHERE GroupId = @GroupId;",
            ("@GroupId", groupId.ToString()));
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken));
    }

    /// <inheritdoc />
    public async Task<GroupTask> CreateTaskAsync(GroupTask task, TimelineEvent initialEvent, CancellationToken cancellationToken = default)
    {
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            var group = await GetGroupByIdInternalAsync(conn, tx, task.GroupId, cancellationToken)
                ?? throw new ResourceNotFoundException($"Project group '{task.GroupId}' was not found.");

            // Recompute next number inside the transaction to prevent duplicate task numbers under concurrency.
            await using var maxCmd = AppDbContext.CreateCommand(conn, tx,
                "SELECT COALESCE(MAX(TaskNumber), 0) + 1 FROM GroupTasks WHERE GroupId = @GroupId;",
                ("@GroupId", group.Id.ToString()));
            var safeNumber = Convert.ToInt32(await maxCmd.ExecuteScalarAsync(cancellationToken));

            var persistedTask = new GroupTask(
                task.Id,
                task.GroupId,
                safeNumber,
                task.Title,
                task.Description,
                task.Status,
                task.Priority,
                task.AssignedMemberId,
                task.DueDateUtc,
                task.CreatedAtUtc,
                task.UpdatedAtUtc,
                task.CompletedAtUtc);

            await InsertTaskInternalAsync(conn, tx, persistedTask, cancellationToken);

            foreach (var req in task.Requirements)
            {
                await InsertRequirementInternalAsync(conn, tx, req, cancellationToken);
                persistedTask.AttachRequirement(req);
            }

            await InsertTimelineEventInternalAsync(conn, tx, initialEvent, cancellationToken);
            persistedTask.AttachTimelineEvent(initialEvent);
            task = persistedTask;
        }, cancellationToken);

        return task;
    }

    /// <inheritdoc />
    public async Task<GroupTask> UpdateTaskAsync(GroupTask task, TimelineEvent auditEvent, CancellationToken cancellationToken = default)
    {
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            await using var cmd = AppDbContext.CreateCommand(conn, tx,
                """
                UPDATE GroupTasks
                SET Title = @Title,
                    Description = @Description,
                    Priority = @Priority,
                    AssignedMemberId = @AssignedMemberId,
                    DueDateUtc = @DueDateUtc,
                    UpdatedAtUtc = @UpdatedAtUtc
                WHERE Id = @Id;
                """,
                ("@Id", task.Id.ToString()),
                ("@Title", task.Title),
                ("@Description", task.Description),
                ("@Priority", task.Priority),
                ("@AssignedMemberId", task.AssignedMemberId?.ToString()),
                ("@DueDateUtc", FormatDate(task.DueDateUtc)),
                ("@UpdatedAtUtc", FormatDate(task.UpdatedAtUtc)));

            var affected = await cmd.ExecuteNonQueryAsync(cancellationToken);
            if (affected == 0)
            {
                throw new ResourceNotFoundException($"Task '{task.Id}' was not found.");
            }

            await InsertTimelineEventInternalAsync(conn, tx, auditEvent, cancellationToken);
        }, cancellationToken);

        return (await GetTaskAggregateAsync(task.Id, cancellationToken))!;
    }

    /// <inheritdoc />
    public async Task DeleteTaskAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        var affected = await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            await using var cmd = AppDbContext.CreateCommand(conn, tx,
                "DELETE FROM GroupTasks WHERE Id = @Id;",
                ("@Id", taskId.ToString()));
            return await cmd.ExecuteNonQueryAsync(cancellationToken);
        }, cancellationToken);

        if (affected == 0)
        {
            throw new ResourceNotFoundException($"Task '{taskId}' was not found.");
        }
    }

    /// <inheritdoc />
    public async Task<TaskRequirement> AddRequirementAsync(TaskRequirement requirement, TimelineEvent auditEvent, CancellationToken cancellationToken = default)
    {
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            var task = await GetTaskAggregateInternalAsync(conn, tx, requirement.TaskId, cancellationToken)
                ?? throw new ResourceNotFoundException($"Task '{requirement.TaskId}' was not found.");

            await InsertRequirementInternalAsync(conn, tx, requirement, cancellationToken);
            await TouchTaskTimestampInternalAsync(conn, tx, task.Id, DateTime.UtcNow, cancellationToken);
            await InsertTimelineEventInternalAsync(conn, tx, auditEvent, cancellationToken);
        }, cancellationToken);

        return requirement;
    }

    /// <inheritdoc />
    public async Task<TaskRequirement> UpdateRequirementAsync(TaskRequirement requirement, TimelineEvent auditEvent, CancellationToken cancellationToken = default)
    {
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            var (extCsv, maxBytes, hostPrefix, minChars, reqApprovals, reqRole, reqVerify) = ExtractSubclassColumns(requirement);
            await using var cmd = AppDbContext.CreateCommand(conn, tx,
                """
                UPDATE TaskRequirements
                SET Title = @Title,
                    Description = @Description,
                    IsMandatory = @IsMandatory,
                    OrderIndex = @OrderIndex,
                    AllowedExtensionsCsv = @AllowedExtensionsCsv,
                    MaxFileSizeBytes = @MaxFileSizeBytes,
                    RequiredHostPrefix = @RequiredHostPrefix,
                    MinimumCharacterCount = @MinimumCharacterCount,
                    RequiredApprovals = @RequiredApprovals,
                    RequiredReviewerRole = @RequiredReviewerRole,
                    RequireReviewerVerification = @RequireReviewerVerification
                WHERE Id = @Id AND TaskId = @TaskId;
                """,
                ("@Id", requirement.Id.ToString()),
                ("@TaskId", requirement.TaskId.ToString()),
                ("@Title", requirement.Title),
                ("@Description", requirement.Description),
                ("@IsMandatory", requirement.IsMandatory ? 1 : 0),
                ("@OrderIndex", requirement.OrderIndex),
                ("@AllowedExtensionsCsv", extCsv),
                ("@MaxFileSizeBytes", maxBytes),
                ("@RequiredHostPrefix", hostPrefix),
                ("@MinimumCharacterCount", minChars),
                ("@RequiredApprovals", reqApprovals),
                ("@RequiredReviewerRole", reqRole),
                ("@RequireReviewerVerification", reqVerify ? 1 : 0));

            if (await cmd.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                throw new ResourceNotFoundException($"Requirement '{requirement.Id}' was not found on task '{requirement.TaskId}'.");
            }

            await TouchTaskTimestampInternalAsync(conn, tx, requirement.TaskId, DateTime.UtcNow, cancellationToken);
            await InsertTimelineEventInternalAsync(conn, tx, auditEvent, cancellationToken);
        }, cancellationToken);

        return requirement;
    }

    /// <inheritdoc />
    public async Task DeleteRequirementAsync(Guid taskId, Guid requirementId, TimelineEvent auditEvent, CancellationToken cancellationToken = default)
    {
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            await using var cmd = AppDbContext.CreateCommand(conn, tx,
                "DELETE FROM TaskRequirements WHERE Id = @Id AND TaskId = @TaskId;",
                ("@Id", requirementId.ToString()),
                ("@TaskId", taskId.ToString()));

            if (await cmd.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                throw new ResourceNotFoundException($"Requirement '{requirementId}' was not found on task '{taskId}'.");
            }

            await TouchTaskTimestampInternalAsync(conn, tx, taskId, DateTime.UtcNow, cancellationToken);
            await InsertTimelineEventInternalAsync(conn, tx, auditEvent, cancellationToken);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ProofSubmission?> GetSubmissionByIdAsync(Guid submissionId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _db.OpenConnectionAsync(cancellationToken);
        await using var cmd = AppDbContext.CreateCommand(conn, null,
            "SELECT * FROM ProofSubmissions WHERE Id = @Id;",
            ("@Id", submissionId.ToString()));
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? MapSubmission(reader) : null;
    }

    /// <inheritdoc />
    public async Task<ProofSubmission> AddSubmissionAsync(
        ProofSubmission submission,
        TimelineEvent auditEvent,
        bool promoteTaskToReview = false,
        CancellationToken cancellationToken = default)
    {
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            var task = await GetTaskAggregateInternalAsync(conn, tx, submission.TaskId, cancellationToken)
                ?? throw new ResourceNotFoundException($"Task '{submission.TaskId}' was not found.");

            var requirement = task.Requirements.FirstOrDefault(r => r.Id == submission.RequirementId)
                ?? throw new ResourceNotFoundException($"Requirement '{submission.RequirementId}' was not found on task '{submission.TaskId}'.");

            if (requirement.Kind == RequirementKind.Approval && submission.ArtifactType != ProofArtifactType.Approval)
            {
                throw new DomainValidationException($"Requirement '{requirement.Title}' only accepts approval sign-offs.");
            }

            if (requirement.Kind == RequirementKind.Link && submission.ArtifactType != ProofArtifactType.Link)
            {
                throw new DomainValidationException($"Requirement '{requirement.Title}' requires an external link proof.");
            }

            await InsertSubmissionInternalAsync(conn, tx, submission, cancellationToken);

            // Optionally promote Open/InProgress/ChangesRequested tasks to SubmittedForReview when new proof arrives.
            if (promoteTaskToReview &&
                (task.Status == TaskLifecycleStatus.Open ||
                 task.Status == TaskLifecycleStatus.InProgress ||
                 task.Status == TaskLifecycleStatus.ChangesRequested))
            {
                await UpdateTaskStatusColumnsInternalAsync(conn, tx, task.Id, TaskLifecycleStatus.SubmittedForReview, DateTime.UtcNow, null, cancellationToken);
            }
            else
            {
                await TouchTaskTimestampInternalAsync(conn, tx, task.Id, DateTime.UtcNow, cancellationToken);
            }

            await InsertTimelineEventInternalAsync(conn, tx, auditEvent, cancellationToken);
        }, cancellationToken);

        return submission;
    }

    /// <inheritdoc />
    public async Task<ProofSubmission> UpdateSubmissionVerificationAsync(
        ProofSubmission submission,
        TimelineEvent auditEvent,
        TaskLifecycleStatus? updatedTaskStatus = null,
        CancellationToken cancellationToken = default)
    {
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            await using var cmd = AppDbContext.CreateCommand(conn, tx,
                """
                UPDATE ProofSubmissions
                SET VerificationStatus = @VerificationStatus,
                    VerifiedByMemberId = @VerifiedByMemberId,
                    VerificationNotes = @VerificationNotes,
                    VerifiedAtUtc = @VerifiedAtUtc
                WHERE Id = @Id;
                """,
                ("@Id", submission.Id.ToString()),
                ("@VerificationStatus", (int)submission.VerificationStatus),
                ("@VerifiedByMemberId", submission.VerifiedByMemberId?.ToString()),
                ("@VerificationNotes", submission.VerificationNotes),
                ("@VerifiedAtUtc", FormatDate(submission.VerifiedAtUtc)));

            if (await cmd.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                throw new ResourceNotFoundException($"Proof submission '{submission.Id}' was not found.");
            }

            if (updatedTaskStatus.HasValue && updatedTaskStatus.Value != TaskLifecycleStatus.Completed)
            {
                await UpdateTaskStatusColumnsInternalAsync(conn, tx, submission.TaskId, updatedTaskStatus.Value, DateTime.UtcNow, null, cancellationToken);
            }
            else
            {
                await TouchTaskTimestampInternalAsync(conn, tx, submission.TaskId, DateTime.UtcNow, cancellationToken);
            }

            await InsertTimelineEventInternalAsync(conn, tx, auditEvent, cancellationToken);
        }, cancellationToken);

        return submission;
    }

    /// <inheritdoc />
    public async Task<ProofSubmission> UpdateSubmissionContentAsync(
        ProofSubmission submission,
        TimelineEvent auditEvent,
        CancellationToken cancellationToken = default)
    {
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            await using var cmd = AppDbContext.CreateCommand(conn, tx,
                """
                UPDATE ProofSubmissions
                SET Title = @Title,
                    CodeLanguage = @CodeLanguage,
                    TextContent = @TextContent,
                    PreviousTextContent = @PreviousTextContent,
                    ExternalUrl = @ExternalUrl,
                    OriginalFileName = @OriginalFileName,
                    StoredFilePath = @StoredFilePath,
                    ContentType = @ContentType,
                    FileSizeBytes = @FileSizeBytes,
                    VerificationStatus = @VerificationStatus,
                    VerifiedByMemberId = @VerifiedByMemberId,
                    VerificationNotes = @VerificationNotes,
                    UpdatedAtUtc = @UpdatedAtUtc,
                    VerifiedAtUtc = @VerifiedAtUtc
                WHERE Id = @Id AND TaskId = @TaskId;
                """,
                ("@Id", submission.Id.ToString()),
                ("@TaskId", submission.TaskId.ToString()),
                ("@Title", submission.Title),
                ("@CodeLanguage", submission.CodeLanguage),
                ("@TextContent", submission.TextContent),
                ("@PreviousTextContent", submission.PreviousTextContent),
                ("@ExternalUrl", submission.ExternalUrl),
                ("@OriginalFileName", submission.OriginalFileName),
                ("@StoredFilePath", submission.StoredFilePath),
                ("@ContentType", submission.ContentType),
                ("@FileSizeBytes", submission.FileSizeBytes),
                ("@VerificationStatus", (int)submission.VerificationStatus),
                ("@VerifiedByMemberId", submission.VerifiedByMemberId?.ToString()),
                ("@VerificationNotes", submission.VerificationNotes),
                ("@UpdatedAtUtc", FormatDate(submission.UpdatedAtUtc)),
                ("@VerifiedAtUtc", FormatDate(submission.VerifiedAtUtc)));

            if (await cmd.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                throw new ResourceNotFoundException($"Proof submission '{submission.Id}' was not found on task '{submission.TaskId}'.");
            }

            await TouchTaskTimestampInternalAsync(conn, tx, submission.TaskId, DateTime.UtcNow, cancellationToken);
            await InsertTimelineEventInternalAsync(conn, tx, auditEvent, cancellationToken);
        }, cancellationToken);

        return submission;
    }

    /// <inheritdoc />
    public async Task DeleteSubmissionAsync(Guid taskId, Guid submissionId, TimelineEvent auditEvent, CancellationToken cancellationToken = default)
    {
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            await using var cmd = AppDbContext.CreateCommand(conn, tx,
                "DELETE FROM ProofSubmissions WHERE Id = @Id AND TaskId = @TaskId;",
                ("@Id", submissionId.ToString()),
                ("@TaskId", taskId.ToString()));

            if (await cmd.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                throw new ResourceNotFoundException($"Proof submission '{submissionId}' was not found on task '{taskId}'.");
            }

            await TouchTaskTimestampInternalAsync(conn, tx, taskId, DateTime.UtcNow, cancellationToken);
            await InsertTimelineEventInternalAsync(conn, tx, auditEvent, cancellationToken);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TimelineEvent>> GetTimelineEventsAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _db.OpenConnectionAsync(cancellationToken);
        return await GetTimelineEventsInternalAsync(conn, null, taskId, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<TimelineEvent> AddTimelineEventAsync(TimelineEvent timelineEvent, CancellationToken cancellationToken = default)
    {
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            await InsertTimelineEventInternalAsync(conn, tx, timelineEvent, cancellationToken);
        }, cancellationToken);

        return timelineEvent;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ProofAnnotation>> GetAnnotationsBySubmissionAsync(Guid submissionId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _db.OpenConnectionAsync(cancellationToken);
        var items = new List<ProofAnnotation>();
        await using var cmd = AppDbContext.CreateCommand(conn, null,
            """
            SELECT Id, SubmissionId, TaskId, AuthorMemberId, AuthorName, AnnotationKind,
                   HighlightColor, SelectedText, FileId, FileType, CommentThreadId,
                   PageOrBlockIndex, StartOffset, EndOffset, StartLine, StartCol, EndLine, EndCol, BoundingRectsJson,
                   CommentBody, CreatedAtUtc
            FROM ProofAnnotations
            WHERE SubmissionId = @SubmissionId
            ORDER BY CreatedAtUtc DESC;
            """,
            ("@SubmissionId", submissionId.ToString()));

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            items.Add(MapAnnotation(reader));
        }

        return items;
    }

    /// <inheritdoc />
    public async Task<ProofAnnotation> AddAnnotationAsync(ProofAnnotation annotation, TimelineEvent auditEvent, CancellationToken cancellationToken = default)
    {
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            await using var cmd = AppDbContext.CreateCommand(conn, tx,
                """
                INSERT INTO ProofAnnotations (
                    Id, SubmissionId, TaskId, AuthorMemberId, AuthorName, AnnotationKind,
                    HighlightColor, SelectedText, FileId, FileType, CommentThreadId,
                    PageOrBlockIndex, StartOffset, EndOffset, StartLine, StartCol, EndLine, EndCol, BoundingRectsJson,
                    CommentBody, CreatedAtUtc)
                VALUES (
                    @Id, @SubmissionId, @TaskId, @AuthorMemberId, @AuthorName, @AnnotationKind,
                    @HighlightColor, @SelectedText, @FileId, @FileType, @CommentThreadId,
                    @PageOrBlockIndex, @StartOffset, @EndOffset, @StartLine, @StartCol, @EndLine, @EndCol, @BoundingRectsJson,
                    @CommentBody, @CreatedAtUtc);
                """,
                ("@Id", annotation.Id.ToString()),
                ("@SubmissionId", annotation.SubmissionId.ToString()),
                ("@TaskId", annotation.TaskId.ToString()),
                ("@AuthorMemberId", annotation.AuthorMemberId.ToString()),
                ("@AuthorName", annotation.AuthorName),
                ("@AnnotationKind", annotation.AnnotationKind),
                ("@HighlightColor", annotation.HighlightColor),
                ("@SelectedText", annotation.SelectedText),
                ("@FileId", annotation.FileId),
                ("@FileType", annotation.FileType),
                ("@CommentThreadId", annotation.CommentThreadId.ToString()),
                ("@PageOrBlockIndex", annotation.PageOrBlockIndex),
                ("@StartOffset", annotation.StartOffset),
                ("@EndOffset", annotation.EndOffset),
                ("@StartLine", annotation.StartLine),
                ("@StartCol", annotation.StartCol),
                ("@EndLine", annotation.EndLine),
                ("@EndCol", annotation.EndCol),
                ("@BoundingRectsJson", annotation.BoundingRectsJson),
                ("@CommentBody", annotation.CommentBody),
                ("@CreatedAtUtc", FormatDate(annotation.CreatedAtUtc)));
            await cmd.ExecuteNonQueryAsync(cancellationToken);

            await TouchTaskTimestampInternalAsync(conn, tx, annotation.TaskId, DateTime.UtcNow, cancellationToken);
            await InsertTimelineEventInternalAsync(conn, tx, auditEvent, cancellationToken);
        }, cancellationToken);

        return annotation;
    }

    /// <inheritdoc />
    public async Task DeleteAnnotationAsync(Guid submissionId, Guid annotationId, CancellationToken cancellationToken = default)
    {
        var affected = await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            await using var delRepliesCmd = AppDbContext.CreateCommand(conn, tx,
                "DELETE FROM CommentThreadReplies WHERE ThreadRootId = @RootId;",
                ("@RootId", annotationId.ToString()));
            await delRepliesCmd.ExecuteNonQueryAsync(cancellationToken);

            await using var cmd = AppDbContext.CreateCommand(conn, tx,
                "DELETE FROM ProofAnnotations WHERE Id = @Id AND SubmissionId = @SubmissionId;",
                ("@Id", annotationId.ToString()),
                ("@SubmissionId", submissionId.ToString()));
            return await cmd.ExecuteNonQueryAsync(cancellationToken);
        }, cancellationToken);

        if (affected == 0)
        {
            throw new ResourceNotFoundException($"Annotation '{annotationId}' was not found.");
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CommentThreadReply>> GetThreadRepliesAsync(Guid threadRootId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _db.OpenConnectionAsync(cancellationToken);
        var items = new List<CommentThreadReply>();
        await using var cmd = AppDbContext.CreateCommand(conn, null,
            """
            SELECT Id, ThreadRootId, ThreadKind, TaskId, SubmissionId, AuthorMemberId, AuthorName,
                   MessageBody, AttachmentFileName, AttachmentStoredPath, AttachmentContentType,
                   AttachmentSizeBytes, CodeLanguage, LinkedTaskId, LinkedRequirementId,
                   LinkedModuleTitle, CreatedAtUtc
            FROM CommentThreadReplies
            WHERE ThreadRootId = @ThreadRootId
            ORDER BY CreatedAtUtc ASC;
            """,
            ("@ThreadRootId", threadRootId.ToString()));

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            items.Add(MapThreadReply(reader));
        }

        return items;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, int>> GetThreadReplyCountsByTaskAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _db.OpenConnectionAsync(cancellationToken);
        var counts = new Dictionary<Guid, int>();
        await using var cmd = AppDbContext.CreateCommand(conn, null,
            """
            SELECT ThreadRootId, COUNT(*) AS ReplyCount
            FROM CommentThreadReplies
            WHERE TaskId = @TaskId
            GROUP BY ThreadRootId;
            """,
            ("@TaskId", taskId.ToString()));

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (Guid.TryParse(reader.GetString(0), out var rootId))
            {
                counts[rootId] = reader.GetInt32(1);
            }
        }

        return counts;
    }

    /// <inheritdoc />
    public async Task<CommentThreadReply?> GetThreadReplyByIdAsync(Guid replyId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _db.OpenConnectionAsync(cancellationToken);
        await using var cmd = AppDbContext.CreateCommand(conn, null,
            """
            SELECT Id, ThreadRootId, ThreadKind, TaskId, SubmissionId, AuthorMemberId, AuthorName,
                   MessageBody, AttachmentFileName, AttachmentStoredPath, AttachmentContentType,
                   AttachmentSizeBytes, CodeLanguage, LinkedTaskId, LinkedRequirementId,
                   LinkedModuleTitle, CreatedAtUtc
            FROM CommentThreadReplies
            WHERE Id = @Id
            LIMIT 1;
            """,
            ("@Id", replyId.ToString()));

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? MapThreadReply(reader) : null;
    }

    /// <inheritdoc />
    public async Task<CommentThreadReply> AddThreadReplyAsync(CommentThreadReply reply, TimelineEvent auditEvent, CancellationToken cancellationToken = default)
    {
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            await using var cmd = AppDbContext.CreateCommand(conn, tx,
                """
                INSERT INTO CommentThreadReplies (
                    Id, ThreadRootId, ThreadKind, TaskId, SubmissionId, AuthorMemberId, AuthorName,
                    MessageBody, AttachmentFileName, AttachmentStoredPath, AttachmentContentType,
                    AttachmentSizeBytes, CodeLanguage, LinkedTaskId, LinkedRequirementId,
                    LinkedModuleTitle, CreatedAtUtc)
                VALUES (
                    @Id, @ThreadRootId, @ThreadKind, @TaskId, @SubmissionId, @AuthorMemberId, @AuthorName,
                    @MessageBody, @AttachmentFileName, @AttachmentStoredPath, @AttachmentContentType,
                    @AttachmentSizeBytes, @CodeLanguage, @LinkedTaskId, @LinkedRequirementId,
                    @LinkedModuleTitle, @CreatedAtUtc);
                """,
                ("@Id", reply.Id.ToString()),
                ("@ThreadRootId", reply.ThreadRootId.ToString()),
                ("@ThreadKind", reply.ThreadKind),
                ("@TaskId", reply.TaskId.ToString()),
                ("@SubmissionId", reply.SubmissionId?.ToString()),
                ("@AuthorMemberId", reply.AuthorMemberId?.ToString()),
                ("@AuthorName", reply.AuthorName),
                ("@MessageBody", reply.MessageBody),
                ("@AttachmentFileName", reply.AttachmentFileName),
                ("@AttachmentStoredPath", reply.AttachmentStoredPath),
                ("@AttachmentContentType", reply.AttachmentContentType),
                ("@AttachmentSizeBytes", reply.AttachmentSizeBytes),
                ("@CodeLanguage", reply.CodeLanguage),
                ("@LinkedTaskId", reply.LinkedTaskId?.ToString()),
                ("@LinkedRequirementId", reply.LinkedRequirementId?.ToString()),
                ("@LinkedModuleTitle", reply.LinkedModuleTitle),
                ("@CreatedAtUtc", FormatDate(reply.CreatedAtUtc)));
            await cmd.ExecuteNonQueryAsync(cancellationToken);

            await TouchTaskTimestampInternalAsync(conn, tx, reply.TaskId, DateTime.UtcNow, cancellationToken);
            await InsertTimelineEventInternalAsync(conn, tx, auditEvent, cancellationToken);
        }, cancellationToken);

        return reply;
    }

    /// <inheritdoc />
    public async Task<string?> DeleteThreadReplyAsync(Guid replyId, CancellationToken cancellationToken = default)
    {
        var existing = await GetThreadReplyByIdAsync(replyId, cancellationToken)
            ?? throw new ResourceNotFoundException($"Thread reply '{replyId}' was not found.");

        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            await using var cmd = AppDbContext.CreateCommand(conn, tx,
                "DELETE FROM CommentThreadReplies WHERE Id = @Id;",
                ("@Id", replyId.ToString()));
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }, cancellationToken);

        return existing.AttachmentStoredPath;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TaskAttachment>> GetTaskAttachmentsAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _db.OpenConnectionAsync(cancellationToken);
        var list = new List<TaskAttachment>();
        await using var cmd = AppDbContext.CreateCommand(conn, null,
            "SELECT * FROM TaskAttachments WHERE TaskId = @TaskId ORDER BY UploadedAtUtc DESC;",
            ("@TaskId", taskId.ToString()));
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(MapTaskAttachment(reader));
        }
        return list;
    }

    /// <inheritdoc />
    public async Task<TaskAttachment> AddTaskAttachmentAsync(TaskAttachment attachment, TimelineEvent? auditEvent = null, CancellationToken cancellationToken = default)
    {
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            var existsCmd = AppDbContext.CreateCommand(conn, tx,
                "SELECT COUNT(*) FROM GroupTasks WHERE Id = @TaskId;",
                ("@TaskId", attachment.TaskId.ToString()));
            if (Convert.ToInt64(await existsCmd.ExecuteScalarAsync(cancellationToken)) == 0)
            {
                throw new ResourceNotFoundException($"Task '{attachment.TaskId}' was not found.");
            }

            // Cover photos are singleton per task: replace existing cover row cleanly inside transaction.
            if (attachment.AttachmentKind == "cover")
            {
                await using var delCoverCmd = AppDbContext.CreateCommand(conn, tx,
                    "DELETE FROM TaskAttachments WHERE TaskId = @TaskId AND AttachmentKind = 'cover';",
                    ("@TaskId", attachment.TaskId.ToString()));
                await delCoverCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            await using var cmd = AppDbContext.CreateCommand(conn, tx,
                """
                INSERT INTO TaskAttachments (
                    Id, TaskId, AttachmentKind, FileName, StoredFilePath,
                    ContentType, FileSizeBytes, UploadedByMemberId, UploadedByName, UploadedAtUtc)
                VALUES (
                    @Id, @TaskId, @AttachmentKind, @FileName, @StoredFilePath,
                    @ContentType, @FileSizeBytes, @UploadedByMemberId, @UploadedByName, @UploadedAtUtc);
                """,
                ("@Id", attachment.Id.ToString()),
                ("@TaskId", attachment.TaskId.ToString()),
                ("@AttachmentKind", attachment.AttachmentKind),
                ("@FileName", attachment.FileName),
                ("@StoredFilePath", attachment.StoredFilePath),
                ("@ContentType", attachment.ContentType),
                ("@FileSizeBytes", attachment.FileSizeBytes),
                ("@UploadedByMemberId", attachment.UploadedByMemberId?.ToString()),
                ("@UploadedByName", attachment.UploadedByName),
                ("@UploadedAtUtc", FormatDate(attachment.UploadedAtUtc)));
            await cmd.ExecuteNonQueryAsync(cancellationToken);

            await TouchTaskTimestampInternalAsync(conn, tx, attachment.TaskId, DateTime.UtcNow, cancellationToken);
            if (auditEvent is not null)
            {
                await InsertTimelineEventInternalAsync(conn, tx, auditEvent, cancellationToken);
            }
        }, cancellationToken);

        return attachment;
    }

    /// <inheritdoc />
    public async Task<TaskAttachment?> DeleteTaskAttachmentAsync(Guid taskId, Guid attachmentId, TimelineEvent? auditEvent = null, CancellationToken cancellationToken = default)
    {
        return await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            TaskAttachment? existing = null;
            await using (var findCmd = AppDbContext.CreateCommand(conn, tx,
                "SELECT * FROM TaskAttachments WHERE Id = @Id AND TaskId = @TaskId;",
                ("@Id", attachmentId.ToString()),
                ("@TaskId", taskId.ToString())))
            await using (var reader = await findCmd.ExecuteReaderAsync(cancellationToken))
            {
                if (await reader.ReadAsync(cancellationToken))
                {
                    existing = MapTaskAttachment(reader);
                }
            }

            if (existing is null)
            {
                return null;
            }

            await using (var delCmd = AppDbContext.CreateCommand(conn, tx,
                "DELETE FROM TaskAttachments WHERE Id = @Id AND TaskId = @TaskId;",
                ("@Id", attachmentId.ToString()),
                ("@TaskId", taskId.ToString())))
            {
                await delCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            await TouchTaskTimestampInternalAsync(conn, tx, taskId, DateTime.UtcNow, cancellationToken);
            if (auditEvent is not null)
            {
                await InsertTimelineEventInternalAsync(conn, tx, auditEvent, cancellationToken);
            }

            return existing;
        }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<UserAccount> CreateUserAsync(UserAccount user, CancellationToken cancellationToken = default)
    {
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            await using var dupCmd = AppDbContext.CreateCommand(conn, tx,
                "SELECT COUNT(*) FROM Users WHERE LOWER(Email) = LOWER(@Email);",
                ("@Email", user.Email));
            if (Convert.ToInt64(await dupCmd.ExecuteScalarAsync(cancellationToken)) > 0)
            {
                throw new DomainValidationException($"An account with email '{user.Email}' already exists.");
            }

            await using var cmd = AppDbContext.CreateCommand(conn, tx,
                """
                INSERT INTO Users (Id, FullName, Email, PasswordHash, DefaultRole, AvatarInitials, CreatedAtUtc)
                VALUES (@Id, @FullName, @Email, @PasswordHash, @DefaultRole, @AvatarInitials, @CreatedAtUtc);
                """,
                ("@Id", user.Id.ToString()),
                ("@FullName", user.FullName),
                ("@Email", user.Email),
                ("@PasswordHash", user.PasswordHash),
                ("@DefaultRole", user.DefaultRole),
                ("@AvatarInitials", user.AvatarInitials),
                ("@CreatedAtUtc", FormatDate(user.CreatedAtUtc)));
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }, cancellationToken);

        return user;
    }

    /// <inheritdoc />
    public async Task<UserAccount?> GetUserByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        await using var conn = await _db.OpenConnectionAsync(cancellationToken);
        await using var cmd = AppDbContext.CreateCommand(conn, null,
            "SELECT * FROM Users WHERE LOWER(Email) = LOWER(@Email) LIMIT 1;",
            ("@Email", email.Trim()));
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? MapUserAccount(reader) : null;
    }

    /// <inheritdoc />
    public async Task<UserAccount?> GetUserByIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _db.OpenConnectionAsync(cancellationToken);
        await using var cmd = AppDbContext.CreateCommand(conn, null,
            "SELECT * FROM Users WHERE Id = @Id LIMIT 1;",
            ("@Id", userId.ToString()));
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? MapUserAccount(reader) : null;
    }

    /// <inheritdoc />
    public async Task UpdateUserPasswordAsync(UserAccount user, CancellationToken cancellationToken = default)
    {
        await using var conn = await _db.OpenConnectionAsync(cancellationToken);
        await using var cmd = AppDbContext.CreateCommand(conn, null,
            "UPDATE Users SET PasswordHash = @PasswordHash WHERE Id = @Id;",
            ("@PasswordHash", user.PasswordHash),
            ("@Id", user.Id.ToString()));

        if (await cmd.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            throw new ResourceNotFoundException($"User '{user.Id}' was not found.");
        }
    }

    /// <inheritdoc />
    public async Task UpdateUserProfileAsync(UserAccount user, CancellationToken cancellationToken = default)
    {
        await using var conn = await _db.OpenConnectionAsync(cancellationToken);
        await using var cmd = AppDbContext.CreateCommand(conn, null,
            "UPDATE Users SET FullName = @FullName, AvatarInitials = @AvatarInitials WHERE Id = @Id;",
            ("@FullName", user.FullName),
            ("@AvatarInitials", user.AvatarInitials),
            ("@Id", user.Id.ToString()));

        if (await cmd.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            throw new ResourceNotFoundException($"User '{user.Id}' was not found.");
        }
    }

    /// <inheritdoc />
    public async Task<AuthSession> CreateSessionAsync(AuthSession session, CancellationToken cancellationToken = default)
    {
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            await using var pruneCmd = AppDbContext.CreateCommand(conn, tx,
                "DELETE FROM UserSessions WHERE ExpiresAtUtc <= @Now;",
                ("@Now", FormatDate(DateTime.UtcNow)));
            await pruneCmd.ExecuteNonQueryAsync(cancellationToken);

            await using var cmd = AppDbContext.CreateCommand(conn, tx,
                """
                INSERT INTO UserSessions (Token, UserId, ExpiresAtUtc, CreatedAtUtc)
                VALUES (@Token, @UserId, @ExpiresAtUtc, @CreatedAtUtc);
                """,
                ("@Token", session.Token),
                ("@UserId", session.UserId.ToString()),
                ("@ExpiresAtUtc", FormatDate(session.ExpiresAtUtc)),
                ("@CreatedAtUtc", FormatDate(session.CreatedAtUtc)));
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }, cancellationToken);

        return session;
    }

    /// <inheritdoc />
    public async Task<UserAccount?> GetUserBySessionTokenAsync(string token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        await using var conn = await _db.OpenConnectionAsync(cancellationToken);
        await using var cmd = AppDbContext.CreateCommand(conn, null,
            """
            SELECT u.* FROM UserSessions s
            INNER JOIN Users u ON u.Id = s.UserId
            WHERE s.Token = @Token AND s.ExpiresAtUtc > @Now
            LIMIT 1;
            """,
            ("@Token", token.Trim()),
            ("@Now", FormatDate(DateTime.UtcNow)));
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? MapUserAccount(reader) : null;
    }

    /// <inheritdoc />
    public async Task DeleteSessionAsync(string token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token)) return;
        await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            await using var cmd = AppDbContext.CreateCommand(conn, tx,
                "DELETE FROM UserSessions WHERE Token = @Token;",
                ("@Token", token.Trim()));
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<GroupTask> TransitionTaskStatusAsync(
        Guid taskId,
        TaskLifecycleStatus targetStatus,
        Guid? actorMemberId,
        string actorName,
        ITaskCompletionGate gate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gate);

        TaskCompletionBlockedException? blockedException = null;
        TimelineEvent? blockedAuditEvent = null;

        var updated = await _db.ExecuteInTransactionAsync(async (conn, tx) =>
        {
            var task = await GetTaskAggregateInternalAsync(conn, tx, taskId, cancellationToken)
                ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");

            var group = await GetGroupByIdInternalAsync(conn, tx, task.GroupId, cancellationToken);
            var membersById = group?.Members.ToDictionary(m => m.Id);

            if (targetStatus == TaskLifecycleStatus.Completed)
            {
                var evaluation = gate.Evaluate(task, membersById);
                try
                {
                    task.TransitionStatus(TaskLifecycleStatus.Completed, evaluation);
                }
                catch (TaskCompletionBlockedException ex)
                {
                    // Capture blocked event so we can persist the audit trail right after transaction returns.
                    blockedException = ex;
                    var blockerTitles = string.Join("; ", ex.Blockers.Select(b => b.Title));
                    blockedAuditEvent = TimelineEvent.Record(
                        task.GroupId,
                        task.Id,
                        actorMemberId,
                        actorName,
                        TimelineEventType.CompletionBlocked,
                        $"Completion blocked ({ex.Blockers.Count} unmet requirement(s)): {blockerTitles}");
                    return task;
                }

                await UpdateTaskStatusColumnsInternalAsync(conn, tx, task.Id, task.Status, task.UpdatedAtUtc, task.CompletedAtUtc, cancellationToken);
                var completedEvent = TimelineEvent.Record(
                    task.GroupId,
                    task.Id,
                    actorMemberId,
                    actorName,
                    TimelineEventType.TaskCompleted,
                    $"All {evaluation.MandatoryRequirements} mandatory requirement(s) passed; task #{task.TaskNumber} marked Completed.");
                await InsertTimelineEventInternalAsync(conn, tx, completedEvent, cancellationToken);
                return task;
            }

            var previousStatus = task.Status;
            task.TransitionStatus(targetStatus);
            await UpdateTaskStatusColumnsInternalAsync(conn, tx, task.Id, task.Status, task.UpdatedAtUtc, task.CompletedAtUtc, cancellationToken);

            var statusEvent = TimelineEvent.Record(
                task.GroupId,
                task.Id,
                actorMemberId,
                actorName,
                TimelineEventType.StatusChanged,
                $"Changed status from {previousStatus} to {targetStatus}.");
            await InsertTimelineEventInternalAsync(conn, tx, statusEvent, cancellationToken);
            return task;
        }, cancellationToken);

        if (blockedException is not null)
        {
            if (blockedAuditEvent is not null)
            {
                await AddTimelineEventAsync(blockedAuditEvent, cancellationToken);
            }

            _logger.LogWarning("Task {TaskId} completion blocked with {BlockerCount} unmet requirements.", taskId, blockedException.Blockers.Count);
            throw blockedException;
        }

        return (await GetTaskAggregateAsync(updated.Id, cancellationToken))!;
    }

    // Internal static helpers reused by DbInitializer so SQL inserts stay DRY.

    internal static async Task InsertGroupInternalAsync(SqliteConnection conn, SqliteTransaction tx, ProjectGroup group, CancellationToken ct)
    {
        await using var cmd = AppDbContext.CreateCommand(conn, tx,
            """
            INSERT INTO ProjectGroups (Id, Name, CourseCode, Description, RepositorySlug, BackgroundPhoto, CreatedAtUtc)
            VALUES (@Id, @Name, @CourseCode, @Description, @RepositorySlug, @BackgroundPhoto, @CreatedAtUtc);
            """,
            ("@Id", group.Id.ToString()),
            ("@Name", group.Name),
            ("@CourseCode", group.CourseCode),
            ("@Description", group.Description),
            ("@RepositorySlug", group.RepositorySlug),
            ("@BackgroundPhoto", group.BackgroundPhoto),
            ("@CreatedAtUtc", FormatDate(group.CreatedAtUtc)));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    internal static async Task InsertMemberInternalAsync(SqliteConnection conn, SqliteTransaction tx, GroupMember member, CancellationToken ct)
    {
        await using var cmd = AppDbContext.CreateCommand(conn, tx,
            """
            INSERT INTO GroupMembers (Id, GroupId, FullName, Email, Role, AvatarInitials, JoinedAtUtc)
            VALUES (@Id, @GroupId, @FullName, @Email, @Role, @AvatarInitials, @JoinedAtUtc);
            """,
            ("@Id", member.Id.ToString()),
            ("@GroupId", member.GroupId.ToString()),
            ("@FullName", member.FullName),
            ("@Email", member.Email),
            ("@Role", member.Role),
            ("@AvatarInitials", member.AvatarInitials),
            ("@JoinedAtUtc", FormatDate(member.JoinedAtUtc)));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    internal static async Task InsertTaskInternalAsync(SqliteConnection conn, SqliteTransaction tx, GroupTask task, CancellationToken ct)
    {
        await using var cmd = AppDbContext.CreateCommand(conn, tx,
            """
            INSERT INTO GroupTasks (Id, GroupId, TaskNumber, Title, Description, Status, Priority, AssignedMemberId, DueDateUtc, CreatedAtUtc, UpdatedAtUtc, CompletedAtUtc)
            VALUES (@Id, @GroupId, @TaskNumber, @Title, @Description, @Status, @Priority, @AssignedMemberId, @DueDateUtc, @CreatedAtUtc, @UpdatedAtUtc, @CompletedAtUtc);
            """,
            ("@Id", task.Id.ToString()),
            ("@GroupId", task.GroupId.ToString()),
            ("@TaskNumber", task.TaskNumber),
            ("@Title", task.Title),
            ("@Description", task.Description),
            ("@Status", (int)task.Status),
            ("@Priority", task.Priority),
            ("@AssignedMemberId", task.AssignedMemberId?.ToString()),
            ("@DueDateUtc", FormatDate(task.DueDateUtc)),
            ("@CreatedAtUtc", FormatDate(task.CreatedAtUtc)),
            ("@UpdatedAtUtc", FormatDate(task.UpdatedAtUtc)),
            ("@CompletedAtUtc", FormatDate(task.CompletedAtUtc)));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    internal static async Task InsertRequirementInternalAsync(SqliteConnection conn, SqliteTransaction tx, TaskRequirement req, CancellationToken ct)
    {
        var (extCsv, maxBytes, hostPrefix, minChars, reqApprovals, reqRole, reqVerify) = ExtractSubclassColumns(req);
        await using var cmd = AppDbContext.CreateCommand(conn, tx,
            """
            INSERT INTO TaskRequirements (
                Id, TaskId, Kind, Title, Description, IsMandatory, OrderIndex,
                AllowedExtensionsCsv, MaxFileSizeBytes, RequiredHostPrefix,
                MinimumCharacterCount, RequiredApprovals, RequiredReviewerRole,
                RequireReviewerVerification, CreatedAtUtc)
            VALUES (
                @Id, @TaskId, @Kind, @Title, @Description, @IsMandatory, @OrderIndex,
                @AllowedExtensionsCsv, @MaxFileSizeBytes, @RequiredHostPrefix,
                @MinimumCharacterCount, @RequiredApprovals, @RequiredReviewerRole,
                @RequireReviewerVerification, @CreatedAtUtc);
            """,
            ("@Id", req.Id.ToString()),
            ("@TaskId", req.TaskId.ToString()),
            ("@Kind", (int)req.Kind),
            ("@Title", req.Title),
            ("@Description", req.Description),
            ("@IsMandatory", req.IsMandatory ? 1 : 0),
            ("@OrderIndex", req.OrderIndex),
            ("@AllowedExtensionsCsv", extCsv),
            ("@MaxFileSizeBytes", maxBytes),
            ("@RequiredHostPrefix", hostPrefix),
            ("@MinimumCharacterCount", minChars),
            ("@RequiredApprovals", reqApprovals),
            ("@RequiredReviewerRole", reqRole),
            ("@RequireReviewerVerification", reqVerify ? 1 : 0),
            ("@CreatedAtUtc", FormatDate(req.CreatedAtUtc)));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    internal static async Task InsertSubmissionInternalAsync(SqliteConnection conn, SqliteTransaction tx, ProofSubmission sub, CancellationToken ct)
    {
        await using var cmd = AppDbContext.CreateCommand(conn, tx,
            """
            INSERT INTO ProofSubmissions (
                Id, TaskId, RequirementId, SubmittedByMemberId, Kind, ArtifactType,
                Title, CodeLanguage, TextContent, PreviousTextContent, ExternalUrl,
                OriginalFileName, StoredFilePath, ContentType, FileSizeBytes,
                VerificationStatus, VerifiedByMemberId, VerificationNotes,
                SubmittedAtUtc, UpdatedAtUtc, VerifiedAtUtc)
            VALUES (
                @Id, @TaskId, @RequirementId, @SubmittedByMemberId, @Kind, @ArtifactType,
                @Title, @CodeLanguage, @TextContent, @PreviousTextContent, @ExternalUrl,
                @OriginalFileName, @StoredFilePath, @ContentType, @FileSizeBytes,
                @VerificationStatus, @VerifiedByMemberId, @VerificationNotes,
                @SubmittedAtUtc, @UpdatedAtUtc, @VerifiedAtUtc);
            """,
            ("@Id", sub.Id.ToString()),
            ("@TaskId", sub.TaskId.ToString()),
            ("@RequirementId", sub.RequirementId.ToString()),
            ("@SubmittedByMemberId", sub.SubmittedByMemberId.ToString()),
            ("@Kind", (int)sub.Kind),
            ("@ArtifactType", (int)sub.ArtifactType),
            ("@Title", sub.Title),
            ("@CodeLanguage", sub.CodeLanguage),
            ("@TextContent", sub.TextContent),
            ("@PreviousTextContent", sub.PreviousTextContent),
            ("@ExternalUrl", sub.ExternalUrl),
            ("@OriginalFileName", sub.OriginalFileName),
            ("@StoredFilePath", sub.StoredFilePath),
            ("@ContentType", sub.ContentType),
            ("@FileSizeBytes", sub.FileSizeBytes),
            ("@VerificationStatus", (int)sub.VerificationStatus),
            ("@VerifiedByMemberId", sub.VerifiedByMemberId?.ToString()),
            ("@VerificationNotes", sub.VerificationNotes),
            ("@SubmittedAtUtc", FormatDate(sub.SubmittedAtUtc)),
            ("@UpdatedAtUtc", FormatDate(sub.UpdatedAtUtc)),
            ("@VerifiedAtUtc", FormatDate(sub.VerifiedAtUtc)));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    internal static async Task InsertTimelineEventInternalAsync(SqliteConnection conn, SqliteTransaction tx, TimelineEvent ev, CancellationToken ct)
    {
        await using var cmd = AppDbContext.CreateCommand(conn, tx,
            """
            INSERT INTO TimelineEvents (Id, GroupId, TaskId, ActorMemberId, ActorName, EventType, Summary, MetadataJson, CreatedAtUtc)
            VALUES (@Id, @GroupId, @TaskId, @ActorMemberId, @ActorName, @EventType, @Summary, @MetadataJson, @CreatedAtUtc);
            """,
            ("@Id", ev.Id.ToString()),
            ("@GroupId", ev.GroupId.ToString()),
            ("@TaskId", ev.TaskId?.ToString()),
            ("@ActorMemberId", ev.ActorMemberId?.ToString()),
            ("@ActorName", ev.ActorName),
            ("@EventType", (int)ev.EventType),
            ("@Summary", ev.Summary),
            ("@MetadataJson", ev.MetadataJson),
            ("@CreatedAtUtc", FormatDate(ev.CreatedAtUtc)));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task TouchTaskTimestampInternalAsync(SqliteConnection conn, SqliteTransaction tx, Guid taskId, DateTime utcNow, CancellationToken ct)
    {
        await using var cmd = AppDbContext.CreateCommand(conn, tx,
            "UPDATE GroupTasks SET UpdatedAtUtc = @UpdatedAtUtc WHERE Id = @Id;",
            ("@Id", taskId.ToString()),
            ("@UpdatedAtUtc", FormatDate(utcNow)));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task UpdateTaskStatusColumnsInternalAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        Guid taskId,
        TaskLifecycleStatus status,
        DateTime updatedAtUtc,
        DateTime? completedAtUtc,
        CancellationToken ct)
    {
        await using var cmd = AppDbContext.CreateCommand(conn, tx,
            """
            UPDATE GroupTasks
            SET Status = @Status, UpdatedAtUtc = @UpdatedAtUtc, CompletedAtUtc = @CompletedAtUtc
            WHERE Id = @Id;
            """,
            ("@Id", taskId.ToString()),
            ("@Status", (int)status),
            ("@UpdatedAtUtc", FormatDate(updatedAtUtc)),
            ("@CompletedAtUtc", FormatDate(completedAtUtc)));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<ProjectGroup?> GetGroupByIdInternalAsync(SqliteConnection conn, SqliteTransaction? tx, Guid groupId, CancellationToken ct)
    {
        ProjectGroup? group = null;
        await using (var cmd = AppDbContext.CreateCommand(conn, tx,
            "SELECT Id, Name, CourseCode, Description, RepositorySlug, BackgroundPhoto, CreatedAtUtc FROM ProjectGroups WHERE Id = @Id;",
            ("@Id", groupId.ToString())))
        await using (var reader = await cmd.ExecuteReaderAsync(ct))
        {
            if (await reader.ReadAsync(ct))
            {
                group = MapGroup(reader);
            }
        }

        if (group is null)
        {
            return null;
        }

        await using (var memberCmd = AppDbContext.CreateCommand(conn, tx,
            "SELECT Id, GroupId, FullName, Email, Role, JoinedAtUtc FROM GroupMembers WHERE GroupId = @GroupId ORDER BY JoinedAtUtc ASC;",
            ("@GroupId", groupId.ToString())))
        await using (var reader = await memberCmd.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                group.AttachMember(MapMember(reader));
            }
        }

        return group;
    }

    private static async Task<GroupTask?> GetTaskAggregateInternalAsync(SqliteConnection conn, SqliteTransaction? tx, Guid taskId, CancellationToken ct)
    {
        GroupTask? task = null;
        await using (var cmd = AppDbContext.CreateCommand(conn, tx,
            "SELECT Id, GroupId, TaskNumber, Title, Description, Status, Priority, AssignedMemberId, DueDateUtc, CreatedAtUtc, UpdatedAtUtc, CompletedAtUtc FROM GroupTasks WHERE Id = @Id;",
            ("@Id", taskId.ToString())))
        await using (var reader = await cmd.ExecuteReaderAsync(ct))
        {
            if (await reader.ReadAsync(ct))
            {
                task = MapTask(reader);
            }
        }

        if (task is null)
        {
            return null;
        }

        await using (var reqCmd = AppDbContext.CreateCommand(conn, tx,
            "SELECT * FROM TaskRequirements WHERE TaskId = @TaskId ORDER BY CreatedAtUtc DESC, OrderIndex DESC;",
            ("@TaskId", taskId.ToString())))
        await using (var reader = await reqCmd.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                task.AttachRequirement(MapRequirement(reader));
            }
        }

        await using (var subCmd = AppDbContext.CreateCommand(conn, tx,
            "SELECT * FROM ProofSubmissions WHERE TaskId = @TaskId ORDER BY SubmittedAtUtc DESC;",
            ("@TaskId", taskId.ToString())))
        await using (var reader = await subCmd.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                task.AttachSubmission(MapSubmission(reader));
            }
        }

        foreach (var ev in await GetTimelineEventsInternalAsync(conn, tx, taskId, ct))
        {
            task.AttachTimelineEvent(ev);
        }

        await using (var attCmd = AppDbContext.CreateCommand(conn, tx,
            "SELECT * FROM TaskAttachments WHERE TaskId = @TaskId ORDER BY UploadedAtUtc DESC;",
            ("@TaskId", taskId.ToString())))
        await using (var reader = await attCmd.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                task.AttachTaskAttachment(MapTaskAttachment(reader));
            }
        }

        return task;
    }

    private static async Task<IReadOnlyList<TimelineEvent>> GetTimelineEventsInternalAsync(SqliteConnection conn, SqliteTransaction? tx, Guid taskId, CancellationToken ct)
    {
        var events = new List<TimelineEvent>();
        await using var cmd = AppDbContext.CreateCommand(conn, tx,
            "SELECT Id, GroupId, TaskId, ActorMemberId, ActorName, EventType, Summary, MetadataJson, CreatedAtUtc FROM TimelineEvents WHERE TaskId = @TaskId ORDER BY CreatedAtUtc DESC;",
            ("@TaskId", taskId.ToString()));
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            events.Add(MapTimelineEvent(reader));
        }
        return events;
    }

    private static ProjectGroup MapGroup(SqliteDataReader r) => new(
        Guid.Parse(r.GetString(r.GetOrdinal("Id"))),
        r.GetString(r.GetOrdinal("Name")),
        r.GetString(r.GetOrdinal("CourseCode")),
        r.GetString(r.GetOrdinal("Description")),
        r.GetString(r.GetOrdinal("RepositorySlug")),
        ParseDate(r.GetString(r.GetOrdinal("CreatedAtUtc"))),
        GetNullableString(r, "BackgroundPhoto"));

    private static GroupMember MapMember(SqliteDataReader r) => new(
        Guid.Parse(r.GetString(r.GetOrdinal("Id"))),
        Guid.Parse(r.GetString(r.GetOrdinal("GroupId"))),
        r.GetString(r.GetOrdinal("FullName")),
        r.GetString(r.GetOrdinal("Email")),
        r.GetString(r.GetOrdinal("Role")),
        ParseDate(r.GetString(r.GetOrdinal("JoinedAtUtc"))));

    private static GroupTask MapTask(SqliteDataReader r) => new(
        Guid.Parse(r.GetString(r.GetOrdinal("Id"))),
        Guid.Parse(r.GetString(r.GetOrdinal("GroupId"))),
        r.GetInt32(r.GetOrdinal("TaskNumber")),
        r.GetString(r.GetOrdinal("Title")),
        r.GetString(r.GetOrdinal("Description")),
        (TaskLifecycleStatus)r.GetInt32(r.GetOrdinal("Status")),
        r.GetString(r.GetOrdinal("Priority")),
        GetNullableGuid(r, "AssignedMemberId"),
        GetNullableDate(r, "DueDateUtc"),
        ParseDate(r.GetString(r.GetOrdinal("CreatedAtUtc"))),
        ParseDate(r.GetString(r.GetOrdinal("UpdatedAtUtc"))),
        GetNullableDate(r, "CompletedAtUtc"));

    private static TaskRequirement MapRequirement(SqliteDataReader r)
    {
        var id = Guid.Parse(r.GetString(r.GetOrdinal("Id")));
        var taskId = Guid.Parse(r.GetString(r.GetOrdinal("TaskId")));
        var kind = (RequirementKind)r.GetInt32(r.GetOrdinal("Kind"));
        var title = r.GetString(r.GetOrdinal("Title"));
        var desc = r.GetString(r.GetOrdinal("Description"));
        var isMandatory = r.GetInt32(r.GetOrdinal("IsMandatory")) == 1;
        var orderIndex = r.GetInt32(r.GetOrdinal("OrderIndex"));
        var createdAt = ParseDate(r.GetString(r.GetOrdinal("CreatedAtUtc")));

        return TaskRequirement.Create(
            kind,
            taskId,
            title,
            desc,
            isMandatory,
            orderIndex,
            allowedExtensions: GetNullableString(r, "AllowedExtensionsCsv"),
            maxFileSizeBytes: GetNullableLong(r, "MaxFileSizeBytes"),
            requiredHostPrefix: GetNullableString(r, "RequiredHostPrefix"),
            minimumCharacterCount: GetNullableInt(r, "MinimumCharacterCount"),
            requiredApprovals: GetNullableInt(r, "RequiredApprovals"),
            requiredReviewerRole: GetNullableString(r, "RequiredReviewerRole"),
            requireReviewerVerification: r.GetInt32(r.GetOrdinal("RequireReviewerVerification")) == 1,
            existingId: id,
            createdAtUtc: createdAt);
    }

    private static ProofSubmission MapSubmission(SqliteDataReader r) => new(
        Guid.Parse(r.GetString(r.GetOrdinal("Id"))),
        Guid.Parse(r.GetString(r.GetOrdinal("TaskId"))),
        Guid.Parse(r.GetString(r.GetOrdinal("RequirementId"))),
        Guid.Parse(r.GetString(r.GetOrdinal("SubmittedByMemberId"))),
        (RequirementKind)r.GetInt32(r.GetOrdinal("Kind")),
        GetNullableString(r, "TextContent"),
        GetNullableString(r, "ExternalUrl"),
        GetNullableString(r, "OriginalFileName"),
        GetNullableString(r, "StoredFilePath"),
        GetNullableString(r, "ContentType"),
        GetNullableLong(r, "FileSizeBytes"),
        (ProofVerificationStatus)r.GetInt32(r.GetOrdinal("VerificationStatus")),
        GetNullableGuid(r, "VerifiedByMemberId"),
        GetNullableString(r, "VerificationNotes"),
        ParseDate(r.GetString(r.GetOrdinal("SubmittedAtUtc"))),
        GetNullableDate(r, "VerifiedAtUtc"),
        artifactType: (ProofArtifactType)r.GetInt32(r.GetOrdinal("ArtifactType")),
        title: GetNullableString(r, "Title"),
        codeLanguage: GetNullableString(r, "CodeLanguage"),
        previousTextContent: GetNullableString(r, "PreviousTextContent"),
        updatedAtUtc: GetNullableDate(r, "UpdatedAtUtc"));

    private static ProofAnnotation MapAnnotation(SqliteDataReader r) => new(
        Guid.Parse(r.GetString(r.GetOrdinal("Id"))),
        Guid.Parse(r.GetString(r.GetOrdinal("SubmissionId"))),
        Guid.Parse(r.GetString(r.GetOrdinal("TaskId"))),
        Guid.Parse(r.GetString(r.GetOrdinal("AuthorMemberId"))),
        r.GetString(r.GetOrdinal("AuthorName")),
        r.GetString(r.GetOrdinal("AnnotationKind")),
        r.GetString(r.GetOrdinal("HighlightColor")),
        GetNullableString(r, "SelectedText"),
        GetNullableInt(r, "PageOrBlockIndex"),
        GetNullableInt(r, "StartOffset"),
        GetNullableInt(r, "EndOffset"),
        GetNullableString(r, "CommentBody"),
        ParseDate(r.GetString(r.GetOrdinal("CreatedAtUtc"))),
        GetNullableString(r, "FileId"),
        GetNullableString(r, "FileType"),
        GetNullableInt(r, "StartLine"),
        GetNullableInt(r, "StartCol"),
        GetNullableInt(r, "EndLine"),
        GetNullableInt(r, "EndCol"),
        GetNullableString(r, "BoundingRectsJson"),
        GetNullableGuid(r, "CommentThreadId"));

    private static CommentThreadReply MapThreadReply(SqliteDataReader r) => new(
        Guid.Parse(r.GetString(r.GetOrdinal("Id"))),
        Guid.Parse(r.GetString(r.GetOrdinal("ThreadRootId"))),
        r.GetString(r.GetOrdinal("ThreadKind")),
        Guid.Parse(r.GetString(r.GetOrdinal("TaskId"))),
        GetNullableGuid(r, "SubmissionId"),
        GetNullableGuid(r, "AuthorMemberId"),
        r.GetString(r.GetOrdinal("AuthorName")),
        GetNullableString(r, "MessageBody"),
        GetNullableString(r, "AttachmentFileName"),
        GetNullableString(r, "AttachmentStoredPath"),
        GetNullableString(r, "AttachmentContentType"),
        GetNullableLong(r, "AttachmentSizeBytes"),
        GetNullableString(r, "CodeLanguage"),
        GetNullableGuid(r, "LinkedTaskId"),
        GetNullableGuid(r, "LinkedRequirementId"),
        GetNullableString(r, "LinkedModuleTitle"),
        ParseDate(r.GetString(r.GetOrdinal("CreatedAtUtc"))));

    private static TaskAttachment MapTaskAttachment(SqliteDataReader r) => new(
        Guid.Parse(r.GetString(r.GetOrdinal("Id"))),
        Guid.Parse(r.GetString(r.GetOrdinal("TaskId"))),
        r.GetString(r.GetOrdinal("AttachmentKind")),
        r.GetString(r.GetOrdinal("FileName")),
        r.GetString(r.GetOrdinal("StoredFilePath")),
        r.GetString(r.GetOrdinal("ContentType")),
        r.GetInt64(r.GetOrdinal("FileSizeBytes")),
        GetNullableGuid(r, "UploadedByMemberId"),
        GetNullableString(r, "UploadedByName"),
        ParseDate(r.GetString(r.GetOrdinal("UploadedAtUtc"))));

    private static UserAccount MapUserAccount(SqliteDataReader r) => new(
        Guid.Parse(r.GetString(r.GetOrdinal("Id"))),
        r.GetString(r.GetOrdinal("FullName")),
        r.GetString(r.GetOrdinal("Email")),
        r.GetString(r.GetOrdinal("PasswordHash")),
        r.GetString(r.GetOrdinal("DefaultRole")),
        ParseDate(r.GetString(r.GetOrdinal("CreatedAtUtc"))));

    private static TimelineEvent MapTimelineEvent(SqliteDataReader r) => new(
        Guid.Parse(r.GetString(r.GetOrdinal("Id"))),
        Guid.Parse(r.GetString(r.GetOrdinal("GroupId"))),
        GetNullableGuid(r, "TaskId"),
        GetNullableGuid(r, "ActorMemberId"),
        r.GetString(r.GetOrdinal("ActorName")),
        (TimelineEventType)r.GetInt32(r.GetOrdinal("EventType")),
        r.GetString(r.GetOrdinal("Summary")),
        GetNullableString(r, "MetadataJson"),
        ParseDate(r.GetString(r.GetOrdinal("CreatedAtUtc"))));

    private static (string? ExtCsv, long? MaxBytes, string? HostPrefix, int? MinChars, int? ReqApprovals, string? ReqRole, bool ReqVerify)
        ExtractSubclassColumns(TaskRequirement req) => req switch
        {
            FileUploadRequirement f => (f.AllowedExtensionsCsv, f.MaxFileSizeBytes, null, null, null, null, f.RequireReviewerVerification),
            LinkProofRequirement l => (null, null, l.RequiredHostPrefix, null, null, null, l.RequireReviewerVerification),
            TextNoteRequirement t => (null, null, null, t.MinimumCharacterCount, null, null, t.RequireReviewerVerification),
            ReviewerSignOffRequirement a => (null, null, null, null, a.RequiredApprovals, a.RequiredReviewerRole, true),
            _ => throw new DomainValidationException($"Unsupported requirement type {req.GetType().Name}.")
        };

    private static string? FormatDate(DateTime? dt) => dt?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
    private static DateTime ParseDate(string raw) => DateTime.Parse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    private static string? GetNullableString(SqliteDataReader r, string col) => r.IsDBNull(r.GetOrdinal(col)) ? null : r.GetString(r.GetOrdinal(col));
    private static Guid? GetNullableGuid(SqliteDataReader r, string col) => r.IsDBNull(r.GetOrdinal(col)) ? null : Guid.Parse(r.GetString(r.GetOrdinal(col)));
    private static int? GetNullableInt(SqliteDataReader r, string col) => r.IsDBNull(r.GetOrdinal(col)) ? null : r.GetInt32(r.GetOrdinal(col));
    private static long? GetNullableLong(SqliteDataReader r, string col) => r.IsDBNull(r.GetOrdinal(col)) ? null : r.GetInt64(r.GetOrdinal(col));
    private static DateTime? GetNullableDate(SqliteDataReader r, string col) => r.IsDBNull(r.GetOrdinal(col)) ? null : ParseDate(r.GetString(r.GetOrdinal(col)));
}
