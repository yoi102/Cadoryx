using Microsoft.Diagnostics.NETCore.Client;
using Microsoft.Diagnostics.Runtime;
// Prints the managed stack of every thread of a running process (suspends it briefly; does not kill it).
// When ClrMD cannot read the process (an integration test host on .NET 11 reported "version 10" on 2026-12-01), the process is written to a
// dump through the runtime's diagnostics channel instead, so that a stall still leaves something to read later.
// Usage: TestHangWatch <pid> [dump folder] [--dump]; --dump writes the dump without trying the stacks.
int pid=int.Parse(args[0]);var folderArgument=args.Skip(1).FirstOrDefault(a=>a!="--dump");
try
{
    if(args.Contains("--dump"))throw new NotSupportedException("--dump asked for a dump.");
    using var target=DataTarget.AttachToProcess(pid,suspend:true);
    var runtime=target.ClrVersions[0].CreateRuntime();
    foreach(var thread in runtime.Threads)
    {
        var frames=thread.EnumerateStackTrace().Take(60).Select(f=>f.ToString()).Where(s=>!string.IsNullOrEmpty(s)).ToList();
        if(frames.Count==0)continue;
        Console.WriteLine($"=== thread {thread.ManagedThreadId} (os {thread.OSThreadId}) {thread.State}");
        foreach(var frame in frames)Console.WriteLine("  "+frame);
    }
}
catch(Exception error) when(error is NotSupportedException or InvalidOperationException or ClrDiagnosticsException)
{
    Console.WriteLine($"Managed stacks unavailable ({error.GetType().Name}: {error.Message}); writing a dump instead.");
    var folder=folderArgument??Path.GetTempPath();Directory.CreateDirectory(folder);
    var file=Path.Combine(folder,$"hang-{pid}-{DateTime.Now:yyyyMMdd-HHmmss}.dmp");
    new DiagnosticsClient(pid).WriteDump(DumpType.WithHeap,file);
    Console.WriteLine($"Dump: {file}");
}
