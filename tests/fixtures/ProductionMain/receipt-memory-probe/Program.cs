using System.Reflection;
using System.Runtime.Loader;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

string dir = Path.GetDirectoryName(Path.GetFullPath(args[0]))!;
AssemblyLoadContext.Default.Resolving += (context,name) =>
{
    var candidate = Path.Combine(dir,name.Name+".dll");
    return File.Exists(candidate) ? context.LoadFromAssemblyPath(candidate) : null;
};
var asm=AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(args[0]));
var service=asm.GetType("BookOfEternityClient.Services.MortalLivingWorldReceipt",true)!;
var contextType=asm.GetType("BookOfEternityClient.Services.MortalLivingWorldAssessmentContext",true)!;
var ctx=Activator.CreateInstance(contextType,"bench-session","bench-request",1,0L,240L,0L,0L,240,1440)!;
var report=JsonSerializer.SerializeToNode(new {schemaVersion=1,sessionId="bench-session",requestId="bench-request",turn=1,
    fromMinute=0,toMinute=240,resolution="noSignificantChange",audit=new[]{"npcs","factions","locations","projects","world"}.Select(scope=>new{scope,reason="Проверено без изменений."}),events=Array.Empty<object>()})!.AsObject();
var flags=BindingFlags.Static|BindingFlags.NonPublic;
var build=service.GetMethod("Build",flags)!;
var validate=service.GetMethod("ValidateHistory",flags)!;
var prepare=service.GetMethod("PrepareOriginalHistory",flags)!;
var strictType=asm.GetType("BookOfEternityClient.Core.StrictJsonAuthority",true)!;
var deserialize=strictType.GetMethods(flags).Single(m=>m.Name=="Deserialize"&&m.GetParameters()[0].ParameterType==typeof(string)).MakeGenericMethod(typeof(JsonObject));
var bytes=File.ReadAllBytes(args[1]);
var empty=prepare.Invoke(null,new object?[]{null})!;
var append=empty.GetType().GetMethod("Append",BindingFlags.Instance|BindingFlags.NonPublic)!;
_=build.Invoke(null,new object?[]{"bench-snapshot",ctx,report,null});
_=append.Invoke(empty,new[]{"bench-snapshot",ctx,report});

long peak() => Process.GetCurrentProcess().PeakWorkingSet64;
GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
long initial = GC.GetAllocatedBytesForCurrentThread(), initialPeak=peak();
var timer=Stopwatch.StartNew();
var prepared=prepare.Invoke(null,new object[]{bytes})!;
var prepTime=timer.Elapsed.TotalSeconds;var prepAlloc=GC.GetAllocatedBytesForCurrentThread()-initial;var prepPeak=peak();
var res=append.Invoke(prepared,new[]{(object)"bench-snapshot",ctx,report})!;
var output=(byte[])res.GetType().GetProperty("HistoryBytes")!.GetValue(res)!;
var finalTime=timer.Elapsed.TotalSeconds;var finalAlloc=GC.GetAllocatedBytesForCurrentThread()-initial;var finalPeak=peak();
var prefix=Encoding.UTF8.GetPreamble();
var tail=bytes.AsSpan(); var close=tail.LastIndexOf((byte)']');
if(close<0 || !output.AsSpan(prefix.Length,close).SequenceEqual(tail[..close]) || !output.AsSpan(output.Length-(tail.Length-close)).SequenceEqual(tail[close..]))
 throw new Exception("Exact old lexical prefix/suffix not preserved");
Console.WriteLine(JsonSerializer.Serialize(new {sourceBytes=bytes.Length,prepareSeconds=prepTime,appendTotalSeconds=finalTime,prepareAllocatedBytes=prepAlloc,totalAllocatedBytes=finalAlloc,initialPeakBytes=initialPeak,preparePeakBytes=prepPeak,finalPeakBytes=finalPeak,outputBytes=output.Length,sourceSHA256=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)),outputSHA256=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(output))}));
