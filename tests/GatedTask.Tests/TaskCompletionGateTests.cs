using GatedTask.Core.Enums;
using GatedTask.Core.Interfaces;
using GatedTask.Core.Models;
using GatedTask.Core.Services;
using GatedTask.Infrastructure.Persistence;
using GatedTask.Infrastructure.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace GatedTask.Tests;

/// <summary>
/// Verifies <see cref="TaskCompletionGate"/> blocking rules and full SQLite persistence across restarts.
/// </summary>
public sealed class TaskCompletionGateTests : IDisposable
{
    private readonly string _tempRoot;

    /// <summary>Creates an isolated temporary workspace for SQLite and file storage tests.</summary>
    public TaskCompletionGateTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"GatedTaskTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    /// <summary>Cleans up temporary test artifacts.</summary>
    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
            catch
            {
                // Best-effort cleanup for SQLite file handles on Windows.
            }
        }
    }

    [Fact]
    public void TransitionStatus_ToCompleted_ThrowsBlockedExceptionWhenMandatoryRequirementsUnmet()
    {
        var groupId = Guid.NewGuid();
        var task = GroupTask.Create(groupId, 1, "Deliver Gate Engine", "Enforce blockers", "High");

        var mandatoryNote = TaskRequirement.Create(
            RequirementKind.TextNote,
            task.Id,
            "Write test summary",
            "At least 20 characters",
            isMandatory: true,
            orderIndex: 1,
            minimumCharacterCount: 20);

        var optionalLink = TaskRequirement.Create(
            RequirementKind.Link,
            task.Id,
            "Optional reference",
            "Optional demo link",
            isMandatory: false,
            orderIndex: 2);

        task.AttachRequirement(mandatoryNote);
        task.AttachRequirement(optionalLink);

        var gate = new TaskCompletionGate();
        var blockedEval = gate.Evaluate(task);

        Assert.False(blockedEval.CanComplete);
        Assert.Equal(0, blockedEval.ProgressPercentage);
        Assert.Single(blockedEval.Blockers);

        var ex = Assert.Throws<TaskCompletionBlockedException>(() =>
            task.TransitionStatus(TaskLifecycleStatus.Completed, blockedEval));
        Assert.Single(ex.Blockers);
        Assert.NotEqual(TaskLifecycleStatus.Completed, task.Status);

        // Satisfy the mandatory requirement while leaving optional requirement unmet.
        var noteProof = ProofSubmission.CreateTextProof(
            task.Id,
            mandatoryNote.Id,
            Guid.NewGuid(),
            "All gate unit tests executed and verified cleanly.");
        task.AttachSubmission(noteProof);

        var passingEval = gate.Evaluate(task);
        Assert.True(passingEval.CanComplete);
        Assert.Equal(100, passingEval.ProgressPercentage);

        task.TransitionStatus(TaskLifecycleStatus.Completed, passingEval);
        Assert.Equal(TaskLifecycleStatus.Completed, task.Status);
        Assert.NotNull(task.CompletedAtUtc);
    }

    [Fact]
    public async Task SqlitePersistence_BlocksUnmetCompletion_AndSurvivesAppRestart()
    {
        var dbPath = Path.Combine(_tempRoot, "gatedtask-test.db");
        var storagePath = Path.Combine(_tempRoot, "uploads");
        var connectionString = $"Data Source={dbPath}";

        var gate = new TaskCompletionGate();
        Guid taskId;
        Guid groupId;
        Guid leadId;
        Guid reqId;

        // First simulated application lifetime
        {
            var db = new AppDbContext(connectionString);
            var storage = new LocalProofStorage(storagePath, NullLogger<LocalProofStorage>.Instance);
            var initializer = new DbInitializer(db, storage, NullLogger<DbInitializer>.Instance);
            await initializer.InitializeAsync(seedDemoData: false);

            var repo = new EfTaskRepository(db, NullLogger<EfTaskRepository>.Instance);

            var group = ProjectGroup.Create("Test Team", "CS-499", "Persistence test group");
            await repo.CreateGroupAsync(group);
            groupId = group.Id;

            var lead = GroupMember.Create(group.Id, "Ada Lovelace", "ada@uni.edu", "Lead");
            await repo.AddMemberAsync(lead);
            leadId = lead.Id;

            var task = GroupTask.Create(group.Id, 1, "Verify Persistence", "Survives restart", "Critical", lead.Id);
            var req = TaskRequirement.Create(
                RequirementKind.TextNote,
                task.Id,
                "Audit Summary",
                "Minimum 15 chars",
                isMandatory: true,
                orderIndex: 1,
                minimumCharacterCount: 15);
            task.AttachRequirement(req);
            reqId = req.Id;

            var created = await repo.CreateTaskAsync(
                task,
                TimelineEvent.Record(group.Id, task.Id, lead.Id, lead.FullName, TimelineEventType.TaskCreated, "Created task #1"));
            taskId = created.Id;

            // Attempting completion before submitting proof must fail with TaskCompletionBlockedException.
            await Assert.ThrowsAsync<TaskCompletionBlockedException>(() =>
                repo.TransitionTaskStatusAsync(taskId, TaskLifecycleStatus.Completed, leadId, lead.FullName, gate));

            // Submit proof, edit it, attach an annotation, and complete atomically.
            var proof = ProofSubmission.CreateCodeSnippetProof(taskId, reqId, leadId, "Audit.cs", "cs", "// v1\nreturn true;", requirementKind: RequirementKind.TextNote);
            await repo.AddSubmissionAsync(
                proof,
                TimelineEvent.Record(groupId, taskId, leadId, lead.FullName, TimelineEventType.ProofSubmitted, "Submitted audit snippet"));

            proof.UpdateProof(textContent: "// v2\nreturn await VerifyAsync();");
            await repo.UpdateSubmissionContentAsync(
                proof,
                TimelineEvent.Record(groupId, taskId, leadId, lead.FullName, TimelineEventType.ProofEdited, "Edited audit snippet"));

            var highlight = ProofAnnotation.Create(
                proof.Id,
                taskId,
                leadId,
                lead.FullName,
                "highlight",
                "blue",
                selectedText: "await VerifyAsync()",
                pageOrBlockIndex: 2,
                commentBody: "Verified async gate check.",
                fileId: "Audit.cs",
                fileType: "code",
                startLine: 2,
                startCol: 0,
                endLine: 2,
                endCol: "await VerifyAsync()".Length,
                boundingRectsJson: "[{\"x\":0.1,\"y\":0.2,\"width\":0.3,\"height\":0.04}]");
            await repo.AddAnnotationAsync(
                highlight,
                TimelineEvent.Record(groupId, taskId, leadId, lead.FullName, TimelineEventType.ProofCommented, "Commented on audit snippet"));

            var completed = await repo.TransitionTaskStatusAsync(taskId, TaskLifecycleStatus.Completed, leadId, lead.FullName, gate);
            Assert.Equal(TaskLifecycleStatus.Completed, completed.Status);
        }

        // Second simulated application lifetime (fresh AppDbContext + Repository pointing at same SQLite file)
        {
            var restartedDb = new AppDbContext(connectionString);
            var restartedRepo = new EfTaskRepository(restartedDb, NullLogger<EfTaskRepository>.Instance);

            var reloadedGroup = await restartedRepo.GetGroupByIdAsync(groupId);
            Assert.NotNull(reloadedGroup);
            Assert.Single(reloadedGroup!.Members);

            var reloadedTask = await restartedRepo.GetTaskAggregateAsync(taskId);
            Assert.NotNull(reloadedTask);
            Assert.Equal(TaskLifecycleStatus.Completed, reloadedTask!.Status);
            Assert.Single(reloadedTask.Requirements);
            var reloadedProof = Assert.Single(reloadedTask.ProofSubmissions);
            Assert.Equal(ProofArtifactType.CodeSnippet, reloadedProof.ArtifactType);
            Assert.Equal("// v1\nreturn true;", reloadedProof.PreviousTextContent);
            Assert.Contains(reloadedTask.TimelineEvents, e => e.EventType == TimelineEventType.CompletionBlocked);
            Assert.Contains(reloadedTask.TimelineEvents, e => e.EventType == TimelineEventType.ProofEdited);
            Assert.Contains(reloadedTask.TimelineEvents, e => e.EventType == TimelineEventType.ProofCommented);
            Assert.Contains(reloadedTask.TimelineEvents, e => e.EventType == TimelineEventType.TaskCompleted);

            var reloadedAnnotations = await restartedRepo.GetAnnotationsBySubmissionAsync(reloadedProof.Id);
            var savedAnnotation = Assert.Single(reloadedAnnotations);
            Assert.Equal("#0ea5e9", savedAnnotation.HighlightColor);
            Assert.Equal("await VerifyAsync()", savedAnnotation.SelectedText);
            Assert.Equal("Verified async gate check.", savedAnnotation.CommentBody);
            Assert.Equal("Audit.cs", savedAnnotation.FileId);
            Assert.Equal(savedAnnotation.Id, savedAnnotation.CommentThreadId);
            Assert.Equal(2, savedAnnotation.StartLine);
            Assert.Equal("code", savedAnnotation.FileType);
            Assert.NotNull(savedAnnotation.BoundingRectsJson);

            await restartedRepo.DeleteAnnotationAsync(reloadedProof.Id, savedAnnotation.Id);
            Assert.Empty(await restartedRepo.GetAnnotationsBySubmissionAsync(reloadedProof.Id));

            // Adding a newer requirement must place it first (latest requirement above older ones).
            var secondReq = TaskRequirement.Create(
                RequirementKind.File,
                taskId,
                "module2",
                "Upload module2 archive",
                isMandatory: true,
                orderIndex: 2,
                createdAtUtc: DateTime.UtcNow.AddMinutes(1));
            await restartedRepo.AddRequirementAsync(
                secondReq,
                TimelineEvent.Record(groupId, taskId, leadId, "Pat Lead", TimelineEventType.RequirementAdded, "Added module2"));

            var reorderedTask = await restartedRepo.GetTaskAggregateAsync(taskId);
            Assert.Equal(2, reorderedTask!.Requirements.Count);
            Assert.Equal("module2", reorderedTask.Requirements[0].Title);

            // Background photo & task attachments (cover + reference files) persist across restarts.
            var updatedGroup = await restartedRepo.UpdateGroupBackgroundAsync(groupId, "preset:campus-dusk");
            Assert.Equal("preset:campus-dusk", updatedGroup.BackgroundPhoto);

            var cover = TaskAttachment.CreateCover(taskId, "banner.webp", "task/banner.webp", "image/webp", 5000, leadId, "Pat Lead");
            var starterSpec = TaskAttachment.CreateReference(taskId, "starter.cs", "task/starter.cs", "text/plain", 300, leadId, "Pat Lead");
            await restartedRepo.AddTaskAttachmentAsync(cover);
            await restartedRepo.AddTaskAttachmentAsync(starterSpec);

            var withAttachments = await restartedRepo.GetTaskAggregateAsync(taskId);
            Assert.NotNull(withAttachments!.CoverPhoto);
            Assert.Equal("banner.webp", withAttachments.CoverPhoto!.FileName);
            var singleRef = Assert.Single(withAttachments.ReferenceFiles);
            Assert.Equal("starter.cs", singleRef.FileName);

            var groupCounts = await restartedRepo.GetGroupTaskCountsAsync();
            Assert.Equal(1, groupCounts[groupId]);

            // Registered users and cookie sessions persist across SQLite restarts and revoke cleanly.
            var userHash = PasswordHasher.Hash("StudentPass2026!");
            var registeredUser = UserAccount.Register("Alex Morgan", "alex.morgan@university.edu", userHash, "Reviewer");
            await restartedRepo.CreateUserAsync(registeredUser);
            var session = AuthSession.Create(registeredUser.Id);
            await restartedRepo.CreateSessionAsync(session);

            var loadedByEmail = await restartedRepo.GetUserByEmailAsync("ALEX.MORGAN@UNIVERSITY.EDU");
            Assert.NotNull(loadedByEmail);
            Assert.Equal(registeredUser.Id, loadedByEmail!.Id);

            var loadedByToken = await restartedRepo.GetUserBySessionTokenAsync(session.Token);
            Assert.NotNull(loadedByToken);
            Assert.Equal("Alex Morgan", loadedByToken!.FullName);

            await restartedRepo.DeleteSessionAsync(session.Token);
            Assert.Null(await restartedRepo.GetUserBySessionTokenAsync(session.Token));
        }
    }
}
