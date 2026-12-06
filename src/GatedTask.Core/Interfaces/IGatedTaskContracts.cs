using GatedTask.Core.Enums;
using GatedTask.Core.Models;
using GatedTask.Core.Services;

namespace GatedTask.Core.Interfaces;

/// <summary>
/// Exception thrown when domain invariants or user input fail validation (maps to HTTP 400).
/// </summary>
public sealed class DomainValidationException : Exception
{
    /// <summary>Initializes a new <see cref="DomainValidationException"/>.</summary>
    public DomainValidationException(string message) : base(message) { }
}

/// <summary>
/// Exception thrown when a requested entity or file does not exist (maps to HTTP 404).
/// </summary>
public sealed class ResourceNotFoundException : Exception
{
    /// <summary>Initializes a new <see cref="ResourceNotFoundException"/>.</summary>
    public ResourceNotFoundException(string message) : base(message) { }
}

/// <summary>
/// Exception thrown when attempting to complete a task whose mandatory requirements are unmet (maps to HTTP 409).
/// </summary>
public sealed class TaskCompletionBlockedException : Exception
{
    /// <summary>Structured list of unmet mandatory requirements blocking completion.</summary>
    public IReadOnlyList<RequirementEvaluationResult> Blockers { get; }

    /// <summary>Initializes a new <see cref="TaskCompletionBlockedException"/> with blocker diagnostics.</summary>
    public TaskCompletionBlockedException(string message, IReadOnlyList<RequirementEvaluationResult> blockers)
        : base(message)
    {
        Blockers = blockers;
    }
}

/// <summary>
/// Evaluates whether a <see cref="GroupTask"/> satisfies all mandatory completion requirements.
/// </summary>
public interface ITaskCompletionGate
{
    /// <summary>
    /// Evaluates every requirement on <paramref name="task"/> polymorphically and summarizes readiness.
    /// </summary>
    TaskCompletionEvaluation Evaluate(
        GroupTask task,
        IReadOnlyDictionary<Guid, GroupMember>? membersById = null);
}

/// <summary>
/// Abstraction for storing and retrieving uploaded proof files safely on disk or external blob storage.
/// </summary>
public interface IProofStorage
{
    /// <summary>Persists an uploaded file stream and returns the safe storage key and byte count.</summary>
    Task<(string StoredPath, long ByteCount)> SaveFileAsync(
        Guid taskId,
        string originalFileName,
        Stream content,
        CancellationToken cancellationToken = default);

    /// <summary>Opens a read-only stream for an existing stored proof file.</summary>
    Task<Stream> OpenReadAsync(string storedPath, CancellationToken cancellationToken = default);

    /// <summary>Deletes a stored proof file if it exists.</summary>
    Task DeleteFileAsync(string storedPath, CancellationToken cancellationToken = default);

    /// <summary>Checks whether a stored proof file currently exists on disk.</summary>
    bool FileExists(string? storedPath);
}

/// <summary>
/// Persistence contract providing CRUD operations and atomic transactional state transitions.
/// </summary>
public interface IGatedTaskRepository
{
    /// <summary>Returns all project groups with their attached member rosters.</summary>
    Task<IReadOnlyList<ProjectGroup>> GetGroupsAsync(CancellationToken cancellationToken = default);

    /// <summary>Returns a single project group by ID, or null if not found.</summary>
    Task<ProjectGroup?> GetGroupByIdAsync(Guid groupId, CancellationToken cancellationToken = default);

    /// <summary>Creates a new project group and logs a GroupCreated timeline event.</summary>
    Task<ProjectGroup> CreateGroupAsync(ProjectGroup group, CancellationToken cancellationToken = default);

    /// <summary>Updates editable metadata of an existing project group.</summary>
    Task<ProjectGroup> UpdateGroupAsync(ProjectGroup group, CancellationToken cancellationToken = default);

    /// <summary>Deletes a project group and cascades its child records.</summary>
    Task DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken = default);

    /// <summary>Returns task counts grouped by ProjectGroup ID for Space Switcher badges.</summary>
    Task<IReadOnlyDictionary<Guid, int>> GetGroupTaskCountsAsync(CancellationToken cancellationToken = default);

    /// <summary>Updates or clears a Space's Teams-style background preset or custom photo path.</summary>
    Task<ProjectGroup> UpdateGroupBackgroundAsync(Guid groupId, string? backgroundPhoto, CancellationToken cancellationToken = default);

    /// <summary>Adds a new member to an existing project group.</summary>
    Task<GroupMember> AddMemberAsync(GroupMember member, CancellationToken cancellationToken = default);

    /// <summary>Removes a member from a project group.</summary>
    Task DeleteMemberAsync(Guid groupId, Guid memberId, CancellationToken cancellationToken = default);

    /// <summary>Lists tasks belonging to a group with optional lifecycle status filtering.</summary>
    Task<IReadOnlyList<GroupTask>> GetTasksByGroupAsync(Guid groupId, TaskLifecycleStatus? statusFilter = null, CancellationToken cancellationToken = default);

    /// <summary>Loads a full task aggregate including requirements, proof submissions, and timeline events.</summary>
    Task<GroupTask?> GetTaskAggregateAsync(Guid taskId, CancellationToken cancellationToken = default);

    /// <summary>Computes the next sequential task number scoped to a group.</summary>
    Task<int> GetNextTaskNumberAsync(Guid groupId, CancellationToken cancellationToken = default);

    /// <summary>Persists a new task, its initial requirements, and its initial timeline event atomically.</summary>
    Task<GroupTask> CreateTaskAsync(GroupTask task, TimelineEvent initialEvent, CancellationToken cancellationToken = default);

    /// <summary>Updates editable task details and appends an audit timeline event.</summary>
    Task<GroupTask> UpdateTaskAsync(GroupTask task, TimelineEvent auditEvent, CancellationToken cancellationToken = default);

    /// <summary>Deletes a task and cascades its requirements, submissions, and timeline events.</summary>
    Task DeleteTaskAsync(Guid taskId, CancellationToken cancellationToken = default);

    /// <summary>Adds a polymorphic completion requirement to a task.</summary>
    Task<TaskRequirement> AddRequirementAsync(TaskRequirement requirement, TimelineEvent auditEvent, CancellationToken cancellationToken = default);

    /// <summary>Updates an existing requirement's configuration and records an audit event.</summary>
    Task<TaskRequirement> UpdateRequirementAsync(TaskRequirement requirement, TimelineEvent auditEvent, CancellationToken cancellationToken = default);

    /// <summary>Removes a requirement from a task and records an audit event.</summary>
    Task DeleteRequirementAsync(Guid taskId, Guid requirementId, TimelineEvent auditEvent, CancellationToken cancellationToken = default);

    /// <summary>Retrieves a single proof submission by ID.</summary>
    Task<ProofSubmission?> GetSubmissionByIdAsync(Guid submissionId, CancellationToken cancellationToken = default);

    /// <summary>Persists a proof submission and optionally promotes the task to SubmittedForReview.</summary>
    Task<ProofSubmission> AddSubmissionAsync(ProofSubmission submission, TimelineEvent auditEvent, bool promoteTaskToReview = false, CancellationToken cancellationToken = default);

    /// <summary>Updates verification status of a proof submission and optionally updates task status.</summary>
    Task<ProofSubmission> UpdateSubmissionVerificationAsync(ProofSubmission submission, TimelineEvent auditEvent, TaskLifecycleStatus? updatedTaskStatus = null, CancellationToken cancellationToken = default);

    /// <summary>Updates content/metadata of an edited proof submission and appends an audit timeline event.</summary>
    Task<ProofSubmission> UpdateSubmissionContentAsync(ProofSubmission submission, TimelineEvent auditEvent, CancellationToken cancellationToken = default);

    /// <summary>Deletes a proof submission and records an audit event.</summary>
    Task DeleteSubmissionAsync(Guid taskId, Guid submissionId, TimelineEvent auditEvent, CancellationToken cancellationToken = default);

    /// <summary>Retrieves chronological timeline events for a task.</summary>
    Task<IReadOnlyList<TimelineEvent>> GetTimelineEventsAsync(Guid taskId, CancellationToken cancellationToken = default);

    /// <summary>Appends a timeline event entry.</summary>
    Task<TimelineEvent> AddTimelineEventAsync(TimelineEvent timelineEvent, CancellationToken cancellationToken = default);

    /// <summary>Retrieves persisted highlights and anchored comments for a proof submission.</summary>
    Task<IReadOnlyList<ProofAnnotation>> GetAnnotationsBySubmissionAsync(Guid submissionId, CancellationToken cancellationToken = default);

    /// <summary>Persists a highlight or anchored comment on a proof submission and logs an audit event.</summary>
    Task<ProofAnnotation> AddAnnotationAsync(ProofAnnotation annotation, TimelineEvent auditEvent, CancellationToken cancellationToken = default);

    /// <summary>Deletes an annotation or comment from a proof submission.</summary>
    Task DeleteAnnotationAsync(Guid submissionId, Guid annotationId, CancellationToken cancellationToken = default);

    /// <summary>Retrieves chronological thread replies anchored to a proof annotation or timeline event.</summary>
    Task<IReadOnlyList<CommentThreadReply>> GetThreadRepliesAsync(Guid threadRootId, CancellationToken cancellationToken = default);

    /// <summary>Returns reply counts keyed by ThreadRootId for annotations and timeline items in a task.</summary>
    Task<IReadOnlyDictionary<Guid, int>> GetThreadReplyCountsByTaskAsync(Guid taskId, CancellationToken cancellationToken = default);

    /// <summary>Retrieves a single comment thread reply by ID, or null if not found.</summary>
    Task<CommentThreadReply?> GetThreadReplyByIdAsync(Guid replyId, CancellationToken cancellationToken = default);

    /// <summary>Persists a comment thread reply (with optional attachment or module link) and appends an audit event.</summary>
    Task<CommentThreadReply> AddThreadReplyAsync(CommentThreadReply reply, TimelineEvent auditEvent, CancellationToken cancellationToken = default);

    /// <summary>Deletes a comment thread reply and returns its stored attachment path (if any) for cleanup.</summary>
    Task<string?> DeleteThreadReplyAsync(Guid replyId, CancellationToken cancellationToken = default);

    /// <summary>Returns reference files and optional cover photo for a task.</summary>
    Task<IReadOnlyList<TaskAttachment>> GetTaskAttachmentsAsync(Guid taskId, CancellationToken cancellationToken = default);

    /// <summary>Persists a task reference file or replaces the task's cover photo.</summary>
    Task<TaskAttachment> AddTaskAttachmentAsync(TaskAttachment attachment, TimelineEvent? auditEvent = null, CancellationToken cancellationToken = default);

    /// <summary>Deletes a task attachment by ID and returns the deleted record if it existed.</summary>
    Task<TaskAttachment?> DeleteTaskAttachmentAsync(Guid taskId, Guid attachmentId, TimelineEvent? auditEvent = null, CancellationToken cancellationToken = default);

    /// <summary>Registers a new user account in persistent storage.</summary>
    Task<UserAccount> CreateUserAsync(UserAccount user, CancellationToken cancellationToken = default);

    /// <summary>Looks up a user account by normalized email address, or null if not registered.</summary>
    Task<UserAccount?> GetUserByEmailAsync(string email, CancellationToken cancellationToken = default);

    /// <summary>Looks up a user account by ID, or null if not found.</summary>
    Task<UserAccount?> GetUserByIdAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Persists a changed password hash for an existing user account.</summary>
    Task UpdateUserPasswordAsync(UserAccount user, CancellationToken cancellationToken = default);

    /// <summary>Persists profile details for an existing user account.</summary>
    Task UpdateUserProfileAsync(UserAccount user, CancellationToken cancellationToken = default);

    /// <summary>Persists a cookie authentication session token.</summary>
    Task<AuthSession> CreateSessionAsync(AuthSession session, CancellationToken cancellationToken = default);

    /// <summary>Resolves the active user for a non-expired session token, or null if invalid/expired.</summary>
    Task<UserAccount?> GetUserBySessionTokenAsync(string token, CancellationToken cancellationToken = default);

    /// <summary>Revokes a session token on logout.</summary>
    Task DeleteSessionAsync(string token, CancellationToken cancellationToken = default);

    /// <summary>Atomically transitions task status while enforcing <see cref="ITaskCompletionGate"/> for Completed.</summary>
    Task<GroupTask> TransitionTaskStatusAsync(
        Guid taskId,
        TaskLifecycleStatus targetStatus,
        Guid? actorMemberId,
        string actorName,
        ITaskCompletionGate gate,
        CancellationToken cancellationToken = default);
}
