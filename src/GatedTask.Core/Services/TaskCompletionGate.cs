using GatedTask.Core.Interfaces;
using GatedTask.Core.Models;

namespace GatedTask.Core.Services;

/// <summary>
/// Aggregate completion readiness report produced by <see cref="TaskCompletionGate"/>.
/// </summary>
public sealed record TaskCompletionEvaluation(
    Guid TaskId,
    bool CanComplete,
    int TotalRequirements,
    int MandatoryRequirements,
    int SatisfiedMandatoryCount,
    int SatisfiedTotalCount,
    int ProgressPercentage,
    IReadOnlyList<RequirementEvaluationResult> Evaluations,
    IReadOnlyList<RequirementEvaluationResult> Blockers);

/// <summary>
/// Domain service that enforces requirement-gated task completion by polymorphically
/// evaluating every <see cref="TaskRequirement"/> attached to a <see cref="GroupTask"/>.
/// </summary>
public sealed class TaskCompletionGate : ITaskCompletionGate
{
    /// <inheritdoc />
    public TaskCompletionEvaluation Evaluate(
        GroupTask task,
        IReadOnlyDictionary<Guid, GroupMember>? membersById = null)
    {
        ArgumentNullException.ThrowIfNull(task);

        var evaluations = task.Requirements
            .OrderBy(r => r.OrderIndex)
            .ThenBy(r => r.CreatedAtUtc)
            .Select(req => req.EvaluateCompletion(task.ProofSubmissions, membersById))
            .ToList();

        var mandatory = evaluations.Where(e => e.IsMandatory).ToList();
        var blockers = mandatory.Where(e => !e.IsSatisfied).ToList();

        var totalCount = evaluations.Count;
        var mandatoryCount = mandatory.Count;
        var satisfiedMandatory = mandatoryCount - blockers.Count;
        var satisfiedTotal = evaluations.Count(e => e.IsSatisfied);

        // Compute percentage against mandatory requirements when present, otherwise all requirements.
        int progress;
        if (mandatoryCount > 0)
        {
            progress = (int)Math.Round(satisfiedMandatory * 100.0 / mandatoryCount, MidpointRounding.AwayFromZero);
        }
        else if (totalCount > 0)
        {
            progress = (int)Math.Round(satisfiedTotal * 100.0 / totalCount, MidpointRounding.AwayFromZero);
        }
        else
        {
            progress = 100;
        }

        return new TaskCompletionEvaluation(
            task.Id,
            CanComplete: blockers.Count == 0,
            TotalRequirements: totalCount,
            MandatoryRequirements: mandatoryCount,
            SatisfiedMandatoryCount: satisfiedMandatory,
            SatisfiedTotalCount: satisfiedTotal,
            ProgressPercentage: progress,
            Evaluations: evaluations,
            Blockers: blockers);
    }
}
