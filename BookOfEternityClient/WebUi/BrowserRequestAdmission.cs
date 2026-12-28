using Microsoft.AspNetCore.Http;
using BookOfEternityClient.Core;

namespace BookOfEternityClient.WebUi;

/// <summary>
/// Queues this host's state handlers before they enter the finite physical owner
/// guard. This is scheduling only; every handler retains its existing authority checks.
/// </summary>
internal sealed class BrowserRequestAdmission(FileSystemManager files) : IEndpointFilter
{
    internal sealed class ReadObservationMarker { }
    internal static readonly ReadObservationMarker ReadObservation=new();
    // No WaitHandle is created. Keep this managed-only gate alive with in-flight
    // handlers, which may unwind after an aborted host shutdown disposes DI.
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        await _gate.WaitAsync(context.HttpContext.RequestAborted);
        try
        {
            context.HttpContext.RequestAborted.ThrowIfCancellationRequested();
            var observation=HttpMethods.IsGet(context.HttpContext.Request.Method) &&
                context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<ReadObservationMarker>()!=null;
            using var wait=observation?files.BeginBrowserReadAdmissionWait(context.HttpContext.RequestAborted):null;
            try { return await next(context); }
            catch(FileSystemManager.BrowserReadWaitRetiredException) when(observation)
            {
                return Results.Conflict(new { error = "Исходное состояние книги сменилось во время ожидания. Обновите экран." });
            }
        }
        finally { _gate.Release(); }
    }
}
