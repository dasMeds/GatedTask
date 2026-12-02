namespace GatedTask.Core.Enums;

/// <summary>
/// Represents the lifecycle state of a <c>GroupTask</c>, modeled after GitHub issue/PR review workflows.
/// </summary>
public enum TaskLifecycleStatus
{
    /// <summary>Task has been created and is awaiting active work.</summary>
    Open = 0,

    /// <summary>Task is actively being worked on by one or more group members.</summary>
    InProgress = 1,

    /// <summary>Work and proof artifacts have been submitted for peer or lead verification.</summary>
    SubmittedForReview = 2,

    /// <summary>Reviewer rejected proof or requested revisions before completion is allowed.</summary>
    ChangesRequested = 3,

    /// <summary>All mandatory completion requirements have been satisfied and the task is closed.</summary>
    Completed = 4
}

/// <summary>
/// Discriminates the polymorphic subclasses of <c>TaskRequirement</c>.
/// </summary>
public enum RequirementKind
{
    /// <summary>Requires uploading a valid file artifact (e.g., PDF report, ZIP archive, screenshot).</summary>
    File = 0,

    /// <summary>Requires submitting a valid HTTP/HTTPS link (e.g., GitHub PR, deployed demo URL).</summary>
    Link = 1,

    /// <summary>Requires writing a substantive text reflection, summary, or test report note.</summary>
    TextNote = 2,

    /// <summary>Requires explicit sign-off verification from a group reviewer or lead.</summary>
    Approval = 3
}

/// <summary>
/// Categorizes the concrete artifact payload stored inside a <c>ProofSubmission</c>.
/// </summary>
public enum ProofArtifactType
{
    /// <summary>Uploaded file stored in proof storage.</summary>
    File = 0,

    /// <summary>External web URL (GitHub PR/repo, Google Docs/Sheets/Slides/Drive, etc.).</summary>
    Link = 1,

    /// <summary>Inline source code snippet with language metadata and revision diff tracking.</summary>
    CodeSnippet = 2,

    /// <summary>Written reflection or checklist note.</summary>
    TextNote = 3,

    /// <summary>Peer or reviewer sign-off record.</summary>
    Approval = 4
}

/// <summary>
/// Tracks the verification state of an individual <c>ProofSubmission</c>.
/// </summary>
public enum ProofVerificationStatus
{
    /// <summary>Submitted and awaiting review (or self-verified when reviewer sign-off is optional).</summary>
    Pending = 0,

    /// <summary>Explicitly approved by a reviewer or group lead.</summary>
    Verified = 1,

    /// <summary>Rejected by a reviewer; does not satisfy gated completion requirements.</summary>
    Rejected = 2
}

/// <summary>
/// Categorizes audit entries recorded in a task's chronological timeline.
/// </summary>
public enum TimelineEventType
{
    /// <summary>A new project group was initialized.</summary>
    GroupCreated = 0,

    /// <summary>A member joined the project group.</summary>
    MemberAdded = 1,

    /// <summary>A new task was opened.</summary>
    TaskCreated = 2,

    /// <summary>Task metadata (title, priority, due date, assignee) was updated.</summary>
    TaskUpdated = 3,

    /// <summary>Task lifecycle status changed.</summary>
    StatusChanged = 4,

    /// <summary>A completion requirement was added to the task checklist.</summary>
    RequirementAdded = 5,

    /// <summary>A completion requirement was removed from the task checklist.</summary>
    RequirementRemoved = 6,

    /// <summary>A member submitted proof against a requirement.</summary>
    ProofSubmitted = 7,

    /// <summary>A reviewer verified a proof submission.</summary>
    ProofVerified = 8,

    /// <summary>A reviewer rejected a proof submission.</summary>
    ProofRejected = 9,

    /// <summary>An attempt to mark the task Completed was blocked by the completion gate.</summary>
    CompletionBlocked = 10,

    /// <summary>All gates passed and the task was marked Completed.</summary>
    TaskCompleted = 11,

    /// <summary>An existing proof submission was edited by a team member.</summary>
    ProofEdited = 12,

    /// <summary>A contributor or reviewer added an annotation or comment on a proof.</summary>
    ProofCommented = 13
}
