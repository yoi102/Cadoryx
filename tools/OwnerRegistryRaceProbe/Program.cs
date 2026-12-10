using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.Probes;
using OCCT;

// Through OCCT.Wrapper 8.0.1-preview.16 (Cadoryx used preview.5 until 2026-12-11; the order is fixed from preview.17, D180 in the wrapper's docs/decisions.md)
// the proxy destructor (CSharp_OCCT_delete_*) frees the native proxy, only then removes it from the binding
// owner registry (Untrack), and then refreshes the owners of the deleted proxy when its address is registered (OwnerCallScope::Complete →
// IsTracked → TrackProxy<T>). If another thread allocates a proxy at the freed address and registers it in between, the deleting thread reads
// that object as the deleted type: a TDF_Label refresh dereferences a geometry handle as a label node (access violation), a
// Handle_NCollection_HArray1_double refresh iterates garbage bounds (a hang). Both were found in the 2026-12-03 integration dumps.
//
// Label threads and geometry threads share no OCCT object: each has its own TDF_Data or its own points. All they share is the wrapper's
// process-wide registry and the heap. Geometry threads keep their newest lines alive, so few small heap blocks are free and a block just freed
// is soon taken again. Modes:
// - serial: the same work interleaved on one thread (control; nothing can run between a free and its refresh).
// - one-core: everything on processor 0; the geometry threads run at a higher priority and wake every millisecond for a few lines, so they
//   preempt a label thread at arbitrary points — sometimes between its free and its refresh — and take the block it just freed.
// - concurrent: plain threads on all processors (the heap's per-processor blocks make cross-thread reuse of one block rare there).
// Without a debugger the race shows up rarely (once in about 15 one-core minutes on the first try). --under-cdb runs each child under cdb, which
// gives the child Windows' debug heap: a freed block is handed to the next allocation of its size, so the block a label thread just freed goes
// to the geometry thread's next proxy and one-core faults within seconds. The serial control under the same debug heap does not.
//
// Two more kinds of work run what stood on the stacks of the 2026-12-10 crashes (docs/AF_RESUME_PLAN.md 9.64). Every thread has its own box, so a
// fault there cannot come from how Cadoryx owns or shares its lists:
// - --work topology repeats Cadoryx's GetTopologyAdjacency and, every 16th time, GetSelfInterferenceReport. They release maps as well as lists, and
//   under the debug heap the first fault is in the release of the adjacency map.
// - --work lists repeats only the two list results inside them and releases them: the first group of threads takes the analyzer's check results,
//   the second the faces of an edge. These are the two destructors of the crashes, and their refresh follows the list's nodes.
//
//   OwnerRegistryRaceProbe <new output directory> [rounds=10] [seconds=60] [--work labels|topology|lists] [--modes serial,one-core,concurrent] [--under-cdb <cdb.exe>] [--beside-tests]
//   OwnerRegistryRaceProbe --child serial|one-core|concurrent <seconds> <label threads> <geometry threads> labels|topology|lists
if(args is ["--child",var childMode,var childSeconds,var childLabels,var childGeometry,var childWork])
    return Child(childMode,int.Parse(childSeconds,CultureInfo.InvariantCulture),int.Parse(childLabels,CultureInfo.InvariantCulture),
        int.Parse(childGeometry,CultureInfo.InvariantCulture),childWork);
const string Usage="Usage: OwnerRegistryRaceProbe <new output directory> [rounds=10] [seconds=60] [--work labels|topology|lists] [--modes serial,one-core,concurrent] [--under-cdb <cdb.exe>] [--beside-tests]";
bool besideTests=args.Contains("--beside-tests");
string[] modes=["serial","one-core","concurrent"];
string? cdb=null;
string kind="labels";
var positional=new List<string>();
for(int index=0;index<args.Length;index++)
{
    if(args[index]=="--beside-tests")continue;
    if(args[index]=="--modes")
    {
        if(index+1>=args.Length)throw new ArgumentException(Usage);
        modes=args[++index].Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        if(modes.Length==0||modes.Any(x=>x is not ("serial" or "one-core" or "concurrent")))throw new ArgumentException(Usage);
        continue;
    }
    if(args[index]=="--work")
    {
        if(index+1>=args.Length)throw new ArgumentException(Usage);
        kind=args[++index];
        if(kind is not ("labels" or "topology" or "lists"))throw new ArgumentException(Usage);
        continue;
    }
    if(args[index]=="--under-cdb")
    {
        if(index+1>=args.Length)throw new ArgumentException(Usage);
        cdb=Path.GetFullPath(args[++index]);
        if(!File.Exists(cdb))throw new FileNotFoundException("cdb was not found.",cdb);
        continue;
    }
    positional.Add(args[index]);
}
if(positional.Count is < 1 or > 3)throw new ArgumentException(Usage);
string output=Path.GetFullPath(positional[0]);
int rounds=positional.Count>1?int.Parse(positional[1],CultureInfo.InvariantCulture):10;
int seconds=positional.Count>2?int.Parse(positional[2],CultureInfo.InvariantCulture):60;
if(rounds<1||seconds<1)throw new ArgumentOutOfRangeException(nameof(args),"Rounds and seconds must be positive.");
if(Directory.Exists(output))throw new InvalidOperationException("Evidence already exists: "+output);
int testHosts=Process.GetProcessesByName("testhost").Length;
if(testHosts!=0&&!besideTests)throw new InvalidOperationException("A test run is active; pass --beside-tests to record that it overlapped.");
Directory.CreateDirectory(output);
string? cdbScript=null;
if(cdb is not null)
{
    // On the first-chance access violation: registers and stack, then (at the label and list refreshes' fault sites rsi holds the deleted proxy's
    // address) what that address holds now and the RTTI name of the object it points to. .catch keeps a failed read from skipping the quit.
    cdbScript=Path.Combine(output,"child.cdb");
    File.WriteAllLines(cdbScript,
    [
        ".sympath \"\"",
        "sxe -c \".echo ==== FIRST-CHANCE AV; r; u @rip L1; kn 12; .echo ==== rsi AND WHAT IT HOLDS; .catch { dq @rsi L5 }; .catch { dq poi(@rsi) L2 }; "+
            ".catch { r $t0 = poi(poi(poi(@rsi))-8); da (@$t0 - dwo(@$t0+0x14)) + dwo(@$t0+0xc) + 0x10 }; .echo ==== END; q\" av",
        "g",
    ]);
}
int perGroup=Math.Max(2,Environment.ProcessorCount/4);
var results=new List<RoundResult>();
// The serial control and the concurrent rounds alternate, so a machine-wide disturbance cannot favour one of them.
for(int round=1;round<=rounds;round++)
    foreach(string mode in modes)
        results.Add(mode switch
        {
            "serial"=>RunChild(output,round,mode,seconds,1,1,kind,cdb,cdbScript),
            "one-core"=>RunChild(output,round,mode,seconds,1,1,kind,cdb,cdbScript),
            _=>RunChild(output,round,mode,seconds,perGroup,perGroup,kind,cdb,cdbScript),
        });
var report=new
{
    probe="OwnerRegistryRaceProbe",
    started=results[0].Started,
    machine=new{Environment.MachineName,Environment.ProcessorCount,os=Environment.OSVersion.VersionString},
    testHostsAtStart=testHosts,
    besideTests,
    work=kind,
    secondsPerRound=seconds,
    threadsPerGroup=perGroup,
    modes,
    underCdb=cdb,
    rounds=results,
    serialEnded=Summary(results.Where(x=>x.Mode=="serial")),
    oneCoreEnded=Summary(results.Where(x=>x.Mode=="one-core")),
    concurrentEnded=Summary(results.Where(x=>x.Mode=="concurrent")),
};
string json=JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
File.WriteAllText(Path.Combine(output,"result.json"),json);
Console.WriteLine(json);
// Exit 0 only when every round, serial and concurrent, ran to its deadline and returned normally.
return results.All(x=>x.Ending=="completed")?0:1;

static Dictionary<string,int> Summary(IEnumerable<RoundResult> rows)=>rows.GroupBy(x=>x.Ending).ToDictionary(x=>x.Key,x=>x.Count());

static RoundResult RunChild(string output,int round,string mode,int seconds,int labels,int geometry,string kind,string? cdb,string? cdbScript)
{
    string name=$"round-{round:D2}-{mode}";
    var start=new ProcessStartInfo(cdb??Environment.ProcessPath!)
    {
        RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false,
        WorkingDirectory=AppContext.BaseDirectory,
    };
    if(cdb is not null)foreach(string argument in (string[])["-G","-cf",cdbScript!,Environment.ProcessPath!])start.ArgumentList.Add(argument);
    foreach(string argument in (string[])["--child",mode,seconds.ToString(CultureInfo.InvariantCulture),labels.ToString(CultureInfo.InvariantCulture),
        geometry.ToString(CultureInfo.InvariantCulture),kind])start.ArgumentList.Add(argument);
    // Without a debugger the runtime writes a small dump (stacks and registers) when the child dies of a native fault.
    if(cdb is null)
    {
        start.Environment["DOTNET_DbgEnableMiniDump"]="1";
        start.Environment["DOTNET_DbgMiniDumpType"]="1";
        start.Environment["DOTNET_DbgMiniDumpName"]=Path.Combine(output,name+"-%p.dmp");
    }
    var started=DateTimeOffset.Now;var watch=Stopwatch.StartNew();
    using var process=Process.Start(start)!;
    var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
    // A finished round returns within seconds of its deadline; a refresh looping over garbage bounds never does.
    bool exited=process.WaitForExit(TimeSpan.FromSeconds(seconds+120));
    if(!exited){process.Kill(true);process.WaitForExit();}
    string outText=stdout.GetAwaiter().GetResult(),errText=stderr.GetAwaiter().GetResult();
    File.WriteAllText(Path.Combine(output,name+(cdb is null?".stdout.txt":".cdb.txt")),outText);
    File.WriteAllText(Path.Combine(output,name+".stderr.txt"),errText);
    int code=process.ExitCode;
    // A fault the wrapper translates (MSVC's dynamic_cast reports a bad object as "Access violation - no RTTI data!") surfaces as an
    // unhandled managed exception (0xE0434352) from the Dispose call; one it does not translate kills the process with 0xC0000005.
    // Under cdb the child's fate is in cdb's log: the access-violation handler prints its marker line and quits, killing the child.
    string[] lines=outText.Split('\n').Select(x=>x.TrimEnd('\r')).ToArray();
    int fault=Array.FindIndex(lines,x=>x.StartsWith("==== FIRST-CHANCE AV",StringComparison.Ordinal));
    string ending=fault>=0?"access-violation":!exited?"hang":code==0?"completed":unchecked((uint)code) switch
    {
        0xC0000005=>"access-violation",
        0xE0434352=>"unhandled-exception",
        var other=>"exit-"+other.ToString("X8",CultureInfo.InvariantCulture),
    };
    var counts=lines.Select(x=>x.Trim()).LastOrDefault(x=>x.StartsWith("{\"mode\"",StringComparison.Ordinal));
    string? details=fault>=0?string.Join("\n",lines.Skip(fault).TakeWhile(x=>!x.StartsWith("==== END",StringComparison.Ordinal))
        .Where(x=>!x.StartsWith("*** WARNING: Unable to verify checksum",StringComparison.Ordinal)).Take(60)):FirstFrames(errText);
    var row=new RoundResult(round,mode,labels,geometry,started,Math.Round(watch.Elapsed.TotalSeconds,1),ending,
        exited?unchecked((uint)code).ToString("X8",CultureInfo.InvariantCulture):null,counts,details);
    Console.Error.WriteLine($"{name}: {ending} after {row.Seconds:F1}s");
    return row;
}

static string? FirstFrames(string stderr)
{
    var lines=stderr.Split('\n').Select(x=>x.TrimEnd()).Where(x=>x.Length>0).Take(8).ToArray();
    return lines.Length==0?null:string.Join(" | ",lines);
}

static int Child(string mode,int seconds,int labelThreads,int geometryThreads,string kind)
{
    // The first group is the one whose releases are refreshed; the second registers the proxies that can take a freed address.
    (Func<IRaceWork> releases,Func<IRaceWork> registers)=kind switch
    {
        "labels"=>((Func<IRaceWork>)(()=>new LabelWork()),(Func<IRaceWork>)(()=>new GeometryWork())),
        "topology"=>(()=>new TopologyWork(),()=>new TopologyWork()),
        "lists"=>(()=>new ListWork(true),()=>new ListWork(false)),
        _=>throw new ArgumentException("Work must be labels, topology or lists.",nameof(kind)),
    };
    if(mode is not ("serial" or "one-core" or "concurrent"))throw new ArgumentException("Mode must be serial, one-core or concurrent.",nameof(mode));
    bool oneCore=mode=="one-core";
    if(oneCore)
    {
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("The probe runs on the win-x64 wrapper.");
        using var self=Process.GetCurrentProcess();
        self.ProcessorAffinity=1;
        // One-millisecond sleeps; restored by Windows when the process ends.
        if(Winmm.timeBeginPeriod(1)!=0)throw new InvalidOperationException("The 1 ms timer resolution is not available.");
    }
    var runtime=NativeRuntime.Info;
    var deadline=Stopwatch.StartNew();var limit=TimeSpan.FromSeconds(seconds);
    long labelOps=0,geometryOps=0;
    // The processors the work really ran on, sampled every 256 steps: one-core must show exactly one.
    var processors=new System.Collections.Concurrent.ConcurrentDictionary<int,byte>();
    if(mode=="serial")
    {
        // One thread, the same two kinds of work interleaved: proxies are freed and reused, but never by another thread in between.
        using var labels=releases();using var geometry=registers();
        while(deadline.Elapsed<limit)
        {
            processors.TryAdd(Thread.GetCurrentProcessorId(),0);
            for(int step=0;step<256;step++){labels.Step(step);geometry.Step(step);labelOps++;geometryOps++;}
        }
    }
    else
    {
        using var ready=new Barrier(labelThreads+geometryThreads);
        var threads=new List<Thread>();
        for(int index=0;index<labelThreads;index++)
            threads.Add(new Thread(()=>{using var work=releases();ready.SignalAndWait();long done=0;
                while(deadline.Elapsed<limit){processors.TryAdd(Thread.GetCurrentProcessorId(),0);for(int step=0;step<256;step++){work.Step(step);done++;}}
                Interlocked.Add(ref labelOps,done);}){IsBackground=false,Name="label"});
        for(int index=0;index<geometryThreads;index++)
            threads.Add(new Thread(()=>{using var work=registers();ready.SignalAndWait();long done=0;
                if(oneCore)
                    while(deadline.Elapsed<limit){processors.TryAdd(Thread.GetCurrentProcessorId(),0);for(int step=0;step<4;step++){work.Step(step);done++;}Thread.Sleep(1);}
                else
                    while(deadline.Elapsed<limit){processors.TryAdd(Thread.GetCurrentProcessorId(),0);for(int step=0;step<256;step++){work.Step(step);done++;}}
                Interlocked.Add(ref geometryOps,done);}){IsBackground=false,Name="geometry",Priority=oneCore?ThreadPriority.Highest:ThreadPriority.Normal});
        foreach(var thread in threads)thread.Start();
        foreach(var thread in threads)thread.Join();
    }
    var payload=ProbePayload.Native().Select(x=>new{x.Name,x.Sha256}).ToArray();
    Console.WriteLine(JsonSerializer.Serialize(new{mode,work=kind,labelThreads,geometryThreads,labelOps,geometryOps,processors=processors.Keys.Order().ToArray(),
        runtime.PackageVersion,runtime.AbiFingerprint,runtime.OcctVersion,native=payload}));
    return 0;
}

internal sealed record RoundResult(int Round,string Mode,int LabelThreads,int GeometryThreads,DateTimeOffset Started,double Seconds,string Ending,
    string? ExitCode,string? Counts,string? Details);

internal interface IRaceWork:IDisposable{void Step(int step);}

/// <summary>A private OCAF data framework whose child labels are looked up and released: every release runs the TDF_Label proxy destructor.</summary>
internal sealed class LabelWork:IRaceWork
{
    private readonly Handle_TDF_Data data=Handle_TDF_Data.Create();
    private readonly TDF_Label root;

    public LabelWork()
    {
        root=data.Root();
        for(int tag=1;tag<=8;tag++){using var child=root.FindChild(tag,true);}
    }

    public void Step(int step)
    {
        using var child=root.FindChild(1+(step&7),false);
        if(child.IsNull())throw new InvalidOperationException("A label created at start is missing.");
    }

    public void Dispose(){root.Dispose();data.Dispose();}
}

/// <summary>Private points from which 2D lines are made: every creation allocates and registers an 8-byte handle proxy. The newest lines stay
/// alive, so most small heap blocks are in use and a block another thread frees is soon taken by a line that stays registered for a while.</summary>
internal sealed class GeometryWork:IRaceWork
{
    private const int Alive=512;
    private readonly gp_Pnt2d point=new(1,2);
    private readonly gp_Dir2d direction=new(1,0);
    private readonly Queue<Handle_Geom2d_Line> lines=new();

    public void Step(int step)
    {
        var line=Handle_Geom2d_Line.Create(point,direction);
        lines.Enqueue(line);
        if(line.IsNull())throw new InvalidOperationException("No line was made.");
        if(lines.Count>Alive)lines.Dequeue().Dispose();
    }

    public void Dispose()
    {
        while(lines.Count>0)lines.Dequeue().Dispose();
        point.Dispose();direction.Dispose();
    }
}

/// <summary>A private box on which Cadoryx's own adjacency and self-interference reports are repeated: each edge releases a list of shapes, each
/// self-interference report a list of check results. The results are checked, so a wrong answer is found as well as a fault.</summary>
internal sealed class TopologyWork:IRaceWork
{
    private readonly TopoDS_Shape box;

    public TopologyWork(){using var maker=new BRepPrimAPI_MakeBox(10,20,30);box=maker.Shape();}

    public void Step(int step)
    {
        using(var topology=box.GetTopologyAdjacency(TopAbs_ShapeEnum.TopAbs_EDGE,TopAbs_ShapeEnum.TopAbs_FACE))
            if(topology.Items.Count!=12||topology.Ancestors.Count!=6||topology.RelationCount!=24)throw new InvalidOperationException("The box's edges and faces were read wrongly.");
        if((step&15)==0&&!box.GetSelfInterferenceReport().IsClear)throw new InvalidOperationException("The box was reported as interfering with itself.");
    }

    public void Dispose()=>box.Dispose();
}

/// <summary>A private box with its own edge-to-face map and self-interference analyzer, both made once. Every step takes the analyzer's check
/// results or the list of an edge's faces, and releases it. The wrapper returns each as a copy the caller owns: two taken at once are checked
/// at the start to be different native objects that are released here.</summary>
internal sealed class ListWork:IRaceWork
{
    private readonly TopoDS_Shape box;
    private readonly NCollection_IndexedDataMap_TopoDS_Shape_NCollection_List_TopoDS_Shape_TopTools_ShapeMapHasher faces=new();
    private readonly BOPAlgo_ArgumentAnalyzer analyzer=new();
    private readonly TopoDS_Shape[] edges;
    private readonly bool checkResults;

    public ListWork(bool checkResults)
    {
        this.checkResults=checkResults;
        using(var maker=new BRepPrimAPI_MakeBox(10,20,30))box=maker.Shape();
        TopExp.MapShapesAndUniqueAncestors(box,TopAbs_ShapeEnum.TopAbs_EDGE,TopAbs_ShapeEnum.TopAbs_FACE,faces,false);
        edges=Enumerable.Range(1,faces.Extent()).Select(faces.FindKey).ToArray();
        analyzer.SetShape1(box);analyzer.SetSelfInterMode(true);analyzer.Perform();
        using var first=faces.FindFromKey(edges[0]);using var second=faces.FindFromKey(edges[0]);
        using var checks=analyzer.GetCheckResult();using var again=analyzer.GetCheckResult();
        if(!Owned(first,second)||!Owned(checks,again))throw new InvalidOperationException("The wrapper returned a list its caller does not own.");
    }

    private static bool Owned(object first,object second)
    {
        var (a,ownsA)=Proxy(first);var (b,ownsB)=Proxy(second);
        return ownsA&&ownsB&&a!=0&&b!=0&&a!=b;
    }

    private static (nint Address,bool Owns) Proxy(object proxy)
    {
        const System.Reflection.BindingFlags Any=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public;
        var type=proxy.GetType();
        object handle=type.GetField("nativeHandle",Any)?.GetValue(proxy)??type.GetField("swigCPtr",Any)?.GetValue(proxy)??throw new MissingFieldException(type.FullName,"nativeHandle");
        bool owns=(bool)(type.GetField("swigCMemOwn",Any)?.GetValue(proxy)??throw new MissingFieldException(type.FullName,"swigCMemOwn"));
        return (((System.Runtime.InteropServices.HandleRef)handle).Handle,owns);
    }

    public void Step(int step)
    {
        if(checkResults)
        {
            using var checks=analyzer.GetCheckResult();
            if(checks.Size()!=0)throw new InvalidOperationException("The box was reported as interfering with itself.");
            return;
        }
        using var found=faces.FindFromKey(edges[step%edges.Length]);
        if(found.Size()!=2)throw new InvalidOperationException("A box edge does not have two faces.");
    }

    public void Dispose(){foreach(var edge in edges)edge.Dispose();analyzer.Dispose();faces.Dispose();box.Dispose();}
}

internal static class Winmm
{
    [System.Runtime.InteropServices.DllImport("winmm.dll")]
    internal static extern uint timeBeginPeriod(uint period);
}
