using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Cadoryx.Db;
using Cadoryx.Db.Analysis;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Analysis;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Editor.Analysis;

/// <summary>A numerical approximation of one study, with the measures of its mesh and of its equations.</summary>
public sealed record StaticStudyResult(Guid Study,string Name,string Fingerprint,string MaterialName,ElasticMaterial Material,double YieldStrengthMPa,
    AnalysisMesh Mesh,ElasticSolution Solution,int MaximumDisplacementNode,double MaximumDisplacementMm,int MaximumStressNode,double MaximumVonMisesMPa,ImmutableArray<string> Warnings)
{
    /// <summary>Yield strength over the largest stress found, at the nodes or inside the elements.</summary>
    public double MinimumSafetyFactor=>Math.Max(MaximumVonMisesMPa,Solution.MaximumPointVonMises) is >0 and var s?YieldStrengthMPa/s:double.PositiveInfinity;
    public Vector3d Displacement(int node)=>new(Solution.Displacements[3*node],Solution.Displacements[3*node+1],Solution.Displacements[3*node+2]);
    /// <summary>One line that goes wherever a number of this result goes.</summary>
    public string Label
    {
        get
        {
            var r=Mesh.Report;
            return string.Create(CultureInfo.InvariantCulture,$"Numerical approximation: mesh size {r.SizeMm:0.####} mm, {r.Elements} ten-node tetrahedra, {r.Nodes} nodes, volume error {r.VolumeError:P4}, area error {r.AreaError:P4}, smallest angle {r.MinimumDihedralDegrees:0.#}°, solver residual {Solution.RelativeResidual:E1}.");
        }
    }
}
/// <summary>The same study on one mesh size of a convergence run.</summary>
public sealed record StaticConvergencePoint(double WantedSizeMm,double SizeMm,int Elements,double VolumeError,double MaximumDisplacementMm,double MaximumVonMisesMPa,double StrainEnergyNmm,double SolverResidual);
/// <param name="DisplacementChange">Relative change between the two finest meshes; the same for the stress and the energy.</param>
public sealed record StaticConvergence(ImmutableArray<StaticConvergencePoint> Points,double DisplacementChange,double StressChange,double EnergyChange,ImmutableArray<string> Notes,StaticStudyResult Finest);

/// <summary>Runs studies of a document. Nothing of a result is stored in the document.</summary>
public static class StaticStudyRunner
{
    /// <summary>Refuses with every reason at once.</summary>
    public static void RequireRunnable(DocumentSnapshot document,StaticStudy study)
    {
        study.Validate(document.Id);var problems=study.ProblemMessages(document);
        if(problems.Count>0)throw Cadoryx.Commands.CommandMessages.Join(problems,Environment.NewLine).Failure();
    }
    public static Task<StaticStudyResult> RunAsync(DocumentSnapshot document,StaticStudy study,IGeometryKernel kernel,IAssetStore assets,IProgress<double>? progress=null,CancellationToken token=default)
        =>RunAsync(document,study,study.MeshSizeMm,kernel,assets,progress,token);
    private static async Task<StaticStudyResult> RunAsync(DocumentSnapshot document,StaticStudy study,double size,IGeometryKernel kernel,IAssetStore assets,IProgress<double>? progress,CancellationToken token)
    {
        RequireRunnable(document,study);
        if(kernel is not IAnalysisGeometryKernel geometry)throw new NotSupportedException("This kernel cannot mesh bodies for a static study.");
        var body=document.Bodies[study.Body];var material=document.Materials[body.MaterialId!.Value];var e=material.Engineering!;
        var elastic=new ElasticMaterial(e.YoungsModulusMPa!.Value,e.PoissonRatio!.Value,material.DensityKgPerMm3);elastic.Validate();
        IReadOnlySet<int> Faces(ImmutableArray<Db.History.ExactTopologySelection> faces)=>faces.Select(f=>f.FullTopologyIndex).ToHashSet();
        var mesh=await geometry.MeshAnalysisBodyAsync(body.Geometry,study.Faces.Distinct().ToArray(),new(size),assets,Part(progress,0,.4),token).ConfigureAwait(false);
        var solution=await Task.Run(()=>ElasticSolver.Solve(mesh,elastic,[..study.Fixtures.Select(f=>new ElasticFixture(Faces(f.Faces),f.X,f.Y,f.Z))],
            [..study.Loads.Select(l=>new ElasticLoad(l.Kind,Faces(l.Faces),l.Vector,l.PressureMPa))],null,Part(progress,.4,1),token),token).ConfigureAwait(false);
        int far=0,stressed=0;double largest=0;
        for(int i=0;i<mesh.Nodes.Length;i++)
        {
            double d=new Vector3d(solution.Displacements[3*i],solution.Displacements[3*i+1],solution.Displacements[3*i+2]).Length;
            if(d>largest){largest=d;far=i;}
            if(solution.NodalVonMises[i]>solution.NodalVonMises[stressed])stressed=i;
        }
        var warnings=ImmutableArray.CreateBuilder<string>();
        double span=(body.Geometry.Bounds.Max-body.Geometry.Bounds.Min).Length;
        if(largest>.05*span)warnings.Add($"The largest displacement is {largest/span:P1} of the size of the body: the small displacement assumption does not hold.");
        double top=Math.Max(solution.NodalVonMises[stressed],solution.MaximumPointVonMises);
        if(top>e.YieldStrengthMPa!.Value)warnings.Add("The stress exceeds the yield strength somewhere: the linear elastic result is not valid there.");
        if(solution.NodalVonMises[stressed]>0&&solution.MaximumPointVonMises>1.5*solution.NodalVonMises[stressed])
            warnings.Add("The stress differs strongly between neighbouring elements (sharp inner edges and held edges have no finite stress): refine the mesh or do not use the peak value.");
        if(mesh.Report.SizeMm<size*(1-1e-9))warnings.Add(string.Create(CultureInfo.InvariantCulture,$"The wanted mesh size cannot follow this body; the mesh size used is {mesh.Report.SizeMm:0.####} mm."));
        return new(study.Id,study.Name,study.Fingerprint(document),material.Name,elastic,e.YieldStrengthMPa.Value,mesh,solution,far,largest,stressed,solution.NodalVonMises[stressed],warnings.ToImmutable());
    }
    /// <summary>The study on three mesh sizes: 1.5 times the wanted one, the wanted one, and two thirds of it when that stays within the limits.</summary>
    public static async Task<StaticConvergence> ConvergeAsync(DocumentSnapshot document,StaticStudy study,IGeometryKernel kernel,IAssetStore assets,IProgress<double>? progress=null,CancellationToken token=default)
    {
        RequireRunnable(document,study);var points=ImmutableArray.CreateBuilder<StaticConvergencePoint>();var notes=ImmutableArray.CreateBuilder<string>();var noteMessages=new List<CadMessage>();StaticStudyResult? finest=null;
        var sizes=new[]{1.5*study.MeshSizeMm,study.MeshSizeMm,study.MeshSizeMm/1.5};
        for(int i=0;i<sizes.Length;i++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var result=await RunAsync(document,study,sizes[i],kernel,assets,Part(progress,i/3.0,(i+1)/3.0),token).ConfigureAwait(false);
                // A body that needed the same elements twice has nothing to compare.
                if(finest is not null&&result.Mesh.ElementCount<=finest.Mesh.ElementCount){notes.Add(string.Create(CultureInfo.InvariantCulture,$"Mesh size {sizes[i]:0.####} mm gives no more elements than the size before it and is left out."));noteMessages.Add(new("Commands.MeshSizeLeftOut",notes[^1],sizes[i]));continue;}
                points.Add(new(sizes[i],result.Mesh.Report.SizeMm,result.Mesh.ElementCount,result.Mesh.Report.VolumeError,result.MaximumDisplacementMm,result.MaximumVonMisesMPa,result.Solution.StrainEnergyNmm,result.Solution.RelativeResidual));
                finest=result;
            }
            catch(CadValidationException ex){notes.Add(string.Create(CultureInfo.InvariantCulture,$"Mesh size {sizes[i]:0.####} mm: {ex.Message}"));noteMessages.Add(new("Commands.MeshSizeReason",notes[^1],sizes[i],Cadoryx.Commands.CommandMessages.Reason(ex)));}
        }
        if(finest is null||points.Count<2)
        {
            var joined=Cadoryx.Commands.CommandMessages.Join([new("Commands.ConvergenceNeedsTwoMeshes","A convergence run needs two meshes."),..noteMessages],Environment.NewLine);
            throw new CadMessage(joined.Key,"A convergence run needs two meshes."+Environment.NewLine+string.Join(Environment.NewLine,notes),joined.Arguments).Failure();
        }
        var (a,b)=(points[^2],points[^1]);
        static double Change(double x,double y)=>y==0?0:Math.Abs(y-x)/Math.Abs(y);
        return new(points.ToImmutable(),Change(a.MaximumDisplacementMm,b.MaximumDisplacementMm),Change(a.MaximumVonMisesMPa,b.MaximumVonMisesMPa),Change(a.StrainEnergyNmm,b.StrainEnergyNmm),notes.ToImmutable(),finest);
    }
    private static IProgress<double>? Part(IProgress<double>? progress,double from,double to)=>progress is null?null:new Section(progress,from,to);
    private sealed class Section(IProgress<double> target,double from,double to):IProgress<double>{public void Report(double value)=>target.Report(from+(to-from)*Math.Clamp(value,0,1));}
}

/// <summary>Results of this session by study; a result is only given out while the study, the geometry and the material are the ones it was computed for.</summary>
public sealed class StaticStudyCache
{
    private readonly ConcurrentDictionary<(DocumentId,Guid),StaticStudyResult> results=new();
    public void Store(DocumentId document,StaticStudyResult result)=>results[(document,result.Study)]=result;
    public StaticStudyResult? Find(DocumentSnapshot document,StaticStudy study)=>
        results.TryGetValue((document.Id,study.Id),out var r)&&r.Fingerprint==study.Fingerprint(document)&&study.Problems(document).Count==0?r:null;
    public void Forget(DocumentId document){foreach(var key in results.Keys)if(key.Item1==document)results.TryRemove(key,out _);}
}

/// <summary>Writes results as text. Every file starts with the label of the result.</summary>
public static class StaticStudyExport
{
    private static string N(double v)=>v.ToString("R",CultureInfo.InvariantCulture);
    private static string Line(string text)=>text.ReplaceLineEndings(" ");
    public static void WriteCsv(StaticStudyResult result,TextWriter writer)
    {
        writer.WriteLine("# "+Line(result.Name));writer.WriteLine("# "+Line(result.Label));
        foreach(var w in result.Warnings)writer.WriteLine("# "+Line(w));
        var s=result.Solution;
        writer.WriteLine($"# maximum displacement {N(result.MaximumDisplacementMm)} mm; maximum von Mises (averaged at nodes) {N(result.MaximumVonMisesMPa)} MPa; maximum von Mises (element points) {N(s.MaximumPointVonMises)} MPa; minimum safety factor {N(result.MinimumSafetyFactor)}");
        writer.WriteLine($"# applied force {N(s.AppliedForce.X)} {N(s.AppliedForce.Y)} {N(s.AppliedForce.Z)} N; reaction {N(s.ReactionForce.X)} {N(s.ReactionForce.Y)} {N(s.ReactionForce.Z)} N; strain energy {N(s.StrainEnergyNmm)} N·mm");
        writer.WriteLine("node,x_mm,y_mm,z_mm,ux_mm,uy_mm,uz_mm,u_mm,sxx_MPa,syy_MPa,szz_MPa,sxy_MPa,syz_MPa,szx_MPa,von_mises_MPa");
        for(int i=0;i<result.Mesh.Nodes.Length;i++)
        {
            var p=result.Mesh.Nodes[i];var u=result.Displacement(i);
            writer.Write(i);foreach(double v in new[]{p.X,p.Y,p.Z,u.X,u.Y,u.Z,u.Length}){writer.Write(',');writer.Write(N(v));}
            for(int c=0;c<6;c++){writer.Write(',');writer.Write(N(s.NodalStress[6*i+c]));}
            writer.Write(',');writer.WriteLine(N(s.NodalVonMises[i]));
        }
        writer.WriteLine("element,sxx_MPa,syy_MPa,szz_MPa,sxy_MPa,syz_MPa,szx_MPa,von_mises_MPa");
        for(int e=0;e<result.Mesh.ElementCount;e++)
        {
            writer.Write(e);for(int c=0;c<6;c++){writer.Write(',');writer.Write(N(s.ElementStress[6*e+c]));}
            writer.Write(',');writer.WriteLine(N(s.ElementVonMises[e]));
        }
    }
    /// <summary>Legacy ASCII VTK with quadratic tetrahedra (cell type 24).</summary>
    public static void WriteVtk(StaticStudyResult result,TextWriter writer)
    {
        var m=result.Mesh;var s=result.Solution;int n=m.Nodes.Length,e=m.ElementCount;writer.NewLine="\n";
        writer.WriteLine("# vtk DataFile Version 3.0");
        var title=new string((Line(result.Name)+" - "+result.Label).Select(c=>c<128?c:'?').ToArray());writer.WriteLine(title.Length>250?title[..250]:title);
        writer.WriteLine("ASCII");writer.WriteLine("DATASET UNSTRUCTURED_GRID");writer.WriteLine($"POINTS {n} double");
        foreach(var p in m.Nodes)writer.WriteLine($"{N(p.X)} {N(p.Y)} {N(p.Z)}");
        writer.WriteLine($"CELLS {e} {11*e}");
        for(int k=0;k<e;k++){writer.Write("10");for(int j=0;j<10;j++){writer.Write(' ');writer.Write(m.Elements[10*k+j]);}writer.WriteLine();}
        writer.WriteLine($"CELL_TYPES {e}");for(int k=0;k<e;k++)writer.WriteLine("24");
        writer.WriteLine($"POINT_DATA {n}");writer.WriteLine("VECTORS displacement_mm double");
        for(int i=0;i<n;i++){var u=result.Displacement(i);writer.WriteLine($"{N(u.X)} {N(u.Y)} {N(u.Z)}");}
        writer.WriteLine("SCALARS von_mises_MPa double 1");writer.WriteLine("LOOKUP_TABLE default");for(int i=0;i<n;i++)writer.WriteLine(N(s.NodalVonMises[i]));
        writer.WriteLine("TENSORS stress_MPa double");
        for(int i=0;i<n;i++)
        {
            var t=s.NodalStress.AsSpan(6*i,6);
            writer.WriteLine($"{N(t[0])} {N(t[3])} {N(t[5])}");writer.WriteLine($"{N(t[3])} {N(t[1])} {N(t[4])}");writer.WriteLine($"{N(t[5])} {N(t[4])} {N(t[2])}");
        }
        writer.WriteLine($"CELL_DATA {e}");writer.WriteLine("SCALARS element_von_mises_MPa double 1");writer.WriteLine("LOOKUP_TABLE default");
        for(int k=0;k<e;k++)writer.WriteLine(N(s.ElementVonMises[k]));
    }
    public static async Task WriteAsync(StaticStudyResult result,string path,CancellationToken token=default)
    {
        bool vtk=Path.GetExtension(path).Equals(".vtk",StringComparison.OrdinalIgnoreCase);
        if(!vtk&&!Path.GetExtension(path).Equals(".csv",StringComparison.OrdinalIgnoreCase))throw CadMessage.Failure("Commands.ResultsWrittenCsvVtk","Results are written as .csv or .vtk.");
        string full=Path.GetFullPath(path),temp=full+".tmp";
        try
        {
            await Task.Run(()=>
            {
                using(var writer=new StreamWriter(temp,false,new UTF8Encoding(false)))
                    if(vtk)WriteVtk(result,writer);else WriteCsv(result,writer);
                token.ThrowIfCancellationRequested();File.Move(temp,full,true);
            },token).ConfigureAwait(false);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
