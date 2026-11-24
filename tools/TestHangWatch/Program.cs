using Microsoft.Diagnostics.Runtime;
// Prints the managed stack of every thread of a running process (suspends it briefly; does not kill it).
int pid=int.Parse(args[0]);
using var target=DataTarget.AttachToProcess(pid,suspend:true);
var runtime=target.ClrVersions[0].CreateRuntime();
foreach(var thread in runtime.Threads)
{
    var frames=thread.EnumerateStackTrace().Take(60).Select(f=>f.ToString()).Where(s=>!string.IsNullOrEmpty(s)).ToList();
    if(frames.Count==0)continue;
    Console.WriteLine($"=== thread {thread.ManagedThreadId} (os {thread.OSThreadId}) {thread.State}");
    foreach(var frame in frames)Console.WriteLine("  "+frame);
}
