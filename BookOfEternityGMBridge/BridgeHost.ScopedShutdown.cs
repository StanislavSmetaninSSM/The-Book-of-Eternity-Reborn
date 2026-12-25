using System.Text.Json;
using BookOfEternityClient.Services.GmRuntime;

namespace BookOfEternityGMBridge;

internal sealed partial class BridgeHost
{
    // A scoped shutdown is a single request and a single original receipt.
    // Its duplex peer may withdraw before the first durable stop attempt;
    // loss afterwards is uncertainty, not authority to repeat the request.
    private async Task ServeScopedTerminalControlAsync(Stream stream,MainOperationReader reader,BridgeRequest request,bool restart,CancellationToken peerToken)
    {
        if(request.WaitForContention && !Guid.TryParseExact(request.OperationId,"N",out _))
            throw new InvalidDataException("Scoped shutdown wait lacks an original operation identity.");
        using var monitorLifetime=CancellationTokenSource.CreateLinkedTokenSource(peerToken);
        using var beforeMetadata=CancellationTokenSource.CreateLinkedTokenSource(peerToken);
        var sync=new object();
        var began=false;
        async Task WatchPeerAsync()
        {
            // No second command belongs on this short, one-shot peer.
            try { _=await reader.ReadAsync<JsonElement?>(monitorLifetime.Token); }
            catch(OperationCanceledException) when(monitorLifetime.IsCancellationRequested) { return; }
            catch(Exception error) when(error is IOException or InvalidDataException or JsonException or ObjectDisposedException) { }
            lock(sync)
                if(!began && !monitorLifetime.IsCancellationRequested)beforeMetadata.Cancel();
        }
        var watch=WatchPeerAsync();
        void BeginMetadata()
        {
            lock(sync)
            {
                beforeMetadata.Token.ThrowIfCancellationRequested();
                began=true;
            }
        }
        var pulse=request.WaitForContention
            ? MainOperationReader.CreateBridgeWaitPulse(stream,request.OperationId!,peerToken)
            : null;
        async Task ReportWaitAsync()
        {
            bool committed;
            lock(sync)committed=began;
            if(!committed)beforeMetadata.Token.ThrowIfCancellationRequested();
            if(pulse==null)return;
            try {await pulse();}
            catch(Exception error) when(error is IOException or OperationCanceledException or ObjectDisposedException)
            {
                if(!committed)
                {
                    beforeMetadata.Cancel();
                    beforeMetadata.Token.ThrowIfCancellationRequested();
                }
                // Do not abandon the original *already started* stop because
                // its progress response or caller disappeared.
                pulse=null;
            }
        }
        try
        {
            await ProcessConnectedRequestAsync(stream,async () =>
            {
                try
                {
                    await StopExpectedMainAsync(request,beforeMetadata.Token,
                        request.WaitForContention ? ReportWaitAsync : null,BeginMetadata,restart:restart);
                }
                catch(OperationCanceledException) when(beforeMetadata.IsCancellationRequested && !began)
                {
                    // Original peer withdrew before metadata or terminal effect.
                    return;
                }
                var response=restart?BridgeResponse.Success(SnapshotStatus()):FinishShutdownResponse();
                try
                {
                    using var reply=CancellationTokenSource.CreateLinkedTokenSource(peerToken);
                    reply.CancelAfter(TimeSpan.FromSeconds(3));
                    await WriteMessageAsync(stream,response,reply.Token);
                }
                finally
                {
                    // Scoped stop is already durably acknowledged; never
                    // leave an empty keeper serving stale status after loss.
                    if(!restart)_cts.Cancel();
                }
            },peerToken);
        }
        finally
        {
            monitorLifetime.Cancel();
            await watch;
        }
    }
}
