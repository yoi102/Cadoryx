using System.Text;
using System.Text.Json;
using Cadoryx.Db;
using Cadoryx.Editor.Analysis;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Cli;

public static partial class CadCommandLine
{
    /// <summary>study INPUT.cadoryx [--name NAME] [--output RESULT.csv|RESULT.vtk] [--converge] [--overwrite] [--memory]</summary>
    private static async Task<int> RunStudyAsync(string[] args,TextWriter output,TextWriter error,CancellationToken token)
    {
        string input,name="";string? file=null;bool converge=false,overwrite=false,memory=false;
        try
        {
            if(args.Length<2||!Path.GetExtension(args[1]).Equals(".cadoryx",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("study requires INPUT.cadoryx.");
            input=Path.GetFullPath(args[1]);var seen=new HashSet<string>(StringComparer.Ordinal);
            for(int i=2;i<args.Length;i++)
            {
                var key=args[i];if(!seen.Add(key))throw new ArgumentException("Duplicate option: "+key);
                string Value(){if(++i>=args.Length||args[i].StartsWith("--",StringComparison.Ordinal))throw new ArgumentException("Missing value for "+key);return args[i];}
                switch(key)
                {
                    case "--name":name=Value();break;
                    case "--output":file=Path.GetFullPath(Value());break;
                    case "--converge":converge=true;break;
                    case "--overwrite":overwrite=true;break;
                    case "--memory":memory=true;break;
                    default:throw new ArgumentException("Unsupported study option: "+key);
                }
            }
            if(file is not null&&Path.GetExtension(file).ToLowerInvariant() is not (".csv" or ".vtk"))throw new ArgumentException("Results are written as .csv or .vtk.");
        }
        catch(ArgumentException ex){await error.WriteLineAsync(ex.Message);return 2;}
        try
        {
            if(file is not null&&!overwrite&&File.Exists(file))throw new IOException("Output exists; use --overwrite to replace it.");
            using var disk=memory?null:new DiskAssetStore(Path.Combine(Path.GetTempPath(),"Cadoryx","CliAssets"));
            IAssetStore assets=(IAssetStore?)disk??new MemoryAssetStore();var kernel=CreateKernel();
            using var loaded=await new CadDocumentStorage(datumResolver:kernel).LoadAsync(input,assets,token);var document=loaded.Snapshot;
            if(name.Length==0)
            {
                await output.WriteLineAsync(JsonSerializer.Serialize(new{studies=document.StaticStudies.Values.OrderBy(s=>s.Name,StringComparer.Ordinal)
                    .Select(s=>new{s.Id,s.Name,body=s.Body.Value,s.MeshSizeMm,problems=s.Problems(document)})},Json));return 0;
            }
            var study=document.StaticStudies.Values.SingleOrDefault(s=>string.Equals(s.Name.Trim(),name.Trim(),StringComparison.OrdinalIgnoreCase))??throw new CadValidationException("The document has no static study with this name.");
            var convergence=converge?await StaticStudyRunner.ConvergeAsync(document,study,kernel,assets,null,token):null;
            var result=convergence?.Finest??await StaticStudyRunner.RunAsync(document,study,kernel,assets,null,token);
            if(file is not null)
                await AtomicOutput(file,overwrite,async path=>
                {
                    await using var writer=new StreamWriter(path,false,new UTF8Encoding(false));
                    if(Path.GetExtension(file).Equals(".vtk",StringComparison.OrdinalIgnoreCase))StaticStudyExport.WriteVtk(result,writer);else StaticStudyExport.WriteCsv(result,writer);
                },token);
            var s=result.Solution;
            await output.WriteLineAsync(JsonSerializer.Serialize(new{study=result.Name,label=result.Label,result.Warnings,mesh=result.Mesh.Report,
                maximumDisplacementMm=result.MaximumDisplacementMm,maximumVonMisesMPa=result.MaximumVonMisesMPa,maximumPointVonMisesMPa=s.MaximumPointVonMises,minimumSafetyFactor=result.MinimumSafetyFactor,
                appliedForceN=new[]{s.AppliedForce.X,s.AppliedForce.Y,s.AppliedForce.Z},reactionForceN=new[]{s.ReactionForce.X,s.ReactionForce.Y,s.ReactionForce.Z},s.ForceImbalance,s.MomentImbalance,
                strainEnergyNmm=s.StrainEnergyNmm,s.RelativeResidual,s.Iterations,
                convergence=convergence is null?null:new{convergence.Points,convergence.DisplacementChange,convergence.StressChange,convergence.EnergyChange,convergence.Notes},output=file},Json));
            return 0;
        }
        catch(OperationCanceledException){await error.WriteLineAsync("Cancelled.");return 130;}
        catch(Exception ex){await error.WriteLineAsync(ex.Message);return 1;}
    }
}
