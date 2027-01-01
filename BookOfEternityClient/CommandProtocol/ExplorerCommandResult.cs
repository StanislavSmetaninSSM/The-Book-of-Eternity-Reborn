using System.Text.Json.Serialization;

namespace BookOfEternityClient.CommandProtocol;

public sealed class ExplorerCommandResult
{
    public string Command { get; init; } = string.Empty;
    public CommandExecutionState State { get; init; } = CommandExecutionState.Completed;
    public List<UiBlock> Blocks { get; init; } = [];
    public List<UiAction> Actions { get; init; } = [];
    public List<UiPrompt> Prompts { get; init; } = [];
    public List<UiNotification> Notifications { get; init; } = [];
    public UiPromptSession? InteractiveSession { get; init; }
    public string? PendingGmAction { get; init; }
    /// <summary>Confirms an already queued client action; permits only read-only scene observation.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool QueuedGmTurn { get; init; }
    [JsonIgnore]
    internal Services.WoundCommandState? WoundCommandState { get; init; }
    [JsonIgnore]
    internal Services.ElyaraVisitCommandState? ElyaraVisitCommandState { get; init; }
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CommandExecutionState
{
    Completed,
    RequiresInput,
    Pending,
    Blocked,
    Failed
}
