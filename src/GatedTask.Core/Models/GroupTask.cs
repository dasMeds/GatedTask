using GatedTask.Core.Enums;
using GatedTask.Core.Interfaces;
using GatedTask.Core.Services;

namespace GatedTask.Core.Models;

/// <summary>
/// Represents a tracked unit of group work whose transition to <see cref="TaskLifecycleStatus.Completed"/>
/// is strictly guarded by its attached <see cref="TaskRequirement"/> checklist.
/// </summary>
public sealed class GroupTask
{
    private static readonly HashSet<string> AllowedPriorities = new(StringComparer.OrdinalIgnoreCase)
    {
        "Low",
        "Medium",
        "High",
        "Critical"
    };

    private readonly List<TaskRequirement> _requirements = new();
    private readonly List<ProofSubmission> _submissions = new();
    private readonly List<TimelineEvent> _timelineEvents = new();
    private readonly List<TaskAttachment> _attachments = new();

    /// <summary>Unique identifier of the task.</summary>
    public Guid Id { get; private set; }

    /// <summary>Foreign key referencing the owning <see cref="ProjectGroup"/>.</summary>
    public Guid GroupId { get; private set; }

    /// <summary>Sequential GitHub-style issue number scoped per project group (e.g., #1, #2).</summary>
    public int TaskNumber { get; private set; }

    /// <summary>Concise task title.</summary>
    public string Title { get; private set; }

    /// <summary>Detailed task description and deliverables summary.</summary>
    public string Description { get; private set; }

    /// <summary>Current lifecycle status.</summary>
    public TaskLifecycleStatus Status { get; private set; }

    /// <summary>Priority tag: Low, Medium, High, or Critical.</summary>
    public string Priority { get; private set; }

    /// <summary>Optional assigned <see cref="GroupMember"/> ID.</summary>
    public Guid? AssignedMemberId { get; private set; }

    /// <summary>Optional target deadline in UTC.</summary>
    public DateTime? DueDateUtc { get; private set; }

    /// <summary>UTC timestamp when the task was created.</summary>
    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>UTC timestamp of the latest task mutation.</summary>
    public DateTime UpdatedAtUtc { get; private set; }

    /// <summary>UTC timestamp when the task passed the gate and was completed.</summary>
    public DateTime? CompletedAtUtc { get; private set; }

    /// <summary>Read-only ordered list of requirements attached to this task.</summary>
    public IReadOnlyList<TaskRequirement> Requirements => _requirements.AsReadOnly();

    /// <summary>Read-only list of proof submissions attached to this task.</summary>
    public IReadOnlyList<ProofSubmission> ProofSubmissions => _submissions.AsReadOnly();

    /// <summary>Read-only chronological timeline events for this task.</summary>
    public IReadOnlyList<TimelineEvent> TimelineEvents => _timelineEvents.AsReadOnly();

    /// <summary>Read-only list of optional reference files and cover photo attached to this task.</summary>
    public IReadOnlyList<TaskAttachment> Attachments => _attachments.AsReadOnly();

    /// <summary>Optional cover photo attached to this task, if any.</summary>
    public TaskAttachment? CoverPhoto => _attachments.FirstOrDefault(a => a.AttachmentKind == "cover");

    /// <summary>Optional starter reference files attached to this task.</summary>
    public IReadOnlyList<TaskAttachment> ReferenceFiles => _attachments.Where(a => a.AttachmentKind == "reference").ToList();

    /// <summary>
    /// Initializes a validated <see cref="GroupTask"/> domain entity.
    /// </summary>
    public GroupTask(
        Guid id,
        Guid groupId,
        int taskNumber,
        string title,
        string description,
        TaskLifecycleStatus status = TaskLifecycleStatus.Open,
        string priority = "Medium",
        Guid? assignedMemberId = null,
        DateTime? dueDateUtc = null,
        DateTime? createdAtUtc = null,
        DateTime? updatedAtUtc = null,
        DateTime? completedAtUtc = null)
    {
        if (id == Guid.Empty) throw new DomainValidationException("Task ID cannot be empty.");
        if (groupId == Guid.Empty) throw new DomainValidationException("Group ID is required.");
        if (taskNumber < 1) throw new DomainValidationException("Task number must be positive.");

        Id = id;
        GroupId = groupId;
        TaskNumber = taskNumber;
        Title = ValidateTitle(title);
        Description = (description ?? string.Empty).Trim();
        Status = status;
        Priority = NormalizePriority(priority);
        AssignedMemberId = assignedMemberId;
        DueDateUtc = dueDateUtc?.ToUniversalTime();
        CreatedAtUtc = createdAtUtc?.ToUniversalTime() ?? DateTime.UtcNow;
        UpdatedAtUtc = updatedAtUtc?.ToUniversalTime() ?? CreatedAtUtc;
        CompletedAtUtc = completedAtUtc?.ToUniversalTime();
    }

    /// <summary>
    /// Creates a new <see cref="GroupTask"/> in the <see cref="TaskLifecycleStatus.Open"/> state.
    /// </summary>
    public static GroupTask Create(
        Guid groupId,
        int taskNumber,
        string title,
        string description,
        string priority = "Medium",
        Guid? assignedMemberId = null,
        DateTime? dueDateUtc = null)
        => new(Guid.NewGuid(), groupId, taskNumber, title, description, TaskLifecycleStatus.Open, priority, assignedMemberId, dueDateUtc);

    /// <summary>
    /// Updates editable metadata of the task without bypassing the completion gate.
    /// </summary>
    public void UpdateDetails(string title, string description, string priority, Guid? assignedMemberId, DateTime? dueDateUtc)
    {
        Title = ValidateTitle(title);
        Description = (description ?? string.Empty).Trim();
        Priority = NormalizePriority(priority);
        AssignedMemberId = assignedMemberId;
        DueDateUtc = dueDateUtc?.ToUniversalTime();
        UpdatedAtUtc = DateTime.UtcNow;
    }

    /// <summary>
    /// Transitions the task to <paramref name="targetStatus"/>.
    /// Moving to <see cref="TaskLifecycleStatus.Completed"/> strictly requires a passing <see cref="TaskCompletionEvaluation"/>;
    /// otherwise <see cref="TaskCompletionBlockedException"/> is thrown with detailed unmet blockers.
    /// </summary>
    public void TransitionStatus(TaskLifecycleStatus targetStatus, TaskCompletionEvaluation? gateEvaluation = null)
    {
        if (targetStatus == TaskLifecycleStatus.Completed)
        {
            if (gateEvaluation is null)
            {
                throw new InvalidOperationException("Gate evaluation must be supplied before marking a task Completed.");
            }

            if (!gateEvaluation.CanComplete)
            {
                throw new TaskCompletionBlockedException(
                    $"Task #{TaskNumber} '{Title}' cannot be completed because {gateEvaluation.Blockers.Count} mandatory requirement(s) remain unmet.",
                    gateEvaluation.Blockers);
            }

            Status = TaskLifecycleStatus.Completed;
            CompletedAtUtc = DateTime.UtcNow;
            UpdatedAtUtc = CompletedAtUtc.Value;
            return;
        }

        // Reopening or moving out of Completed clears the completion timestamp.
        if (Status == TaskLifecycleStatus.Completed)
        {
            CompletedAtUtc = null;
        }

        Status = targetStatus;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    /// <summary>Attaches a requirement to the in-memory task aggregate.</summary>
    public void AttachRequirement(TaskRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(requirement);
        if (requirement.TaskId != Id)
        {
            throw new DomainValidationException("Requirement belongs to a different task.");
        }

        if (_requirements.All(r => r.Id != requirement.Id))
        {
            _requirements.Add(requirement);
            // Keep latest requirements at the top of checklists (newest CreatedAtUtc / highest OrderIndex first).
            _requirements.Sort((a, b) =>
            {
                var timeCmp = b.CreatedAtUtc.CompareTo(a.CreatedAtUtc);
                return timeCmp != 0 ? timeCmp : b.OrderIndex.CompareTo(a.OrderIndex);
            });
        }
    }

    /// <summary>Attaches a proof submission to the in-memory task aggregate.</summary>
    public void AttachSubmission(ProofSubmission submission)
    {
        ArgumentNullException.ThrowIfNull(submission);
        if (submission.TaskId != Id)
        {
            throw new DomainValidationException("Proof submission belongs to a different task.");
        }

        if (_submissions.All(s => s.Id != submission.Id))
        {
            _submissions.Add(submission);
        }
    }

    /// <summary>Attaches a timeline event to the in-memory task aggregate.</summary>
    public void AttachTimelineEvent(TimelineEvent timelineEvent)
    {
        ArgumentNullException.ThrowIfNull(timelineEvent);
        if (_timelineEvents.All(e => e.Id != timelineEvent.Id))
        {
            _timelineEvents.Add(timelineEvent);
        }
    }

    /// <summary>Attaches a reference file or cover photo to the in-memory task aggregate.</summary>
    public void AttachTaskAttachment(TaskAttachment attachment)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        if (attachment.TaskId != Id)
        {
            throw new DomainValidationException("Attachment belongs to a different task.");
        }

        if (attachment.AttachmentKind == "cover")
        {
            _attachments.RemoveAll(a => a.AttachmentKind == "cover");
        }

        if (_attachments.All(a => a.Id != attachment.Id))
        {
            _attachments.Add(attachment);
        }
    }

    private static string ValidateTitle(string title)
    {
        var clean = (title ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(clean))
        {
            throw new DomainValidationException("Task title is required.");
        }

        if (clean.Length > 180)
        {
            throw new DomainValidationException("Task title cannot exceed 180 characters.");
        }

        return clean;
    }

    private static string NormalizePriority(string? priority)
    {
        var candidate = string.IsNullOrWhiteSpace(priority) ? "Medium" : priority.Trim();
        var match = AllowedPriorities.FirstOrDefault(p => string.Equals(p, candidate, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            throw new DomainValidationException($"Invalid priority '{candidate}'. Allowed: Low, Medium, High, Critical.");
        }

        return match;
    }
}
