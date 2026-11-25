using System.Text;
using System.Text.Json;
using Cadoryx.Editor.Cam;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Cli;

public static partial class CadCommandLine
{
    /// <summary>Generates and verifies every enabled operation of one machining setup again and writes the G-code program; nothing is stored in the document.</summary>
    private static async Task<int> RunCamAsync(string[] args,TextWriter output,TextWriter error,CancellationToken token)
    {
        string input,program;string? setupName=null;bool overwrite=false,memory=false;
        try
        {
            if(args.Length<2)throw new ArgumentException("cam-gcode requires an input document.");
            input=Path.GetFullPath(args[1]);string? path=null;var seen=new HashSet<string>(StringComparer.Ordinal);
            for(int i=2;i<args.Length;i++)
            {
                string key=args[i];if(!seen.Add(key))throw new ArgumentException("Duplicate option: "+key);
                string Value(){if(++i>=args.Length)throw new ArgumentException("Missing value for "+key);return args[i];}
                switch(key)
                {
                    case "--output":path=Path.GetFullPath(Value());break;
                    case "--setup":setupName=Value();break;
                    case "--overwrite":overwrite=true;break;
                    case "--memory":memory=true;break;
                    default:throw new ArgumentException("Unsupported option: "+key);
                }
            }
            program=path??throw new ArgumentException("cam-gcode requires --output PROGRAM.nc.");
            if(!Path.GetExtension(input).Equals(".cadoryx",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("cam-gcode requires a .cadoryx document.");
            if(Path.GetExtension(program).ToLowerInvariant() is not (".nc" or ".ngc" or ".tap" or ".gcode"))throw new ArgumentException("Output must be .nc, .ngc, .tap or .gcode.");
        }
        catch(ArgumentException ex){await error.WriteLineAsync(ex.Message);return 2;}
        try
        {
            token.ThrowIfCancellationRequested();
            using var disk=memory?null:new DiskAssetStore(Path.Combine(Path.GetTempPath(),"Cadoryx","CliAssets"));
            IAssetStore assets=(IAssetStore?)disk??new MemoryAssetStore();
            var kernel=CreateKernel();var storage=new CadDocumentStorage(datumResolver:kernel);
            using var loaded=await Load(input,assets,kernel,storage,token);
            var setups=loaded.Snapshot.Cam.Setups.Where(s=>setupName is null||s.Name==setupName).ToArray();
            if(setups.Length!=1)throw new InvalidOperationException(setups.Length==0?"The document has no such machining setup.":"The document has more than one machining setup; choose one with --setup NAME.");
            var made=await CamService.ProgramAsync(loaded.Snapshot,loaded.Snapshot.Cam,setups[0].Id,kernel,kernel,assets,token);
            await AtomicOutput(program,overwrite,p=>File.WriteAllTextAsync(p,made.GCode,Encoding.ASCII,token),token);
            await output.WriteLineAsync(JsonSerializer.Serialize(new{output=program,setup=setups[0].Name,
                operations=made.Results.Select(r=>new{r.Operation.Name,r.Tool.Number,cutLengthMm=r.Generated.CutLengthMm,seconds=r.Generated.Seconds,moves=r.Generated.Moves,r.Check.MeshTriangles,r.Check.MeshDeflectionMm}),
                messages=made.Messages,note="Checked: the tool against the finished part, rapid moves against the stock box. Not checked: machine limits, fixtures, holders, cutting data, any real machine."},Json));
            return 0;
        }
        catch(OperationCanceledException){await error.WriteLineAsync("Cancelled.");return 130;}
        catch(Exception ex){await error.WriteLineAsync(ex.Message);return 1;}
    }
}
