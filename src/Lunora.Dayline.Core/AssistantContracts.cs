namespace Lunora.Dayline.Core;

/// <summary>Available assistant backends. Basic is always available and never requires a network connection.</summary>
public enum AssistantProviderKind
{
    Basic,
    Local,
    Cloud
}

/// <summary>Capabilities requested from an assistant provider.</summary>
[Flags]
public enum AssistantCapability
{
    None = 0,
    ReadProjects = 1,
    ReadTasks = 2,
    CreateTask = 4,
    UpdateTask = 8,
    CompleteTask = 16,
    RescheduleTask = 32,
    PlanDay = 64
}

public enum AssistantIntentKind
{
    Unknown,
    AnswerQuestion,
    ListTasks,
    ListProjects,
    CreateTask,
    UpdateTask,
    CompleteTask,
    RescheduleTask,
    PlanDay
}

/// <summary>A provider-neutral request. Context is deliberately explicit and contains no filesystem handles.</summary>
public sealed record AssistantRequest(
    string Message,
    DateTimeOffset RequestedAt,
    AssistantCapability AllowedCapabilities,
    IReadOnlyList<AssistantTaskContext>? Tasks = null,
    IReadOnlyList<AssistantProjectContext>? Projects = null,
    IReadOnlyList<AssistantConversationTurn>? History = null,
    IReadOnlyList<AssistantStageContext>? Stages = null,
    IReadOnlyList<AssistantDependencyContext>? Dependencies = null,
    IReadOnlyList<AssistantReferenceContext>? References = null,
    string ResponseLanguage = "ru");

public sealed record AssistantTaskContext(
    string Id,
    string Title,
    string? Project,
    string Status,
    string Priority,
    DateTimeOffset? DueAt,
    int? EstimateMinutes,
    string? Notes = null,
    DateTimeOffset? StartsAt = null,
    DateTimeOffset? EndsAt = null,
    string? Assignee = null,
    int? ActualMinutes = null,
    string? Stage = null,
    string? StageId = null);

public sealed record AssistantProjectContext(
    string Name,
    string? Description,
    string Status);

public sealed record AssistantConversationTurn(string Role, string Content);
public sealed record AssistantStageContext(string Project, string Name, string? Description, string Status, DateOnly? StartsOn, DateOnly? EndsOn, string? Id = null);
public sealed record AssistantDependencyContext(string Task, string Prerequisite);
public sealed record AssistantReferenceContext(string Project, string FileName, string Category, string? Notes, string? LinkedTask);

/// <summary>Structured proposal returned by an assistant. It is a proposal, never an executed operation.</summary>
public sealed record AssistantProposal(
    AssistantIntentKind Intent,
    string Summary,
    string? TargetId = null,
    string? Title = null,
    string? Project = null,
    DateTimeOffset? DueAt = null,
    int? EstimateMinutes = null,
    string? Priority = null,
    bool RequiresConfirmation = false);

public sealed record AssistantProviderResponse(
    bool Handled,
    string Message,
    AssistantProposal? Proposal = null);

/// <summary>Provider contract shared by built-in, local and future cloud assistants.</summary>
public interface IAssistantProvider
{
    AssistantProviderKind Kind { get; }
    string DisplayName { get; }
    bool IsAvailable { get; }
    Task<AssistantProviderResponse> RespondAsync(AssistantRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Provider selection policy. Basic is the guaranteed fallback if an optional provider is unavailable.</summary>
public static class AssistantProviderSelection
{
    public static IAssistantProvider Select(
        AssistantProviderKind preferred,
        IEnumerable<IAssistantProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);
        var available = providers.Where(x => x.IsAvailable).ToList();
        return available.FirstOrDefault(x => x.Kind == preferred)
            ?? available.FirstOrDefault(x => x.Kind == AssistantProviderKind.Basic)
            ?? throw new InvalidOperationException("The built-in Atlas Basic assistant provider is unavailable.");
    }
}

/// <summary>Central safety policy for proposals returned by any model provider.</summary>
public static class AssistantProposalPolicy
{
    public static bool IsAllowed(AssistantProposal proposal, AssistantCapability allowed)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        var required = proposal.Intent switch
        {
            AssistantIntentKind.AnswerQuestion => AssistantCapability.None,
            AssistantIntentKind.ListTasks => AssistantCapability.ReadTasks,
            AssistantIntentKind.ListProjects => AssistantCapability.ReadProjects,
            AssistantIntentKind.CreateTask => AssistantCapability.CreateTask,
            AssistantIntentKind.UpdateTask => AssistantCapability.UpdateTask,
            AssistantIntentKind.CompleteTask => AssistantCapability.CompleteTask,
            AssistantIntentKind.RescheduleTask => AssistantCapability.RescheduleTask,
            AssistantIntentKind.PlanDay => AssistantCapability.PlanDay,
            _ => (AssistantCapability?)null
        };

        if (required is null || (allowed & required.Value) != required.Value)
            return false;

        if (proposal.Intent is AssistantIntentKind.CreateTask && string.IsNullOrWhiteSpace(proposal.Title))
            return false;
        if (proposal.Intent is AssistantIntentKind.UpdateTask or AssistantIntentKind.CompleteTask or AssistantIntentKind.RescheduleTask
            && string.IsNullOrWhiteSpace(proposal.TargetId))
            return false;
        if (proposal.Intent is AssistantIntentKind.RescheduleTask && proposal.DueAt is null)
            return false;
        if (proposal.Intent is AssistantIntentKind.UpdateTask && proposal.Title is null && proposal.Project is null
            && proposal.DueAt is null && proposal.EstimateMinutes is null && proposal.Priority is null)
            return false;
        if (proposal.EstimateMinutes is <= 0)
            return false;

        // A provider cannot opt itself out of confirmation for state-changing operations.
        return true;
    }

    public static bool MustConfirm(AssistantProposal proposal) => proposal.Intent is
        AssistantIntentKind.CreateTask or AssistantIntentKind.UpdateTask or
        AssistantIntentKind.CompleteTask or AssistantIntentKind.RescheduleTask or
        AssistantIntentKind.PlanDay || proposal.RequiresConfirmation;
}
