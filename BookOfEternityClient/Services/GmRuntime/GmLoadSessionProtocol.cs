using System.Text.Json.Serialization;

namespace BookOfEternityClient.Services.GmRuntime;

[JsonConverter(typeof(JsonStringEnumConverter<GmLoadMainState>))]
public enum GmLoadMainState { NoActiveSession, Stopped, Running, StartedNotReady, Refused, Cancelled, Uncertain }

internal sealed record GmLoadSessionReply([property:JsonRequired] bool Ok,[property:JsonRequired] string OperationId,[property:JsonRequired] GmLoadMainState State,
    GmSessionRunIdentity? MainIdentity=null,TerminalIdentity? TerminalIdentity=null,string? Error=null,string? ReceiptPhase=null);

internal sealed record GmLoadSessionFrame(string Command,string OperationId,
    [property:JsonRequired] bool Committed,[property:JsonRequired] bool RefreshConfirmed,string? EstablishedGeneration);
