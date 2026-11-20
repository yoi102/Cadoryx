using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cadoryx.Db.Assemblies;
using Cadoryx.Commands.Assemblies;

namespace Cadoryx.ViewModels;

public interface IMechanismEditorHost {Task ShowAsync(MechanismEditorViewModel editor);}
public sealed record MechanismOccurrenceChoice(OccurrencePath Path,string Label);

public sealed partial class MechanismJointViewModel:ObservableObject
{
    public Guid Id {get;init;}=Guid.NewGuid();
    public required OccurrencePath Path {get;init;}
    [ObservableProperty] private string name="Joint";
    [ObservableProperty] private MechanismJointKind kind;
    [ObservableProperty] private double originX,originY,originZ,axisX,axisY,axisZ=1;
    /// <summary>Degrees for revolute joints and millimetres for sliders.</summary>
    [ObservableProperty] private double min=-360,max=360;
    public string Label=>$"{Name} ({Kind})";
    partial void OnNameChanged(string value)=>OnPropertyChanged(nameof(Label));
    partial void OnKindChanged(MechanismJointKind value)=>OnPropertyChanged(nameof(Label));
    private double Scale=>Kind==MechanismJointKind.Revolute?Math.PI/180:1;
    public MechanismJoint Value
    {
        get
        {
            var axis=new Vector3d(AxisX,AxisY,AxisZ);
            if(axis.Length<1e-9)throw new CadValidationException(Strings.ResourceManager.GetString("MechanismAxisZero")??"A joint axis cannot be zero.");
            return new(Id,Name.Trim(),Kind,Path,new(OriginX,OriginY,OriginZ),axis.Normalized(),Min*Scale,Max*Scale);
        }
    }
    public static MechanismJointViewModel From(MechanismJoint joint)
    {
        double s=joint.Kind==MechanismJointKind.Revolute?180/Math.PI:1;
        return new(){Id=joint.Id,Path=joint.Path,Name=joint.Name,Kind=joint.Kind,OriginX=joint.Origin.X,OriginY=joint.Origin.Y,OriginZ=joint.Origin.Z,
            AxisX=joint.Axis.X,AxisY=joint.Axis.Y,AxisZ=joint.Axis.Z,Min=joint.Min*s,Max=joint.Max*s};
    }
}

public sealed partial class MechanismRelationViewModel:ObservableObject
{
    public Guid Id {get;init;}=Guid.NewGuid();
    [ObservableProperty] private string name="Relation";
    [ObservableProperty] private MechanismRelationKind kind;
    [ObservableProperty] private MechanismJointViewModel? driver,follower;
    [ObservableProperty] private double ratio=-1;
    /// <summary>Cam lift table: "angle:lift" pairs separated by semicolons, angles in degrees.</summary>
    [ObservableProperty] private string cam="0:0; 90:10; 180:10; 270:0";
    public MechanismRelation Value=>new(Id,Name.Trim(),Kind,Driver?.Id??Guid.Empty,Follower?.Id??Guid.Empty,Kind==MechanismRelationKind.Cam?1:Ratio,
        Kind==MechanismRelationKind.Cam?ParseCam(Cam):[]);
    public static ImmutableArray<CamPoint> ParseCam(string text)=>[..text.Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Select(pair=>
    {
        var parts=pair.Split(':',StringSplitOptions.TrimEntries);
        if(parts.Length!=2||!double.TryParse(parts[0],NumberStyles.Float,CultureInfo.InvariantCulture,out var a)||!double.TryParse(parts[1],NumberStyles.Float,CultureInfo.InvariantCulture,out var l))
            throw new CadValidationException(Strings.ResourceManager.GetString("MechanismCamError")??"Write the cam table as angle:lift pairs separated by semicolons.");
        return new CamPoint(a,l);
    })];
}

/// <summary>Joints, relations, motion study with collision detection, frame scrubbing and pose application.</summary>
public partial class MechanismEditorViewModel:ObservableObject,IAsyncDisposable
{
    private static string L(string key,string fallback)=>Strings.ResourceManager.GetString(key)??fallback;
    private readonly CadDocumentViewModel document;
    private readonly IGeometryKernel kernel;
    private CancellationTokenSource? cancellation;
    private bool disposed,loading;
    private MechanismStudy? study;
    public ObservableCollection<MechanismOccurrenceChoice> Occurrences {get;}=[];
    public ObservableCollection<MechanismJointViewModel> Joints {get;}=[];
    public ObservableCollection<MechanismRelationViewModel> Relations {get;}=[];
    public ObservableCollection<string> Collisions {get;}=[];
    public IReadOnlyList<ExtrusionChoice<MechanismJointKind>> JointKinds {get;}=
        [new(MechanismJointKind.Revolute,L("MechanismRevolute","Revolute")),new(MechanismJointKind.Slider,L("MechanismSlider","Slider"))];
    public IReadOnlyList<ExtrusionChoice<MechanismRelationKind>> RelationKinds {get;}=
        [new(MechanismRelationKind.Gear,L("MechanismGear","Gear")),new(MechanismRelationKind.RackPinion,L("MechanismRack","Rack and pinion")),new(MechanismRelationKind.Cam,L("MechanismCam","Cam"))];
    [ObservableProperty] private MechanismOccurrenceChoice? selectedOccurrence;
    [ObservableProperty] private MechanismJointViewModel? selectedJoint;
    [ObservableProperty] private MechanismRelationViewModel? selectedRelation;
    [ObservableProperty] private MechanismJointViewModel? studyDriver;
    [ObservableProperty] private double studyFrom,studyTo=360;
    [ObservableProperty] private int studySteps=36;
    [ObservableProperty] private bool checkCollisions=true;
    [ObservableProperty] private int frame;
    [ObservableProperty] private int frameCount;
    [ObservableProperty] private string status=L("MechanismHint","Add a joint to an instance, relate joints, then run a motion study.");
    [ObservableProperty] private bool isWorking;
    public event EventHandler? CloseRequested;
    public bool CanEdit=>!disposed&&!IsWorking&&!document.IsReadOnly;
    public bool HasStudy=>study is not null;

    public MechanismEditorViewModel(CadDocumentViewModel document,IGeometryKernel kernel)
    {
        this.document=document;this.kernel=kernel;loading=true;
        try{Reload();}
        finally{loading=false;}
        document.Session.Changed+=OnDocumentChanged;
    }
    private void Reload()
    {
        var snapshot=document.Session.Snapshot;
        Occurrences.Clear();
        foreach(var occurrence in snapshot.EnumerateOccurrences())
            Occurrences.Add(new(occurrence.Path,string.Join(" / ",occurrence.Path.Slots.Select((_,i)=>snapshot.EnumerateOccurrences()
                .First(o=>o.Path.Slots.Length==i+1&&o.Path.Slots.SequenceEqual(occurrence.Path.Slots.Take(i+1))).Name))));
        SelectedOccurrence=Occurrences.FirstOrDefault(o=>document.Selection.Occurrence is {} path&&o.Path.Equals(path))??Occurrences.FirstOrDefault();
        Joints.Clear();Relations.Clear();
        foreach(var joint in snapshot.Mechanisms.Joints)Joints.Add(MechanismJointViewModel.From(joint));
        foreach(var relation in snapshot.Mechanisms.Relations)
            Relations.Add(new(){Id=relation.Id,Name=relation.Name,Kind=relation.Kind,Ratio=relation.Ratio,
                Driver=Joints.FirstOrDefault(j=>j.Id==relation.Driver),Follower=Joints.FirstOrDefault(j=>j.Id==relation.Follower),
                Cam=relation.Cam.IsEmpty?"0:0; 90:10; 180:10; 270:0":string.Join("; ",relation.Cam.Select(p=>string.Create(CultureInfo.InvariantCulture,$"{p.AngleDegrees:0.###}:{p.Lift:0.###}")))});
        SelectedJoint=Joints.FirstOrDefault();SelectedRelation=Relations.FirstOrDefault();StudyDriver=DriverChoices().FirstOrDefault();
    }
    public IEnumerable<MechanismJointViewModel> DriverChoices()=>Joints.Where(j=>Relations.All(r=>r.Follower!=j));
    private void OnDocumentChanged(object? sender,DocumentChangeSet e){if(!IsWorking)ClearStudy();}
    private void ClearStudy(){study=null;Collisions.Clear();FrameCount=0;Frame=0;document.SetSketchPreview(null);OnPropertyChanged(nameof(HasStudy));}

    public MechanismBook Book()=>new([..Joints.Select(j=>j.Value)],[..Relations.Select(r=>r.Value)]);

    [RelayCommand] private void AddJoint()
    {
        if(SelectedOccurrence is not {} occurrence){Status=L("MechanismPickInstance","Choose an instance first.");return;}
        if(Joints.Any(j=>j.Path.Equals(occurrence.Path))){Status=L("MechanismOneJoint","This instance already has a joint.");return;}
        var world=document.Session.Snapshot.EnumerateOccurrences().Single(o=>o.Path.Equals(occurrence.Path)).WorldTransform.Translation;
        var joint=new MechanismJointViewModel{Path=occurrence.Path,Name=occurrence.Label,OriginX=world.X,OriginY=world.Y,OriginZ=world.Z};
        Joints.Add(joint);SelectedJoint=joint;StudyDriver??=joint;ClearStudy();
    }
    [RelayCommand] private void RemoveJoint()
    {
        if(SelectedJoint is not {} joint)return;
        foreach(var relation in Relations.Where(r=>r.Driver==joint||r.Follower==joint).ToArray())Relations.Remove(relation);
        Joints.Remove(joint);SelectedJoint=Joints.FirstOrDefault();if(StudyDriver==joint)StudyDriver=DriverChoices().FirstOrDefault();ClearStudy();
    }
    [RelayCommand] private void AddRelation()
    {
        if(Joints.Count<2){Status=L("MechanismTwoJoints","A relation needs two joints.");return;}
        var relation=new MechanismRelationViewModel{Driver=Joints[0],Follower=Joints[1]};Relations.Add(relation);SelectedRelation=relation;ClearStudy();
    }
    [RelayCommand] private void RemoveRelation()
    {if(SelectedRelation is {} relation){Relations.Remove(relation);SelectedRelation=Relations.FirstOrDefault();ClearStudy();}}

    [RelayCommand] private async Task SaveAsync()
    {
        if(!CanEdit)return;IsWorking=true;
        try{await document.Session.ExecuteAsync(new SetMechanismsCommand(Book(),L("Mechanism","Mechanism")));Status=L("MechanismSaved","Mechanism saved.");}
        catch(Exception e){Status=string.Format(Strings.ParameterError,e.Message);}
        finally{IsWorking=false;}
    }

    [RelayCommand] private async Task RunStudyAsync()
    {
        if(!CanEdit||StudyDriver is not {} driver)return;
        IsWorking=true;ClearStudy();var cancel=new CancellationTokenSource();cancellation=cancel;
        try
        {
            var book=Book();var snapshot=document.Session.Snapshot with{Mechanisms=book};book.Validate(snapshot);
            double scale=driver.Kind==MechanismJointKind.Revolute?Math.PI/180:1;
            if(CheckCollisions&&kernel is not IGeometryReviewKernel)throw new NotSupportedException("The kernel cannot check interference.");
            var result=await MechanismSimulation.RunAsync(snapshot,(kernel as IGeometryReviewKernel)!,document.Session.Assets,driver.Id,StudyFrom*scale,StudyTo*scale,StudySteps,CheckCollisions,cancel.Token);
            if(disposed||cancel.IsCancellationRequested)return;
            study=result;OnPropertyChanged(nameof(HasStudy));FrameCount=result.Frames.Length-1;
            foreach(var collision in result.Collisions)
                Collisions.Add(string.Format(CultureInfo.CurrentCulture,L("MechanismCollisionRow","Frame {0} ({1:0.###}): {2} × {3}, overlap {4:0.###} mm³"),
                    collision.Frame,collision.DriverValue/scale,Name(snapshot,collision.Finding.First.Path),Name(snapshot,collision.Finding.Second.Path),collision.Finding.OverlapVolumeMm3));
            Status=result.First is {} first?string.Format(CultureInfo.CurrentCulture,L("MechanismFirstCollision","First collision at frame {0} ({1:0.###})."),first.Frame,first.DriverValue/scale):
                CheckCollisions?L("MechanismNoCollision","No collision in the swept range."):L("MechanismStudyReady","Motion study ready.");
            Frame=result.First?.Frame??0;ShowFrame();
        }
        catch(OperationCanceledException){}
        catch(Exception e){Status=string.Format(Strings.ParameterError,e.Message);}
        finally{IsWorking=false;cancel.Dispose();if(ReferenceEquals(cancellation,cancel))cancellation=null;}
    }
    private static string Name(DocumentSnapshot snapshot,OccurrencePath path)=>snapshot.EnumerateOccurrences().FirstOrDefault(o=>o.Path.Equals(path))?.Name??"?";
    partial void OnFrameChanged(int value){if(!loading)ShowFrame();}
    private void ShowFrame()
    {
        if(study is null||Frame<0||Frame>=study.Frames.Length)return;
        try
        {
            var snapshot=document.Session.Snapshot;var book=Book();
            document.SetSketchPreview(book.Posed(snapshot with{Mechanisms=book},study.Frames[Frame].Values).WithNewState());
        }
        catch(Exception e){Status=string.Format(Strings.ParameterError,e.Message);}
    }
    [RelayCommand] private async Task ApplyFrameAsync()
    {
        if(!CanEdit||study is null||StudyDriver is not {} driver)return;IsWorking=true;
        try
        {
            await document.Session.ExecuteAsync(new SetMechanismsCommand(Book(),L("Mechanism","Mechanism")));
            await document.Session.ExecuteAsync(new ApplyMechanismPoseCommand(new Dictionary<Guid,double>{[driver.Id]=study.Frames[Frame].DriverValue},L("MechanismApplyPose","Apply mechanism pose")));
            Reload();ClearStudy();Status=L("MechanismPoseApplied","The pose became the new home position.");
        }
        catch(Exception e){Status=string.Format(Strings.ParameterError,e.Message);}
        finally{IsWorking=false;}
    }
    [RelayCommand] private void Close(){cancellation?.Cancel();CloseRequested?.Invoke(this,EventArgs.Empty);}
    public ValueTask DisposeAsync()
    {
        if(disposed)return ValueTask.CompletedTask;
        disposed=true;cancellation?.Cancel();document.Session.Changed-=OnDocumentChanged;document.SetSketchPreview(null);return ValueTask.CompletedTask;
    }
}
