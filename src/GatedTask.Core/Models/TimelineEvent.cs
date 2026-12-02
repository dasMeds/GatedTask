using GatedTask.Core.Enums;
using GatedTask.Core.Interfaces;

namespace GatedTask.Core.Models;

/// <summary>
/// Immutable audit-log entry capturing every significant lifecycle, proof, or gate event on a task or group.
/// </summary>
public sealed class TimelineEvent
{
    /// <summary>Unique identifier of the timeline event.</summary>
    public Guid Id { get; private set; }

    /// <summary>Project group scope for this event.</summary>
    public Guid GroupId { get; private set; }

    /// <summary>Optional task ID if the event pertains to a specific task.</summary>
    public Guid? TaskId { get; private set; }

    /// <summary>Optional group member ID of the actor who triggered the event.</summary>
    public Guid? ActorMemberId { get; private set; }

    /// <summary>Display name of the actor at the time the event occurred.</summary>
    public string ActorName { get; private set; }

    /// <summary>Categorized event type.</summary>
    public TimelineEventType EventType { get; private set; }

    /// <summary>Human-readable narrative shown in the task activity timeline.</summary>
    public string Summary { get; private set; }

    /// <summary>Optional structured JSON payload for audit diagnostics.</summary>
    public string? MetadataJson { get; private set; }

    /// <summary>UTC timestamp when the event was recorded.</summary>
    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>
    /// Initializes a validated <see cref="TimelineEvent"/> record.
    /// </summary>
    public TimelineEvent(
        Guid id,
        Guid groupId,
        Guid? taskId,
        Guid? actorMemberId,
        string actorName,
        TimelineEventType eventType,
        string summary,
        string? metadataJson = null,
        DateTime? createdAtUtc = null)
    {
        if (id == Guid.Empty) throw new DomainValidationException("TimelineEvent ID cannot be empty.");
        if (groupId == Guid.Empty) throw new DomainValidationException("Group ID is required for a timeline event.");

        var cleanSummary = (summary ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(cleanSummary))
        {
            throw new DomainValidationException("Timeline event summary is required.");
        }

        Id = id;
        GroupId = groupId;
        TaskId = taskId;
        ActorMemberId = actorMemberId;
        ActorName = string.IsNullOrWhiteSpace(actorName) ? "System" : actorName.Trim();
        EventType = eventType;
        Summary = cleanSummary;
        MetadataJson = string.IsNullOrWhiteSpace(metadataJson) ? null : metadataJson.Trim();
        CreatedAtUtc = createdAtUtc?.ToUniversalTime() ?? DateTime.UtcNow;
    }

    /// <summary>
    /// Factory method for recording a new timeline event with the current UTC timestamp.
    /// </summary>
    public static TimelineEvent Record(
        Guid groupId,
        Guid? taskId,
        Guid? actorMemberId,
        string actorName,
        TimelineEventType eventType,
        string summary,
        string? metadataJson = null)
        => new(Guid.NewGuid(), groupId, taskId, actorMemberId, actorName, eventType, summary, metadataJson, DateTime.UtcNow);
}
