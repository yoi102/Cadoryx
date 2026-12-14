using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cadoryx.Db.Assemblies;
using Cadoryx.Commands.Assemblies;

namespace Cadoryx.ViewModels;

public interface IMechanismEditorHost {Task ShowAsync(MechanismEditorViewModel editor);}
public sealed record MechanismOccurrenceChoice(OccurrencePath Path,string Label);

public sealed partial class MechanismCoordinateViewModel(MechanismJointViewModel joint,Guid id,bool rotary):ObservableObject
{
    public MechanismJointViewModel Joint=>joint;
    public Guid Id=>id;
    public bool IsRotary=>rotary;
    /// <summary>Degrees for angles and millimetres for travels.</summary>
    [ObservableProperty] private double min=rotary?-360:-100,max=rotary?360:100;
    [ObservableProperty] private bool passive;
    public double Scale=>rotary?Math.PI/180:1;
    /// <summary>The unit of the limits and of a study range on this coordinate.</summary>
    public string Unit=>rotary?"°":"mm";
    public string Label=>joint.Coordinates.Count>1?$"{joint.Name} [{joint.Coordinates.IndexOf(this)+1}]":joint.Label;
    public MechanismCoordinate Value=>new(id,Min*Scale,Max*Scale,Passive);
    internal void Renamed()=>OnPropertyChanged(nameof(Label));
}

public sealed partial class MechanismJointViewModel:ObservableObject
{
    public Guid Id {get;init;}=Guid.NewGuid();
    public required OccurrencePath Path {get;init;}
    [ObservableProperty] private string name=Strings.MechanismJointName;
    [ObservableProperty] private MechanismJointKind kind;
    /// <summary>The instance the joint is carried by; none for the assembly itself.</summary>
    [ObservableProperty] private MechanismOccurrenceChoice? carrier;
    [ObservableProperty] private double originX,originY,originZ,axisX,axisY,axisZ=1,directionX=1,directionY,directionZ,pitch=1;
    public ObservableCollection<MechanismCoordinateViewModel> Coordinates {get;}=[];
    public MechanismJointViewModel()=>MatchCoordinates();
    public string Label=>$"{Name} ({MechanismEditorViewModel.KindLabel(Kind)})";
    public bool IsScrew=>Kind==MechanismJointKind.Screw;
    public bool HasDirection=>Kind is MechanismJointKind.Planar or MechanismJointKind.Ball;
    public event EventHandler? CoordinatesChanged;
    partial void OnNameChanged(string value)=>Relabel();
    partial void OnKindChanged(MechanismJointKind value){MatchCoordinates();OnPropertyChanged(nameof(IsScrew));OnPropertyChanged(nameof(HasDirection));Relabel();}
    private void Relabel(){OnPropertyChanged(nameof(Label));foreach(var c in Coordinates)c.Renamed();}
    private void MatchCoordinates()
    {
        var rotary=MechanismJoint.Rotary(Kind);bool changed=false;
        for(int i=0;i<rotary.Length;i++)
            if(i>=Coordinates.Count){Coordinates.Add(new(this,i==0?Id:Guid.NewGuid(),rotary[i]));changed=true;}
            else if(Coordinates[i].IsRotary!=rotary[i]||i==0&&Coordinates[0].Id!=Id){Coordinates[i]=new(this,i==0?Id:Guid.NewGuid(),rotary[i]);changed=true;}
        while(Coordinates.Count>rotary.Length){Coordinates.RemoveAt(Coordinates.Count-1);changed=true;}
        if(changed)CoordinatesChanged?.Invoke(this,EventArgs.Empty);
    }
    public MechanismJoint Value
    {
        get
        {
            var axis=new Vector3d(AxisX,AxisY,AxisZ);var direction=new Vector3d(DirectionX,DirectionY,DirectionZ);
            if(axis.Length<1e-9)throw new CadValidationException(Strings.ResourceManager.GetString("MechanismAxisZero",Strings.Culture)??"A joint axis cannot be zero.");
            axis=axis.Normalized();direction-=axis*direction.Dot(axis);
            if(HasDirection&&direction.Length<1e-9)throw new CadValidationException(Strings.ResourceManager.GetString("MechanismDirectionAlongAxis",Strings.Culture)??"The reference direction must not lie along the axis.");
            MatchCoordinates();var first=Coordinates[0].Value;
            return new(Id,Name.Trim(),Kind,Path,new(OriginX,OriginY,OriginZ),axis,first.Min,first.Max)
            {
                Base=Carrier is {Path:not null} c0?c0.Path:null,Passive=first.Passive,Pitch=IsScrew?Pitch:0,Direction=HasDirection?direction.Normalized():null,More=[..Coordinates.Skip(1).Select(c=>c.Value)]
            };
        }
    }
    public static MechanismJointViewModel From(MechanismJoint joint,MechanismOccurrenceChoice? carrier=null)
    {
        var result=new MechanismJointViewModel{Id=joint.Id,Path=joint.Path,Name=joint.Name,Kind=joint.Kind,Carrier=carrier,OriginX=joint.Origin.X,OriginY=joint.Origin.Y,OriginZ=joint.Origin.Z,
            AxisX=joint.Axis.X,AxisY=joint.Axis.Y,AxisZ=joint.Axis.Z,Pitch=joint.Pitch==0?1:joint.Pitch};
        if(joint.Direction is {} d){result.DirectionX=d.X;result.DirectionY=d.Y;result.DirectionZ=d.Z;}
        result.Coordinates.Clear();
        foreach(var (c,rotary) in joint.Coordinates.Zip(MechanismJoint.Rotary(joint.Kind)))
        {
            double s=rotary?180/Math.PI:1;result.Coordinates.Add(new(result,c.Id,rotary){Min=c.Min*s,Max=c.Max*s,Passive=c.Passive});
        }
        return result;
    }
}

public sealed partial class MechanismLoopViewModel:ObservableObject
{
    public Guid Id {get;init;}=Guid.NewGuid();
    [ObservableProperty] private string name=Strings.ResourceManager.GetString("MechanismLoopName",Strings.Culture)??"Loop";
    [ObservableProperty] private MechanismLoopKind kind;
    [ObservableProperty] private MechanismOccurrenceChoice? first,second;
    [ObservableProperty] private double originX,originY,originZ,axisX,axisY,axisZ=1;
    public MechanismLoop Value
    {
        get
        {
            var axis=new Vector3d(AxisX,AxisY,AxisZ);
            if(axis.Length<1e-9)throw new CadValidationException(Strings.ResourceManager.GetString("MechanismAxisZero",Strings.Culture)??"A joint axis cannot be zero.");
            return new(Id,Name.Trim(),Kind,First is {Path:not null} one?one.Path:throw new CadValidationException(Strings.ResourceManager.GetString("MechanismPickInstance",Strings.Culture)??"Choose an instance first."),
                Second is {Path:not null} two?two.Path:null,new(OriginX,OriginY,OriginZ),axis.Normalized());
        }
    }
}

public sealed partial class MechanismRelationViewModel:ObservableObject
{
    public Guid Id {get;init;}=Guid.NewGuid();
    [ObservableProperty] private string name=Strings.MechanismRelationName;
    [ObservableProperty] private MechanismRelationKind kind;
    [ObservableProperty] private MechanismCoordinateViewModel? driver,follower;
    [ObservableProperty] private double ratio=-1;
    /// <summary>Cam lift table: "angle:lift" pairs separated by semicolons, angles in degrees.</summary>
    [ObservableProperty] private string cam="0:0; 90:10; 180:10; 270:0";
    /// <summary>
    /// G8 of docs/CAD_WORKFLOW_COMPARISON.md (2026-12-09): the cam's lift table as rows (X the angle in degrees, Y the lift in millimetres),
    /// which write <see cref="Cam"/>; the text stays.
    /// </summary>
    public ObservableCollection<CoordinateRow> CamPoints {get;}=[];
    private CoordinateTable? camTable;
    internal CoordinateTable CamTable=>camTable??=new(CamPoints,
        text=>{try{return ParseCam(text).Select(p=>new CoordinateRow{X=p.AngleDegrees,Y=p.Lift}).ToArray();}catch(CadValidationException){return null;}},
        rows=>string.Join("; ",rows.Select(r=>string.Create(CultureInfo.InvariantCulture,$"{r.X:0.######}:{r.Y:0.######}"))),text=>Cam=text);
    public MechanismRelationViewModel()=>CamTable.Load(Cam);
    public bool IsCam=>Kind==MechanismRelationKind.Cam;
    partial void OnKindChanged(MechanismRelationKind value)=>OnPropertyChanged(nameof(IsCam));
    partial void OnCamChanged(string value)=>CamTable.Load(value);
    public MechanismRelation Value=>new(Id,Name.Trim(),Kind,Driver?.Id??Guid.Empty,Follower?.Id??Guid.Empty,Kind==MechanismRelationKind.Cam?1:Ratio,
        Kind==MechanismRelationKind.Cam?ParseCam(Cam):[]);
    public static ImmutableArray<CamPoint> ParseCam(string text)=>[..CoordinateText.Normalize(text).Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Select(pair=>
    {
        var parts=pair.Split(':',StringSplitOptions.TrimEntries);
        if(parts.Length!=2||!double.TryParse(parts[0],NumberStyles.Float,CultureInfo.InvariantCulture,out var a)||!double.TryParse(parts[1],NumberStyles.Float,CultureInfo.InvariantCulture,out var l))
            throw new CadValidationException(Strings.ResourceManager.GetString("MechanismCamError",Strings.Culture)??"Write the cam table as angle:lift pairs separated by semicolons.");
        return new CamPoint(a,l);
    })];
}

/// <summary>Joints, relations, motion study with collision detection, frame scrubbing and pose application.</summary>
public partial class MechanismEditorViewModel:ObservableObject,IAsyncDisposable,IUnsavedChangesEditor
{
    private static string L(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
    private readonly CadDocumentViewModel document;
    private readonly IGeometryKernel kernel;
    private CancellationTokenSource? cancellation;
    private bool disposed,loading;
    private MechanismStudy? study;
    public ObservableCollection<MechanismOccurrenceChoice> Occurrences {get;}=[];
    public ObservableCollection<MechanismJointViewModel> Joints {get;}=[];
    public ObservableCollection<MechanismRelationViewModel> Relations {get;}=[];
    public ObservableCollection<MechanismLoopViewModel> Loops {get;}=[];
    /// <summary>Every coordinate of every joint, for the relations and the study driver.</summary>
    public ObservableCollection<MechanismCoordinateViewModel> Coordinates {get;}=[];
    /// <summary>The instances a joint or loop can be attached to; the empty entry is the assembly.</summary>
    public ObservableCollection<MechanismOccurrenceChoice> Carriers {get;}=[];
    public ObservableCollection<string> Collisions {get;}=[];
    public IReadOnlyList<ExtrusionChoice<MechanismJointKind>> JointKinds {get;}=
        [new(MechanismJointKind.Revolute,L("MechanismRevolute","Revolute")),new(MechanismJointKind.Slider,L("MechanismSlider","Slider")),
        new(MechanismJointKind.Cylindrical,L("MechanismCylindrical","Cylindrical")),new(MechanismJointKind.Screw,L("MechanismScrew","Screw")),
        new(MechanismJointKind.Planar,L("MechanismPlanar","Planar")),new(MechanismJointKind.Ball,L("MechanismBall","Ball"))];
    public IReadOnlyList<ExtrusionChoice<MechanismLoopKind>> LoopKinds {get;}=
        [new(MechanismLoopKind.Revolute,L("MechanismRevolute","Revolute")),new(MechanismLoopKind.Ball,L("MechanismBall","Ball")),new(MechanismLoopKind.Cylindrical,L("MechanismCylindrical","Cylindrical")),
         new(MechanismLoopKind.Slider,L("MechanismSlider","Slider")),new(MechanismLoopKind.Planar,L("MechanismPlanar","Planar"))];
    public IReadOnlyList<ExtrusionChoice<MechanismRelationKind>> RelationKinds {get;}=
        [new(MechanismRelationKind.Gear,L("MechanismGear","Gear")),new(MechanismRelationKind.RackPinion,L("MechanismRack","Rack and pinion")),new(MechanismRelationKind.Cam,L("MechanismCam","Cam")),new(MechanismRelationKind.Belt,L("MechanismBelt","Belt"))];
    [ObservableProperty] private MechanismOccurrenceChoice? selectedOccurrence;
    [ObservableProperty,NotifyCanExecuteChangedFor(nameof(RemoveJointCommand))] private MechanismJointViewModel? selectedJoint;
    [ObservableProperty,NotifyCanExecuteChangedFor(nameof(RemoveRelationCommand))] private MechanismRelationViewModel? selectedRelation;
    [ObservableProperty,NotifyCanExecuteChangedFor(nameof(RemoveLoopCommand))] private MechanismLoopViewModel? selectedLoop;
    [ObservableProperty] private MechanismCoordinateViewModel? studyDriver;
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
    /// <summary>Degrees for a turning driver, millimetres for a sliding one.</summary>
    public string StudyUnit=>StudyDriver?.Unit??"°";
    public static string KindLabel(MechanismJointKind kind)=>kind switch
    {
        MechanismJointKind.Revolute=>L("MechanismRevolute","Revolute"),MechanismJointKind.Slider=>L("MechanismSlider","Slider"),
        MechanismJointKind.Cylindrical=>L("MechanismCylindrical","Cylindrical"),MechanismJointKind.Screw=>L("MechanismScrew","Screw"),
        MechanismJointKind.Planar=>L("MechanismPlanar","Planar"),MechanismJointKind.Ball=>L("MechanismBall","Ball"),_=>kind.ToString()
    };
    private static (double From,double To) StudyRange(bool rotary)=>rotary?(0,360):(0,100);
    /// <summary>The default range follows the driver: a full turn for an angle, 100 mm for a travel; a range the user typed is kept.</summary>
    partial void OnStudyDriverChanged(MechanismCoordinateViewModel? oldValue,MechanismCoordinateViewModel? newValue)
    {
        bool before=oldValue?.IsRotary??true;
        if(newValue is not null&&newValue.IsRotary!=before&&(StudyFrom,StudyTo)==StudyRange(before))(StudyFrom,StudyTo)=StudyRange(newValue.IsRotary);
        OnPropertyChanged(nameof(StudyUnit));RunStudyCommand.NotifyCanExecuteChanged();
    }
    partial void OnIsWorkingChanged(bool value)=>RunStudyCommand.NotifyCanExecuteChanged();
    private bool CanRemoveJoint=>SelectedJoint is not null;
    private bool CanRemoveRelation=>SelectedRelation is not null;
    private bool CanRemoveLoop=>SelectedLoop is not null;
    private bool CanRunStudy=>CanEdit&&StudyDriver is not null;

    public MechanismEditorViewModel(CadDocumentViewModel document,IGeometryKernel kernel,IDialogService? dialogs=null)
    {
        this.document=document;this.kernel=kernel;this.dialogs=dialogs;loading=true;
        try{Reload();}
        finally{loading=false;}
        document.Session.Changed+=OnDocumentChanged;
    }
    private readonly IDialogService? dialogs;
    /// <summary>The joints, relations and loops as they were read from or stored in the document; null when they did not make a book.</summary>
    private MechanismBook? saved;
    public string DialogIdentifier {get;set;}=ViewServiceIdentifiers.RootDialogHost;
    private MechanismBook? Edited(){try{return Book();}catch(CadValidationException){return null;}}
    private static bool Same(MechanismBook? a,MechanismBook? b)
    {
        if(a is null||b is null)return a is null&&b is null;
        static ImmutableArray<CamPoint> Cam(MechanismRelation r)=>r.Cam.IsDefault?[]:r.Cam;
        return a.Joints.SequenceEqual(b.Joints)&&a.Loops.SequenceEqual(b.Loops)&&a.Relations.Length==b.Relations.Length&&
            a.Relations.Zip(b.Relations).All(p=>(p.First with{Cam=[]})==(p.Second with{Cam=[]})&&Cam(p.First).SequenceEqual(Cam(p.Second)));
    }
    /// <summary>Whether the joints, relations or loops differ from what the document holds (the study and its range are not stored).</summary>
    public bool HasUnsavedChanges=>!disposed&&!Same(Edited(),saved);
    public bool NeedsCloseQuestion=>dialogs is not null&&HasUnsavedChanges;
    public Task<bool> ConfirmCloseAsync()=>!NeedsCloseQuestion?Task.FromResult(true):EditorQuestions.ConfirmCloseAsync(dialogs,DialogIdentifier,L("Mechanism","Mechanism"),async()=>
    {
        await SaveAsync();return !HasUnsavedChanges;
    });
    private void Reload()
    {
        var snapshot=document.Session.Snapshot;
        Occurrences.Clear();
        foreach(var occurrence in snapshot.EnumerateOccurrences())
            Occurrences.Add(new(occurrence.Path,string.Join(" / ",occurrence.Path.Slots.Select((_,i)=>snapshot.EnumerateOccurrences()
                .First(o=>o.Path.Slots.Length==i+1&&o.Path.Slots.SequenceEqual(occurrence.Path.Slots.Take(i+1))).Name))));
        SelectedOccurrence=Occurrences.FirstOrDefault(o=>document.Selection.Occurrence is {} path&&o.Path.Equals(path))??Occurrences.FirstOrDefault();
        Carriers.Clear();Carriers.Add(new(null!,L("MechanismAssembly","(assembly)")));foreach(var o in Occurrences)Carriers.Add(o);
        MechanismOccurrenceChoice? Choice(OccurrencePath? path)=>path is null?null:Occurrences.FirstOrDefault(o=>o.Path.Equals(path))??new(path,"?");
        Joints.Clear();Relations.Clear();Loops.Clear();
        foreach(var joint in snapshot.Mechanisms.Joints)AttachJoint(MechanismJointViewModel.From(joint,Choice(joint.Base)));
        foreach(var l in snapshot.Mechanisms.Loops)
            Loops.Add(new(){Id=l.Id,Name=l.Name,Kind=l.Kind,First=Choice(l.First),Second=Choice(l.Second),OriginX=l.Origin.X,OriginY=l.Origin.Y,OriginZ=l.Origin.Z,AxisX=l.Axis.X,AxisY=l.Axis.Y,AxisZ=l.Axis.Z});
        foreach(var relation in snapshot.Mechanisms.Relations)
            Relations.Add(new(){Id=relation.Id,Name=relation.Name,Kind=relation.Kind,Ratio=relation.Ratio,
                Driver=Coordinates.FirstOrDefault(j=>j.Id==relation.Driver),Follower=Coordinates.FirstOrDefault(j=>j.Id==relation.Follower),
                Cam=relation.Cam.IsEmpty?"0:0; 90:10; 180:10; 270:0":string.Join("; ",relation.Cam.Select(p=>string.Create(CultureInfo.InvariantCulture,$"{p.AngleDegrees:0.###}:{p.Lift:0.###}")))});
        SelectedJoint=Joints.FirstOrDefault();SelectedRelation=Relations.FirstOrDefault();SelectedLoop=Loops.FirstOrDefault();StudyDriver=DriverChoices().FirstOrDefault();
        saved=Edited();
    }
    public IEnumerable<MechanismCoordinateViewModel> DriverChoices()=>Coordinates.Where(c=>!c.Passive&&Relations.All(r=>r.Follower!=c));
    private void AttachJoint(MechanismJointViewModel joint){joint.CoordinatesChanged+=(_,_)=>ListCoordinates();Joints.Add(joint);ListCoordinates();}
    private void ListCoordinates()
    {
        var all=Joints.SelectMany(j=>j.Coordinates).ToArray();
        for(int i=Coordinates.Count-1;i>=0;i--)if(!all.Contains(Coordinates[i]))Coordinates.RemoveAt(i);
        for(int i=0;i<all.Length;i++){int at=Coordinates.IndexOf(all[i]);if(at<0)Coordinates.Insert(i,all[i]);else if(at!=i)Coordinates.Move(at,i);}
        foreach(var r in Relations.Where(r=>r.Driver is {} d&&!all.Contains(d)||r.Follower is {} f&&!all.Contains(f)).ToArray())Relations.Remove(r);
        if(StudyDriver is {} driver&&!all.Contains(driver))StudyDriver=DriverChoices().FirstOrDefault();
    }
    private void OnDocumentChanged(object? sender,DocumentChangeSet e){if(!IsWorking)ClearStudy();}
    private void ClearStudy(){study=null;Collisions.Clear();FrameCount=0;Frame=0;document.SetSketchPreview(null);OnPropertyChanged(nameof(HasStudy));}

    public MechanismBook Book()=>new([..Joints.Select(j=>j.Value)],[..Relations.Select(r=>r.Value)]){Loops=[..Loops.Select(l=>l.Value)]};

    [RelayCommand] private void AddJoint()
    {
        if(SelectedOccurrence is not {} occurrence){Status=L("MechanismPickInstance","Choose an instance first.");return;}
        if(Joints.Any(j=>j.Path.Equals(occurrence.Path))){Status=L("MechanismOneJoint","This instance already has a joint.");return;}
        var world=document.Session.Snapshot.EnumerateOccurrences().Single(o=>o.Path.Equals(occurrence.Path)).WorldTransform.Translation;
        var joint=new MechanismJointViewModel{Path=occurrence.Path,Name=occurrence.Label,OriginX=world.X,OriginY=world.Y,OriginZ=world.Z};
        AttachJoint(joint);SelectedJoint=joint;StudyDriver??=joint.Coordinates[0];ClearStudy();
    }
    /// <summary>
    /// Which instance carries which in the mate graph of <paramref name="snapshot"/>: breadth first from the fixed instances, so that an
    /// instance's carriers are the instances mated to it one step nearer to a fixed one (the first in the tree first). A group of instances
    /// with no fixed one starts from its first instance in the tree, which carries the others and gets no joint itself. Suppressed instances
    /// and disabled mates are left out. 2026-12-14: carrier and carried were chosen by the text order of the instances' ids, so a part mated
    /// to the fixed base could carry the base's other parts, or the base itself.
    /// </summary>
    internal static IReadOnlyList<(OccurrencePath Child,IReadOnlyList<OccurrencePath> Carriers,IReadOnlyList<AssemblyConstraint> Mates)> MateTree(DocumentSnapshot snapshot,
        out IReadOnlySet<OccurrencePath> fixedPaths)
    {
        var occurrences=snapshot.EnumerateOccurrences().Where(o=>!o.IsSuppressed).Select((o,i)=>(o.Path,i)).ToDictionary(x=>x.Path,x=>x.i);
        var fixedSet=snapshot.AssemblyConstraints.Values.Where(c=>c.IsEnabled&&c.Kind==AssemblyConstraintKind.Fixed&&occurrences.ContainsKey(c.PrimaryPath))
            .Select(c=>c.PrimaryPath).ToHashSet();
        fixedPaths=fixedSet;
        (OccurrencePath,OccurrencePath) Key(OccurrencePath a,OccurrencePath b)=>occurrences[a]<occurrences[b]?(a,b):(b,a);
        var pairMates=new Dictionary<(OccurrencePath,OccurrencePath),List<AssemblyConstraint>>();
        var neighbours=new Dictionary<OccurrencePath,SortedSet<int>>();
        var byIndex=occurrences.ToDictionary(x=>x.Value,x=>x.Key);
        foreach(var c in snapshot.AssemblyConstraints.Values.Where(c=>c.IsEnabled&&c.SecondaryPath is not null).OrderBy(c=>c.Name,StringComparer.Ordinal).ThenBy(c=>c.Id.Value))
        {
            var a=c.PrimaryPath;var b=c.SecondaryPath!;
            if(a.Equals(b)||!occurrences.ContainsKey(a)||!occurrences.ContainsKey(b))continue;
            var key=Key(a,b);
            if(!pairMates.TryGetValue(key,out var list))pairMates[key]=list=[];
            list.Add(c);Link(a,b);Link(b,a);
        }
        void Link(OccurrencePath from,OccurrencePath to)
        {
            if(!neighbours.TryGetValue(from,out var set))neighbours[from]=set=[];
            set.Add(occurrences[to]);
        }
        var depth=new Dictionary<OccurrencePath,int>();var reached=new List<OccurrencePath>();
        // All fixed instances are roots at once: a fixed instance is never carried by another one.
        void Spread(IEnumerable<OccurrencePath> roots)
        {
            var queue=new Queue<OccurrencePath>();
            foreach(var root in roots)if(depth.TryAdd(root,0))queue.Enqueue(root);
            while(queue.TryDequeue(out var at))
                foreach(int next in neighbours.GetValueOrDefault(at)??[])
                {
                    var path=byIndex[next];
                    if(!depth.TryAdd(path,depth[at]+1))continue;
                    reached.Add(path);queue.Enqueue(path);
                }
        }
        Spread(fixedSet.OrderBy(p=>occurrences[p]));
        foreach(var path in neighbours.Keys.OrderBy(p=>occurrences[p]))if(!depth.ContainsKey(path))Spread([path]);
        return [..reached.Select(child=>
        {
            var carriers=neighbours[child].Select(i=>byIndex[i]).Where(p=>depth[p]<depth[child]).ToArray();
            return (child,(IReadOnlyList<OccurrencePath>)carriers,(IReadOnlyList<AssemblyConstraint>)carriers.SelectMany(p=>pairMates[Key(p,child)]).ToArray());
        })];
    }
    /// <summary>Derives mechanism joints automatically from existing enabled assembly mates (Coaxial+Planar→Revolute, Parallel+Planar→Slider, Coaxial→Cylindrical, Coincident→Ball, Planar→Planar).</summary>
    [RelayCommand(CanExecute=nameof(CanEdit))] private void ImportFromMates()
    {
        var snapshot=document.Session.Snapshot;
        var occurrences=snapshot.EnumerateOccurrences().ToDictionary(o=>o.Path);
        int added=0;
        var tree=MateTree(snapshot,out var fixedPaths);
        foreach(var (childPath,carrierPaths,allMates) in tree)
        foreach(var carrierPath in carrierPaths)
        {
            // One joint an instance: with the first carrier whose mates make one (the carriers are one step nearer to a fixed instance).
            if(Joints.Any(j=>j.Path.Equals(childPath)))break;
            var mates=allMates.Where(m=>m.PrimaryPath.Equals(carrierPath)||m.SecondaryPath?.Equals(carrierPath)==true).ToList();
            var childOcc=occurrences[childPath];
            var coaxial=mates.FirstOrDefault(m=>m.Kind==AssemblyConstraintKind.Coaxial);
            var planars=mates.Where(m=>m.Kind==AssemblyConstraintKind.PlanarMate).ToArray();
            var parallel=mates.FirstOrDefault(m=>m.Kind==AssemblyConstraintKind.ParallelAxes);
            var coincident=mates.FirstOrDefault(m=>m.Kind==AssemblyConstraintKind.Coincident);

            Vector3d WorldPoint(AssemblyConstraint m,bool primary)
            {
                var p=primary?m.PrimaryPath:m.SecondaryPath!;
                var lp=primary?m.PrimaryLocalPoint:m.SecondaryLocalPoint;
                return occurrences[p].WorldTransform.Apply(lp);
            }
            Vector3d WorldAxis(AssemblyConstraint m,bool primary)
            {
                var p=primary?m.PrimaryPath:m.SecondaryPath!;
                var la=primary?m.PrimaryLocalAxis:m.SecondaryLocalAxis;
                var w=occurrences[p].WorldTransform.Rotation.Rotate(la);
                return w.Length>1e-9?w.Normalized():new(0,0,1);
            }
            MechanismJointKind? kind=null;
            Vector3d origin=childOcc.WorldTransform.Translation;
            Vector3d axis=new(0,0,1);
            if(coaxial is not null&&planars.Length>0)
            {
                kind=MechanismJointKind.Revolute;
                axis=WorldAxis(coaxial,true);
                var pAx=WorldPoint(coaxial,true);
                var pPl=WorldPoint(planars[0],true);
                origin=pAx+axis*(pPl-pAx).Dot(axis);
            }
            else if(coaxial is not null)
            {
                kind=MechanismJointKind.Cylindrical;
                axis=WorldAxis(coaxial,true);
                origin=WorldPoint(coaxial,true);
            }
            else if(planars.Length>=2)
            {
                var n0=WorldAxis(planars[0],true);var n1=WorldAxis(planars[1],true);
                var cross=n0.Cross(n1);
                if(cross.Length>1e-4)
                {
                    kind=MechanismJointKind.Slider;
                    axis=cross.Normalized();
                    origin=WorldPoint(planars[0],true);
                }
            }
            else if(parallel is not null&&planars.Length>0)
            {
                kind=MechanismJointKind.Slider;
                axis=WorldAxis(parallel,true);
                origin=WorldPoint(planars[0],true);
            }
            else if(coincident is not null)
            {
                kind=MechanismJointKind.Ball;
                origin=WorldPoint(coincident,true);
            }
            else if(planars.Length==1)
            {
                kind=MechanismJointKind.Planar;
                axis=WorldAxis(planars[0],true);
                origin=WorldPoint(planars[0],true);
            }
            if(kind is null)continue;
            var carrierChoice=fixedPaths.Contains(carrierPath)?Carriers[0]:Carriers.FirstOrDefault(c=>c.Path is not null&&c.Path.Equals(carrierPath))??Carriers[0];
            var refDir=Math.Abs(axis.X)<0.9?axis.Cross(new(1,0,0)).Normalized():axis.Cross(new(0,1,0)).Normalized();
            var label=Occurrences.FirstOrDefault(o=>o.Path.Equals(childPath))?.Label??childOcc.Name;
            var joint=new MechanismJointViewModel
            {
                Path=childPath,Name=label,Kind=kind.Value,Carrier=carrierChoice,
                OriginX=origin.X,OriginY=origin.Y,OriginZ=origin.Z,
                AxisX=axis.X,AxisY=axis.Y,AxisZ=axis.Z,
                DirectionX=refDir.X,DirectionY=refDir.Y,DirectionZ=refDir.Z
            };
            AttachJoint(joint);
            SelectedJoint??=joint;StudyDriver??=joint.Coordinates[0];
            added++;
        }
        if(added>0){ClearStudy();Status=string.Format(CultureInfo.CurrentCulture,L("MechanismImportedFromMatesFormat","{0} joint(s) made from the assembly mates."),added);}
        else Status=L("MechanismNoMatesToImport","No further assembly mates make a joint.");
    }
    [RelayCommand(CanExecute=nameof(CanRemoveJoint))] private void RemoveJoint()
    {
        if(SelectedJoint is not {} joint)return;
        Joints.Remove(joint);ListCoordinates();SelectedJoint=Joints.FirstOrDefault();ClearStudy();
    }
    [RelayCommand] private void AddRelation()
    {
        if(Joints.Count<2){Status=L("MechanismTwoJoints","A relation needs two joints.");return;}
        var relation=new MechanismRelationViewModel{Driver=Coordinates[0],Follower=Coordinates.FirstOrDefault(c=>c.Joint!=Coordinates[0].Joint)};Relations.Add(relation);SelectedRelation=relation;ClearStudy();
    }
    [RelayCommand(CanExecute=nameof(CanRemoveRelation))] private void RemoveRelation()
    {if(SelectedRelation is {} relation){Relations.Remove(relation);SelectedRelation=Relations.FirstOrDefault();ClearStudy();}}

    [RelayCommand] private void AddLoop()
    {
        if(SelectedOccurrence is not {} occurrence){Status=L("MechanismPickInstance","Choose an instance first.");return;}
        var world=document.Session.Snapshot.EnumerateOccurrences().Single(o=>o.Path.Equals(occurrence.Path)).WorldTransform.Translation;
        var loop=new MechanismLoopViewModel{First=occurrence,OriginX=world.X,OriginY=world.Y,OriginZ=world.Z,Name=L("MechanismLoopName","Loop")+" "+(Loops.Count+1)};
        Loops.Add(loop);SelectedLoop=loop;ClearStudy();
    }
    [RelayCommand(CanExecute=nameof(CanRemoveLoop))] private void RemoveLoop()
    {if(SelectedLoop is {} loop){Loops.Remove(loop);SelectedLoop=Loops.FirstOrDefault();ClearStudy();}}

    [RelayCommand] private async Task SaveAsync()
    {
        if(!CanEdit)return;IsWorking=true;
        try{var book=Book();await document.Session.ExecuteAsync(new SetMechanismsCommand(book,L("Mechanism","Mechanism")));saved=book;Status=L("MechanismSaved","Mechanism saved.");}
        catch(Exception e){Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
        finally{IsWorking=false;}
    }

    [RelayCommand(CanExecute=nameof(CanRunStudy))] private async Task RunStudyAsync()
    {
        if(!CanEdit||StudyDriver is not {} driver)return;
        IsWorking=true;ClearStudy();var cancel=new CancellationTokenSource();cancellation=cancel;
        try
        {
            var book=Book();var snapshot=document.Session.Snapshot with{Mechanisms=book};book.Validate(snapshot);
            double scale=driver.Scale;
            if(CheckCollisions&&kernel is not IGeometryReviewKernel)throw new NotSupportedException(Strings.MechanismNoInterference);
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
        catch(Exception e){Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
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
        catch(Exception e){Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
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
        catch(Exception e){Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
        finally{IsWorking=false;}
    }
    [RelayCommand] private void Close(){cancellation?.Cancel();CloseRequested?.Invoke(this,EventArgs.Empty);}
    public ValueTask DisposeAsync()
    {
        if(disposed)return ValueTask.CompletedTask;
        disposed=true;cancellation?.Cancel();if(IsPicking)document.CancelModelPick();document.Session.Changed-=OnDocumentChanged;document.SetSketchPreview(null);return ValueTask.CompletedTask;
    }
}
