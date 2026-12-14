using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using Cadoryx.Commands;
using Cadoryx.Commands.Analysis;
using Cadoryx.Db;
using Cadoryx.Db.Analysis;
using Cadoryx.Db.History;
using Cadoryx.Editor.Analysis;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Analysis;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

public interface IStaticStudyHost {Task ShowAsync(StaticStudyViewModel study);string? ChooseResultFile(string name);}
public sealed record StaticStudyChoice(Guid Id,string Name);
public sealed record StaticStudyBodyChoice(BodyId Body,string Label);
public sealed record StaticStudyValue(string Name,string Value);
public sealed record StaticConvergenceRow(string Size,int Elements,string Displacement,string Stress,string Energy,string VolumeError);
public enum StaticStudyPlotKind { VonMises, Displacement, SafetyFactor }
/// <summary>3D visual glyph on the FEA plot: green pin for a fixture, red-orange arrow for a load.</summary>
public sealed record StaticStudyGlyph(Vector3d Origin,Vector3d Direction,bool IsFixture);

/// <summary>A face of the body that can be chosen for fixtures and loads.</summary>
public sealed partial class StaticStudyFaceViewModel(AnalysisFace face):ObservableObject
{
    public AnalysisFace Face=>face;
    public string Label=>string.Create(CultureInfo.CurrentCulture,$"#{face.Index}  {SurfaceName(face.SurfaceKind)}  {face.AreaMm2:0.###} mm²");
    /// <summary>The kind of surface (an OCCT name such as Plane or BSplineSurface) in the language of the window.</summary>
    public static string SurfaceName(string kind)=>Strings.ResourceManager.GetString("StaticStudySurface"+kind,Strings.Culture)??kind;
    [ObservableProperty] private bool isSelected;
}
public sealed partial class StaticFixtureViewModel(Guid id,ImmutableArray<ExactTopologySelection> faces):ObservableObject
{
    public Guid Id=>id;
    public ImmutableArray<ExactTopologySelection> Faces {get;private set;}=faces;
    public string FaceLabel=>string.Join(", ",Faces.Select(f=>"#"+f.FullTopologyIndex));
    [ObservableProperty] private bool x=true,y=true,z=true;
    public void Replace(ImmutableArray<ExactTopologySelection> value){Faces=value;OnPropertyChanged(nameof(FaceLabel));}
    public StudyFixture Value=>new(Id,Faces,X,Y,Z);
}
public sealed partial class StaticLoadViewModel(Guid id,ImmutableArray<ExactTopologySelection> faces):ObservableObject
{
    public Guid Id=>id;
    public ImmutableArray<ExactTopologySelection> Faces {get;private set;}=faces;
    public string FaceLabel=>Kind==StudyLoadKind.Gravity?"—":string.Join(", ",Faces.Select(f=>"#"+f.FullTopologyIndex));
    [ObservableProperty] private StudyLoadKind kind;
    /// <summary>N for a force, m/s² for gravity.</summary>
    [ObservableProperty] private double vectorX,vectorY,vectorZ;
    [ObservableProperty] private double pressure;
    /// <summary>Force and gravity take the vector, a pressure only its value; the cells of the other cannot be edited.</summary>
    public bool HasVector=>Kind!=StudyLoadKind.Pressure;
    public bool HasPressure=>Kind==StudyLoadKind.Pressure;
    partial void OnKindChanged(StudyLoadKind value){OnPropertyChanged(nameof(FaceLabel));OnPropertyChanged(nameof(HasVector));OnPropertyChanged(nameof(HasPressure));}
    public void Replace(ImmutableArray<ExactTopologySelection> value){Faces=value;OnPropertyChanged(nameof(FaceLabel));}
    public StudyLoad Value=>Kind switch
    {
        StudyLoadKind.Pressure=>new(Id,Kind,Faces,Vector3d.Zero,Pressure),
        StudyLoadKind.Gravity=>new(Id,Kind,[],new(VectorX,VectorY,VectorZ)),
        _=>new(Id,Kind,Faces,new(VectorX,VectorY,VectorZ))
    };
}
/// <summary>What the window draws: plain triangles, the face each belongs to and, for a result, a value per point (plus optional original mesh node ids for probing).</summary>
public sealed record StaticStudyPlot(Vector3d[] Points,int[] Triangles,int[] TriangleFaces,double[]? Values,double Minimum,double Maximum,string Unit,int[]? MeshNodes=null,
    bool LowIsCritical=false)
{
    /// <summary>
    /// Where <paramref name="value"/> lies on the colour scale, from 0 at its blue (harmless) end to 1 at its red (critical) end, the same
    /// in both interfaces and on the legend. Stress and displacement are critical when high, a safety factor when low (<see cref="LowIsCritical"/>;
    /// 2026-12-14: the safety factor was coloured as a stress, so the weakest places were blue and the safe ones red).
    /// </summary>
    public double ScaleFraction(double value)
    {
        double range=Maximum-Minimum;
        double u=range>0&&double.IsFinite(value)?Math.Clamp((value-Minimum)/range,0,1):0;
        return LowIsCritical&&range>0?1-u:u;
    }
    /// <summary>The value at the blue (harmless) end of the scale, drawn at its left.</summary>
    public double HarmlessEnd=>LowIsCritical?Maximum:Minimum;
    /// <summary>The value at the red (critical) end of the scale, drawn at its right.</summary>
    public double CriticalEnd=>LowIsCritical?Minimum:Maximum;
}

/// <summary>Defines, runs and shows linear static studies of the document. Results live in this session only.</summary>
public sealed partial class StaticStudyViewModel:ObservableObject,IAsyncDisposable,IUnsavedChangesEditor
{
    private static string L(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
    private static readonly StaticStudyCache Cache=new();
    private readonly CadDocumentViewModel document;
    private readonly IGeometryKernel kernel;
    private readonly Func<string,string?>? chooseFile;
    private readonly IDialogService? dialogs;
    private CancellationTokenSource? cancellation;
    private bool disposed,loading;
    private Guid id=Guid.NewGuid();
    private BodyId? facesBody;
    private GeometryRevisionId facesRevision;

    public ObservableCollection<StaticStudyChoice> Studies {get;}=[];
    public ObservableCollection<StaticStudyBodyChoice> Bodies {get;}=[];
    public ObservableCollection<StaticStudyFaceViewModel> Faces {get;}=[];
    public ObservableCollection<StaticFixtureViewModel> Fixtures {get;}=[];
    public ObservableCollection<StaticLoadViewModel> Loads {get;}=[];
    public ObservableCollection<string> Problems {get;}=[];
    public ObservableCollection<StaticStudyValue> Values {get;}=[];
    public ObservableCollection<StaticConvergenceRow> Convergence {get;}=[];
    public IReadOnlyList<ExtrusionChoice<StudyLoadKind>> LoadKinds {get;}=
        [new(StudyLoadKind.Force,L("StaticStudyForce","Force")),new(StudyLoadKind.Pressure,L("StaticStudyPressure","Pressure")),new(StudyLoadKind.Gravity,L("StaticStudyGravity","Gravity"))];
    public IReadOnlyList<ExtrusionChoice<StaticStudyPlotKind>> PlotKinds {get;}=
        [new(StaticStudyPlotKind.VonMises,L("StaticStudyVonMises","Von Mises stress")),new(StaticStudyPlotKind.Displacement,L("StaticStudyDisplacement","Displacement")),
        new(StaticStudyPlotKind.SafetyFactor,L("StaticStudySafetyFactor","Safety factor"))];
    [ObservableProperty] private StaticStudyChoice? selectedStudy;
    [ObservableProperty] private StaticStudyBodyChoice? selectedBody;
    [ObservableProperty,NotifyCanExecuteChangedFor(nameof(ReselectFixtureCommand),nameof(RemoveFixtureCommand))] private StaticFixtureViewModel? selectedFixture;
    [ObservableProperty,NotifyCanExecuteChangedFor(nameof(ReselectLoadCommand),nameof(RemoveLoadCommand))] private StaticLoadViewModel? selectedLoad;
    [ObservableProperty] private string name="";
    [ObservableProperty] private double meshSize=5;
    [ObservableProperty] private StaticStudyPlotKind plotKind;
    /// <summary>How many times the displacement is drawn; zero draws the undeformed body.</summary>
    [ObservableProperty] private double deformation;
    [ObservableProperty] private bool isWorking;
    [ObservableProperty] private double progress;
    /// <summary>LegendMinimum and LegendMaximum are the values at the blue (left) and red (right) ends of the colour scale; see <see cref="StaticStudyPlot.ScaleFraction"/>.</summary>
    [ObservableProperty] private string resultLabel="",warnings="",legendMinimum="",legendMaximum="",probeReadout="";
    [ObservableProperty] private string status=L("StaticStudyHint","Choose faces, then add fixtures and loads.");
    public StaticStudyResult? Result {get;private set;}
    public StaticStudyPlot? Plot {get;private set;}
    public ImmutableArray<StaticStudyGlyph> Glyphs {get;private set;}=[];
    public bool CanEdit=>!disposed&&!IsWorking&&!document.IsReadOnly;
    public bool HasResult=>Result is not null;
    public event EventHandler? CloseRequested;
    public event EventHandler? PlotChanged;

    public StaticStudyViewModel(CadDocumentViewModel document,IGeometryKernel kernel,Func<string,string?>? chooseFile=null,IDialogService? dialogs=null)
    {
        this.document=document;this.kernel=kernel;this.chooseFile=chooseFile;this.dialogs=dialogs;
        Reload(null);document.Session.Changed+=OnDocumentChanged;
    }
    public string DialogIdentifier {get;set;}=ViewServiceIdentifiers.RootDialogHost;
    /// <summary>
    /// Whether the study differs from the one stored under its identity; a study that was never saved is worth keeping once it has a fixture or a load.
    /// </summary>
    public bool HasUnsavedChanges
    {
        get
        {
            if(disposed)return false;
            if(!Snapshot.StaticStudies.TryGetValue(id,out var stored))return Fixtures.Count>0||Loads.Count>0;
            try{return !Build().Equals(stored);}catch(CadValidationException){return true;}
        }
    }
    public bool NeedsCloseQuestion=>dialogs is not null&&HasUnsavedChanges;
    public Task<bool> ConfirmCloseAsync()=>!NeedsCloseQuestion?Task.FromResult(true):EditorQuestions.ConfirmCloseAsync(dialogs,DialogIdentifier,Name.Trim() is {Length:>0} named?named:L("StaticStudy","Static study"),async()=>
    {
        if(!CanEdit)return false;
        await SaveAsync();return !HasUnsavedChanges;
    });
    private DocumentSnapshot Snapshot=>document.Session.Snapshot;
    /// <summary>Lists the faces of the chosen body; the window calls it when it opens.</summary>
    public Task InitializeAsync()=>LoadFacesAsync();

    private void Reload(Guid? select)
    {
        loading=true;
        try
        {
            var doc=Snapshot;
            Studies.Clear();foreach(var s in doc.StaticStudies.Values.OrderBy(s=>s.Name,StringComparer.CurrentCultureIgnoreCase))Studies.Add(new(s.Id,s.Name));
            Bodies.Clear();
            foreach(var b in doc.Bodies.Values.Where(b=>b.Geometry.Kind==BodyKind.Solid&&b.Producer is not null).OrderBy(b=>b.Name,StringComparer.CurrentCultureIgnoreCase))
                Bodies.Add(new(b.Id,doc.Definitions[b.PartId].Name+" / "+b.Name));
            SelectedStudy=Studies.FirstOrDefault(s=>s.Id==select)??Studies.FirstOrDefault();
            if(SelectedStudy is {} chosen)Show(doc.StaticStudies[chosen.Id]);else Blank();
        }
        finally{loading=false;}
        Refresh();
    }
    private void Show(StaticStudy study)
    {
        id=study.Id;Name=study.Name;MeshSize=study.MeshSizeMm;Fixtures.Clear();Loads.Clear();
        SelectedBody=Bodies.FirstOrDefault(b=>b.Body==study.Body)??new(study.Body,"?");
        foreach(var f in study.Fixtures)Fixtures.Add(new(f.Id,f.Faces){X=f.X,Y=f.Y,Z=f.Z});
        foreach(var l in study.Loads)Loads.Add(new(l.Id,l.Faces){Kind=l.Kind,VectorX=l.Vector.X,VectorY=l.Vector.Y,VectorZ=l.Vector.Z,Pressure=l.PressureMPa});
        Watch();
    }
    private void Blank()
    {
        id=Guid.NewGuid();int n=1;while(Snapshot.StaticStudies.Values.Any(s=>s.Name.Trim().Equals($"{L("StaticStudy","Static study")} {n}",StringComparison.OrdinalIgnoreCase)))n++;
        Name=$"{L("StaticStudy","Static study")} {n}";Fixtures.Clear();Loads.Clear();
        SelectedBody=Bodies.FirstOrDefault(b=>document.Selection.Items.Any(i=>i.BodyId==b.Body))??Bodies.FirstOrDefault();
        if(SelectedBody is {} body)MeshSize=SuggestedSize(Snapshot.Bodies[body.Body]);
    }
    /// <summary>A twentieth of the largest extent, rounded; a starting point, not a recommendation for the result.</summary>
    private static double SuggestedSize(CadBody body)
    {
        var e=body.Geometry.Bounds.Max-body.Geometry.Bounds.Min;double h=Math.Max(e.X,Math.Max(e.Y,e.Z))/20;
        if(!(h>1e-4))return 1;
        double unit=Math.Pow(10,Math.Floor(Math.Log10(h)));return Math.Round(h/unit*2)/2*unit;
    }
    private void Watch()
    {
        foreach(var f in Fixtures){f.PropertyChanged-=OnItemChanged;f.PropertyChanged+=OnItemChanged;}
        foreach(var l in Loads){l.PropertyChanged-=OnItemChanged;l.PropertyChanged+=OnItemChanged;}
    }
    private void OnItemChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e){if(!loading)Refresh();}
    partial void OnSelectedStudyChanged(StaticStudyChoice? value)
    {
        if(loading||value is null||!Snapshot.StaticStudies.TryGetValue(value.Id,out var study))return;
        loading=true;try{Show(study);}finally{loading=false;}
        Refresh();_=LoadFacesAsync();
    }
    partial void OnSelectedBodyChanged(StaticStudyBodyChoice? oldValue,StaticStudyBodyChoice? newValue)
    {
        if(loading)return;
        // Fixtures and loads hold faces of the body; another body takes them away, so that is asked first.
        if(Fixtures.Count+Loads.Count>0&&dialogs is not null){_=ConfirmBodyChangeAsync(oldValue,newValue);return;}
        UseBody(newValue);
    }
    private async Task ConfirmBodyChangeAsync(StaticStudyBodyChoice? previous,StaticStudyBodyChoice? next)
    {
        bool change=await EditorQuestions.ConfirmAsync(dialogs,DialogIdentifier,
            string.Format(Strings.Culture,Strings.StaticStudyBodyChangeConfirmFormat,Fixtures.Count,Loads.Count),Strings.StaticStudyChangeBody);
        if(disposed)return;
        if(!change){loading=true;try{SelectedBody=previous;}finally{loading=false;}return;}
        if(SelectedBody==next)UseBody(next);
    }
    private void UseBody(StaticStudyBodyChoice? value)
    {
        Fixtures.Clear();Loads.Clear();if(value is not null&&Snapshot.Bodies.TryGetValue(value.Body,out var body))MeshSize=SuggestedSize(body);
        Refresh();_=LoadFacesAsync();
    }
    partial void OnMeshSizeChanged(double value){if(!loading)Refresh();}
    partial void OnNameChanged(string value){if(!loading)Refresh();}
    partial void OnPlotKindChanged(StaticStudyPlotKind value)=>MakePlot();
    partial void OnDeformationChanged(double value)=>MakePlot();
    partial void OnIsWorkingChanged(bool value)=>Notify();
    private void Notify()
    {
        OnPropertyChanged(nameof(CanEdit));OnPropertyChanged(nameof(HasResult));
        foreach(var c in new IRelayCommand[]{NewStudyCommand,SaveCommand,DeleteCommand,AddFixtureCommand,AddLoadCommand,RemoveFixtureCommand,RemoveLoadCommand,ReselectFixtureCommand,ReselectLoadCommand,RunCommand,ConvergeCommand,CancelRunCommand,ExportCommand})c.NotifyCanExecuteChanged();
    }
    private void OnDocumentChanged(object? sender,DocumentChangeSet e)
    {
        if(disposed)return;
        if(SelectedStudy is {} s&&!Snapshot.StaticStudies.ContainsKey(s.Id)||Snapshot.StaticStudies.Values.Any(x=>Studies.All(c=>c!=new StaticStudyChoice(x.Id,x.Name)))||Studies.Any(c=>!Snapshot.StaticStudies.ContainsKey(c.Id)))Reload(id);
        else Refresh();
        _=LoadFacesAsync();
    }
    /// <summary>The study as it is edited now.</summary>
    public StaticStudy Build()=>new(id,Name.Trim(),SelectedBody?.Body??throw new CadValidationException(L("StaticStudyNoBody","Choose a solid body first.")),
        [..Fixtures.Select(f=>f.Value)],[..Loads.Select(l=>l.Value)],MeshSize);
    /// <summary>Lists what keeps the study from running and shows the result that still fits it, if there is one.</summary>
    private void Refresh()
    {
        Problems.Clear();StaticStudyResult? fit=null;
        try
        {
            var study=Build();
            foreach(var p in study.ProblemMessages(Snapshot))Problems.Add(CadMessageText.Of(p));
            study.Validate(Snapshot.Id);
            if(Problems.Count==0)fit=Cache.Find(Snapshot,study);
        }
        catch(CadValidationException e){Problems.Add(CadMessageText.Of(e));}
        if(!ReferenceEquals(fit,Result)){Result=fit;Convergence.Clear();}
        ShowResult();Notify();
    }
    private void ShowResult()
    {
        Values.Clear();ResultLabel=Result?.Label??"";Warnings=Result is null?"":string.Join(Environment.NewLine,Result.Warnings);
        if(Result is {} r)
        {
            string N(double v)=>v.ToString("G6",CultureInfo.CurrentCulture);string V(Vector3d v)=>$"({N(v.X)}, {N(v.Y)}, {N(v.Z)})";var s=r.Solution;
            var far=r.Mesh.Nodes[r.MaximumDisplacementNode];var peak=r.Mesh.Nodes[r.MaximumStressNode];
            Values.Add(new(L("StaticStudyMaxDisplacement","Largest displacement"),$"{N(r.MaximumDisplacementMm)} mm @ {V(far)}"));
            Values.Add(new(L("StaticStudyMaxStress","Largest von Mises stress (nodes)"),$"{N(r.MaximumVonMisesMPa)} MPa @ {V(peak)}"));
            Values.Add(new(L("StaticStudyMaxPointStress","Largest von Mises stress (inside elements)"),$"{N(s.MaximumPointVonMises)} MPa"));
            Values.Add(new(L("StaticStudySafety","Smallest safety factor against yield"),$"{N(r.MinimumSafetyFactor)} ({N(r.YieldStrengthMPa)} MPa)"));
            Values.Add(new(L("StaticStudyApplied","Applied force"),V(s.AppliedForce)+" N"));
            Values.Add(new(L("StaticStudyReaction","Reaction force"),V(s.ReactionForce)+" N"));
            Values.Add(new(L("StaticStudyBalance","Imbalance of force and moment"),$"{s.ForceImbalance:E1}, {s.MomentImbalance:E1}"));
            Values.Add(new(L("StaticStudyEnergy","Strain energy"),$"{N(s.StrainEnergyNmm)} N·mm"));
            Values.Add(new(L("StaticStudyMaterial","Material"),$"{r.MaterialName}: E={N(r.Material.YoungsModulusMPa)} MPa, ν={N(r.Material.PoissonRatio)}, ρ={N(r.Material.DensityKgPerMm3*1e9)} kg/m³"));
        }
        MakePlot();OnPropertyChanged(nameof(HasResult));
    }
    private void MakePlot()
    {
        ProbeReadout="";
        if(Result is {} r)
        {
            var m=r.Mesh;var kind=PlotKind;
            var used=new Dictionary<int,int>();var points=new List<Vector3d>();var values=new List<double>();var meshNodes=new List<int>();var triangles=new int[12*m.TriangleCount];var faces=new int[4*m.TriangleCount];
            int Vertex(int node)
            {
                if(used.TryGetValue(node,out int k))return k;
                k=points.Count;used.Add(node,k);points.Add(m.Nodes[node]+r.Displacement(node)*(double.IsFinite(Deformation)?Deformation:0));meshNodes.Add(node);
                double val=kind switch
                {
                    StaticStudyPlotKind.VonMises=>r.Solution.NodalVonMises[node],
                    StaticStudyPlotKind.SafetyFactor=>r.Solution.NodalVonMises[node]>1e-9?Math.Min(15.0,r.YieldStrengthMPa/r.Solution.NodalVonMises[node]):15.0,
                    _=>r.Displacement(node).Length
                };
                values.Add(val);return k;
            }
            ReadOnlySpan<int> split=[0,3,5,3,1,4,5,4,2,3,4,5];
            for(int t=0;t<m.TriangleCount;t++)
            {
                for(int k=0;k<12;k++)triangles[12*t+k]=Vertex(m.Triangles[6*t+split[k]]);
                for(int k=0;k<4;k++)faces[4*t+k]=m.TriangleFaces[t];
            }
            double low=values.Count==0?0:values.Min(),high=values.Count==0?0:values.Max();
            // A safety factor has no unit; low is where the part is weakest, so it is the red end of the scale.
            string unit=kind switch{StaticStudyPlotKind.VonMises=>"MPa",StaticStudyPlotKind.SafetyFactor=>"",_=>"mm"};
            Plot=new([..points],triangles,faces,[..values],low,high,unit,[..meshNodes],LowIsCritical:kind==StaticStudyPlotKind.SafetyFactor);
        }
        else if(Faces.Count>0)
        {
            var points=Faces.SelectMany(f=>f.Face.Triangles).ToArray();var faces=Faces.SelectMany(f=>Enumerable.Repeat(f.Face.Index,f.Face.Triangles.Length/3)).ToArray();
            Plot=new(points,[..Enumerable.Range(0,points.Length)],faces,null,0,0,"");
        }
        else Plot=null;
        Glyphs=BuildGlyphs();
        // The legend's ends are the scale's: blue at the left, red at the right (for a safety factor the largest value is at the left).
        LegendMinimum=Plot?.Values is null?"":LegendText(Plot.HarmlessEnd,Plot.Unit);LegendMaximum=Plot?.Values is null?"":LegendText(Plot.CriticalEnd,Plot.Unit);
        PlotChanged?.Invoke(this,EventArgs.Empty);
    }
    private static string LegendText(double value,string unit)=>unit.Length==0?value.ToString("G4",CultureInfo.CurrentCulture):$"{value.ToString("G4",CultureInfo.CurrentCulture)} {unit}";
    private ImmutableArray<StaticStudyGlyph> BuildGlyphs()
    {
        if(Faces.Count==0)return [];
        var byIndex=Faces.ToDictionary(f=>f.Face.Index,f=>f.Face);
        static (Vector3d Center,Vector3d Normal)? FaceFrame(AnalysisFace face)
        {
            if(face.Triangles.IsDefaultOrEmpty)return null;
            var sum=Vector3d.Zero;
            foreach(var p in face.Triangles)sum+=p;
            var center=sum*(1.0/face.Triangles.Length);
            var normal=face.Normal is {} n&&n.Length>1e-9?n.Normalized():new Vector3d(0,0,1);
            return (center,normal);
        }
        var list=ImmutableArray.CreateBuilder<StaticStudyGlyph>();
        foreach(var fixture in Fixtures)
            foreach(var sel in fixture.Faces)
                if(byIndex.TryGetValue(sel.FullTopologyIndex,out var face)&&FaceFrame(face) is {} frame)
                    list.Add(new(frame.Center,frame.Normal,IsFixture:true));
        foreach(var load in Loads)
        {
            if(load.Kind==StudyLoadKind.Gravity)continue;
            var forceVec=new Vector3d(load.VectorX,load.VectorY,load.VectorZ);
            foreach(var sel in load.Faces)
                if(byIndex.TryGetValue(sel.FullTopologyIndex,out var face)&&FaceFrame(face) is {} frame)
                {
                    var dir=load.Kind==StudyLoadKind.Pressure
                        ?(load.Pressure>=0?frame.Normal*-1:frame.Normal)
                        :(forceVec.Length>1e-9?forceVec.Normalized():frame.Normal*-1);
                    list.Add(new(frame.Center,dir,IsFixture:false));
                }
        }
        return list.ToImmutable();
    }
    /// <summary>Probes the nearest solved mesh node to <paramref name="world"/> and updates <see cref="ProbeReadout"/>.</summary>
    public void ProbePoint(Vector3d world)
    {
        if(Result is not {} r||Plot is not {Points.Length:>0,MeshNodes:{} nodes})return;
        int best=0;double bestD2=double.PositiveInfinity;
        var pts=Plot.Points;
        for(int i=0;i<pts.Length;i++)
        {
            var d=pts[i]-world;double d2=d.X*d.X+d.Y*d.Y+d.Z*d.Z;
            if(d2<bestD2){bestD2=d2;best=i;}
        }
        int node=nodes[best];
        double vm=r.Solution.NodalVonMises[node];
        double disp=r.Displacement(node).Length;
        string sfText=vm>1e-9?(r.YieldStrengthMPa/vm).ToString("G4",CultureInfo.CurrentCulture):"∞";
        ProbeReadout=string.Format(CultureInfo.CurrentCulture,L("StaticStudyProbeFormat","Node {0}: σ = {1:G5} MPa, u = {2:G5} mm, safety factor {3}"),node,vm,disp,sfText);
    }

    // ---- faces

    public async Task LoadFacesAsync()
    {
        if(disposed)return;
        var chosen=SelectedBody;
        if(chosen is null||!Snapshot.Bodies.TryGetValue(chosen.Body,out var body)||kernel is not IAnalysisGeometryKernel geometry){ClearFaces();return;}
        if(facesBody==chosen.Body&&facesRevision==body.Geometry.Revision)return;
        try
        {
            var list=await geometry.ListAnalysisFacesAsync(Snapshot,chosen.Body,document.Session.Assets);
            if(disposed||SelectedBody!=chosen||!Snapshot.Bodies.TryGetValue(chosen.Body,out var now)||now.Geometry.Revision!=body.Geometry.Revision)return;
            foreach(var f in Faces)f.PropertyChanged-=OnFaceChanged;
            Faces.Clear();foreach(var f in list){var row=new StaticStudyFaceViewModel(f);row.PropertyChanged+=OnFaceChanged;Faces.Add(row);}
            facesBody=chosen.Body;facesRevision=body.Geometry.Revision;MakePlot();
        }
        catch(Exception e) when(e is not OperationCanceledException){if(!disposed){ClearFaces();Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}}
    }
    private void ClearFaces(){foreach(var f in Faces)f.PropertyChanged-=OnFaceChanged;Faces.Clear();facesBody=null;MakePlot();}
    private void OnFaceChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e)=>PlotChanged?.Invoke(this,EventArgs.Empty);
    /// <summary>Chooses or releases a face of the picture.</summary>
    public void ToggleFace(int index){if(Faces.FirstOrDefault(f=>f.Face.Index==index) is {} face)face.IsSelected=!face.IsSelected;}
    /// <summary>
    /// A click on the picture: it chooses or releases the face there and, on a result, also reads the values at that point (2026-12-14:
    /// after solving a click only read values, so no face could be chosen to move a fixture or a load and solve again).
    /// </summary>
    public void Pick(int face,Vector3d world)
    {
        ToggleFace(face);
        if(HasResult)ProbePoint(world);
    }
    private ImmutableArray<ExactTopologySelection> Chosen()
    {
        var list=Faces.Where(f=>f.IsSelected).Select(f=>f.Face.Selection).ToImmutableArray();
        if(list.IsEmpty)throw new CadValidationException(L("StaticStudyNoFaces","Choose at least one face first."));
        foreach(var f in Faces)f.IsSelected=false;
        return list;
    }
    private void Try(Action action){try{action();Refresh();}catch(CadValidationException e){Status=CadMessageText.Of(e);}}

    [RelayCommand(CanExecute=nameof(CanEdit))] private void AddFixture()=>Try(()=>{var f=new StaticFixtureViewModel(Guid.NewGuid(),Chosen());Fixtures.Add(f);SelectedFixture=f;Watch();});
    private bool CanUseFixture=>CanEdit&&SelectedFixture is not null;
    private bool CanUseLoad=>CanEdit&&SelectedLoad is not null;
    [RelayCommand(CanExecute=nameof(CanUseFixture))] private void ReselectFixture()=>Try(()=>{if(SelectedFixture is {} f)f.Replace(Chosen());});
    [RelayCommand(CanExecute=nameof(CanUseFixture))] private void RemoveFixture(){if(SelectedFixture is {} f){Fixtures.Remove(f);SelectedFixture=Fixtures.FirstOrDefault();Refresh();}}
    [RelayCommand(CanExecute=nameof(CanEdit))] private void AddLoad(StudyLoadKind kind)=>Try(()=>
    {
        var l=new StaticLoadViewModel(Guid.NewGuid(),kind==StudyLoadKind.Gravity?[]:Chosen()){Kind=kind};
        if(kind==StudyLoadKind.Gravity)l.VectorZ=-9.80665;else if(kind==StudyLoadKind.Pressure)l.Pressure=1;else l.VectorZ=-100;
        Loads.Add(l);SelectedLoad=l;Watch();
    });
    [RelayCommand(CanExecute=nameof(CanUseLoad))] private void ReselectLoad()=>Try(()=>{if(SelectedLoad is {} l)l.Replace(Chosen());});
    [RelayCommand(CanExecute=nameof(CanUseLoad))] private void RemoveLoad(){if(SelectedLoad is {} l){Loads.Remove(l);SelectedLoad=Loads.FirstOrDefault();Refresh();}}

    // ---- study

    [RelayCommand(CanExecute=nameof(CanEdit))] private void NewStudy(){loading=true;try{SelectedStudy=null;Blank();}finally{loading=false;}Refresh();_=LoadFacesAsync();}
    [RelayCommand(CanExecute=nameof(CanEdit))] private async Task SaveAsync()
    {
        IsWorking=true;
        try
        {
            var study=Build();await document.Session.ExecuteAsync(new SetStaticStudyCommand(study.Id,study));
            Reload(study.Id);Status=L("StaticStudySaved","Study saved.");
        }
        catch(Exception e){Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
        finally{IsWorking=false;}
    }
    [RelayCommand(CanExecute=nameof(CanEdit))] private async Task DeleteAsync()
    {
        if(!Snapshot.StaticStudies.ContainsKey(id)){NewStudy();return;}
        IsWorking=true;
        try{await document.Session.ExecuteAsync(new SetStaticStudyCommand(id,null));Reload(null);Status=L("StaticStudyDeleted","Study deleted.");}
        catch(Exception e){Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
        finally{IsWorking=false;}
    }
    private sealed class Reporter(StaticStudyViewModel owner,SynchronizationContext? context):IProgress<double>
    {
        private int last=-1;
        // Reports that arrive after the run are late.
        private void Show(double value){if(owner.IsWorking)owner.Progress=value;}
        public void Report(double value)
        {
            int step=(int)(100*value);if(Interlocked.Exchange(ref last,step)==step)return;
            if(context is null)Show(value);else context.Post(_=>Show(value),null);
        }
    }
    private async Task Work(Func<StaticStudy,DocumentSnapshot,IProgress<double>,CancellationToken,Task> run)
    {
        IsWorking=true;Progress=0;var cancel=new CancellationTokenSource();cancellation=cancel;CancelRunCommand.NotifyCanExecuteChanged();
        try
        {
            var study=Build();using var capture=document.Session.Capture();var snapshot=capture.Snapshot;
            // The runner refuses with the same reasons in English; the window gives them in its own language.
            if(study.ProblemMessages(snapshot) is {Count:>0} problems)throw new CadValidationException(string.Join(Environment.NewLine,problems.Select(CadMessageText.Of)));
            Status=L("StaticStudyRunning","Meshing and solving…");
            await run(study,snapshot,new Reporter(this,SynchronizationContext.Current),cancel.Token);
        }
        catch(OperationCanceledException){if(!disposed)Status=L("StaticStudyCancelled","Cancelled.");}
        catch(Exception e){if(!disposed)Status=e is CadValidationException?CadMessageText.Of(e):string.Format(Strings.ParameterError,CadMessageText.Of(e));}
        finally{IsWorking=false;Progress=0;cancel.Dispose();if(ReferenceEquals(cancellation,cancel))cancellation=null;CancelRunCommand.NotifyCanExecuteChanged();}
    }
    [RelayCommand(CanExecute=nameof(CanEdit))] private Task RunAsync()=>Work(async(study,snapshot,report,token)=>
    {
        var result=await StaticStudyRunner.RunAsync(snapshot,study,kernel,document.Session.Assets,report,token);
        if(disposed||token.IsCancellationRequested)return;
        Cache.Store(snapshot.Id,result);Refresh();
        // The document may have changed meanwhile; then the result does not fit any more and is not shown.
        Status=HasResult?L("StaticStudyDone","The study is solved. The numbers are approximations."):L("StaticStudyOutdated","The document changed while the study ran; the result is not shown.");
    });
    [RelayCommand(CanExecute=nameof(CanEdit))] private Task ConvergeAsync()=>Work(async(study,snapshot,report,token)=>
    {
        var c=await StaticStudyRunner.ConvergeAsync(snapshot,study,kernel,document.Session.Assets,report,token);
        if(disposed||token.IsCancellationRequested)return;
        if(study.Fingerprint(Snapshot)!=study.Fingerprint(snapshot)||Build().Fingerprint(Snapshot)!=study.Fingerprint(Snapshot)){Status=L("StaticStudyOutdated","The document changed while the study ran; the result is not shown.");return;}
        Convergence.Clear();string N(double v)=>v.ToString("G5",CultureInfo.CurrentCulture);
        foreach(var p in c.Points)Convergence.Add(new(N(p.SizeMm),p.Elements,N(p.MaximumDisplacementMm),N(p.MaximumVonMisesMPa),N(p.StrainEnergyNmm),p.VolumeError.ToString("P3",CultureInfo.CurrentCulture)));
        Status=string.Format(CultureInfo.CurrentCulture,L("StaticStudyConverged","Change between the two finest meshes: displacement {0:P2}, stress {1:P2}, energy {2:P2}."),c.DisplacementChange,c.StressChange,c.EnergyChange)+
            (c.Notes.IsEmpty?"":Environment.NewLine+string.Join(Environment.NewLine,c.Notes));
    });
    private bool CanCancelRun=>IsWorking&&cancellation is not null;
    [RelayCommand(CanExecute=nameof(CanCancelRun))] private void CancelRun()=>cancellation?.Cancel();
    private bool CanExport=>!IsWorking&&Result is not null;
    [RelayCommand(CanExecute=nameof(CanExport))] private async Task ExportAsync()
    {
        if(Result is not {} result||chooseFile?.Invoke(result.Name) is not {Length:>0} path)return;
        IsWorking=true;
        try{await StaticStudyExport.WriteAsync(result,path);Status=string.Format(CultureInfo.CurrentCulture,L("StaticStudyExported","Written to {0}."),path);}
        catch(Exception e){Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
        finally{IsWorking=false;}
    }
    [RelayCommand] private void Close(){cancellation?.Cancel();CloseRequested?.Invoke(this,EventArgs.Empty);}
    public ValueTask DisposeAsync()
    {
        if(disposed)return ValueTask.CompletedTask;
        disposed=true;cancellation?.Cancel();document.Session.Changed-=OnDocumentChanged;foreach(var f in Faces)f.PropertyChanged-=OnFaceChanged;return ValueTask.CompletedTask;
    }
}
