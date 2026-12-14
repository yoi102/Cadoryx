using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Cam;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.Editor.Cam;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Topology;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

public interface ICamEditorHost
{
    Task ShowAsync(CamEditorViewModel editor);
    /// <summary>A path for the program, or nothing when cancelled.</summary>
    string? ChooseProgram(string name);
}
public sealed record CamMessage(string Text){public static implicit operator CamMessage(string text)=>new(text);}
public sealed record CamBodyChoice(BodyId Id,string Label);
/// <summary>A planar face or a sketch chain an operation can work on.</summary>
public sealed record CamGeometryChoice(CamFaceReference? Face,CamSketchChain? Chain,string Label);
public sealed partial class CamHoleChoice(CamFaceReference face,double diameter,string label):ObservableObject
{
    public CamFaceReference Face=>face;
    public double Diameter=>diameter;
    public string Label=>label;
    [ObservableProperty] private bool isSelected;
}

public sealed partial class CamToolRow:ObservableObject
{
    public Guid Id {get;init;}=Guid.NewGuid();
    public CamToolKind Kind {get;init;}
    [ObservableProperty] private int number=1;
    [ObservableProperty] private string name="";
    [ObservableProperty] private double diameter=6,fluteLength=20,tipAngle=180,spindle=8000,feed=600,plungeFeed=200;
    public string KindLabel=>Kind==CamToolKind.Drill?Strings.CamDrill:Strings.CamEndMill;
    public string Label=>string.Create(CultureInfo.CurrentCulture,$"T{Number} {Name} Ø{Diameter:0.###}");
    public bool IsDrill=>Kind==CamToolKind.Drill;
    partial void OnNumberChanged(int value)=>OnPropertyChanged(nameof(Label));
    partial void OnNameChanged(string value)=>OnPropertyChanged(nameof(Label));
    partial void OnDiameterChanged(double value)=>OnPropertyChanged(nameof(Label));
    public CamTool Value=>new(Id,Name.Trim(),Number,Kind,Diameter,FluteLength,IsDrill?TipAngle:180,Spindle,Feed,PlungeFeed);
    public static CamToolRow From(CamTool t)=>new(){Id=t.Id,Kind=t.Kind,Number=t.Number,Name=t.Name,Diameter=t.Diameter,FluteLength=t.FluteLength,TipAngle=t.TipAngleDegrees,Spindle=t.SpindleRpm,Feed=t.Feed,PlungeFeed=t.PlungeFeed};
}

public sealed partial class CamHeightRow:ObservableObject
{
    [ObservableProperty] private CamHeightKind kind;
    [ObservableProperty] private double offset;
    [ObservableProperty] private CamGeometryChoice? face;
    public bool NeedsFace=>Kind==CamHeightKind.Face;
    partial void OnKindChanged(CamHeightKind value)=>OnPropertyChanged(nameof(NeedsFace));
    public CamHeight Value=>new(Kind,Offset,Kind==CamHeightKind.Face?Face?.Face:null);
}

public sealed partial class CamOperationRow:ObservableObject
{
    public Guid Id {get;init;}=Guid.NewGuid();
    public CamOperationKind Kind {get;init;}
    [ObservableProperty] private string name="";
    [ObservableProperty] private bool isEnabled=true;
    [ObservableProperty] private CamToolRow? tool;
    [ObservableProperty] private CamGeometryChoice? geometry;
    [ObservableProperty] private CamSide side;
    [ObservableProperty] private bool innerBoundaries,climb=true,tipAtBottom;
    [ObservableProperty] private double stepDown=2,stepOver=2,stockSide,stockFloor,rampAngle=3,chordTolerance=.01;
    [ObservableProperty] private CamEntry entry;
    /// <summary>The ramp angle applies only to a ramped entry.</summary>
    public bool UsesRamp=>Entry==CamEntry.Ramp;
    partial void OnEntryChanged(CamEntry value)=>OnPropertyChanged(nameof(UsesRamp));
    [ObservableProperty] private string stateLabel="";
    public CamHeightRow Top {get;}=new(){Kind=CamHeightKind.StockTop};
    public CamHeightRow Bottom {get;}=new(){Kind=CamHeightKind.Geometry};
    /// <summary>The selected holes of a drilling operation.</summary>
    public ImmutableArray<CamFaceReference> Holes {get;set;}=[];
    public CamGenerated? Generated {get;set;}
    public string KindLabel=>Kind switch{CamOperationKind.Contour=>Strings.CamContour,CamOperationKind.Pocket=>Strings.CamPocket,_=>Strings.CamDrilling};
    public bool IsContour=>Kind==CamOperationKind.Contour;
    public bool IsPocket=>Kind==CamOperationKind.Pocket;
    public bool IsDrilling=>Kind==CamOperationKind.Drill;
    public bool IsMilling=>!IsDrilling;
    public CamOperation Value=>new(Id,Name.Trim(),Kind,Tool?.Id??throw new CadValidationException(Strings.CamOperationNoTool),
        IsDrilling?Holes:Geometry?.Face is {} face?[face]:[],Top.Value,Bottom.Value)
    {
        Chain=IsContour?Geometry?.Chain:null,Side=Side,InnerBoundaries=InnerBoundaries,StepDown=StepDown,StepOver=StepOver,Climb=Climb,StockSide=StockSide,StockFloor=StockFloor,Entry=Entry,RampAngleDegrees=RampAngle,
        ChordTolerance=ChordTolerance,TipAtBottom=TipAtBottom,IsEnabled=IsEnabled,Generated=Generated
    };
}

public sealed partial class CamSetupRow:ObservableObject
{
    public Guid Id {get;init;}=Guid.NewGuid();
    [ObservableProperty] private string name="";
    [ObservableProperty] private CamBodyChoice? body;
    [ObservableProperty] private double originX,originY,originZ,angleX,angleY,angleZ,marginX=2,marginY=2,marginTop=1,marginBottom,safeHeight=20,retractHeight=2,rapidRate=5000;
    /// <summary>The control the program is written for, kept with the setup (2026-12-14).</summary>
    [ObservableProperty,NotifyPropertyChangedFor(nameof(UsesProgramNumber))] private CamPostProcessor postProcessor;
    /// <summary>The program number of a Fanuc or Haas program (the O word); not stored for the other controls, nor when it is 1.</summary>
    [ObservableProperty] private int programNumber=1;
    /// <summary>Only Fanuc and Haas programs carry a program number.</summary>
    public bool UsesProgramNumber=>PostProcessor is CamPostProcessor.Fanuc or CamPostProcessor.Haas;
    public ObservableCollection<CamOperationRow> Operations {get;}=[];
    /// <summary>The stored rotation; used unchanged while its angles are not edited.</summary>
    public Quaterniond? Rotation {get;set;}
    partial void OnAngleXChanged(double value)=>Rotation=null;
    partial void OnAngleYChanged(double value)=>Rotation=null;
    partial void OnAngleZChanged(double value)=>Rotation=null;
    public RigidTransform3d Frame=>new(new(OriginX,OriginY,OriginZ),Rotation??Quaterniond.FromEulerDegrees(AngleX,AngleY,AngleZ));
    public CamSetup Value=>new(Id,Name.Trim(),Body?.Id??throw new CadValidationException(Strings.CamNoBody),Frame,new(MarginX,MarginY,MarginTop,MarginBottom),SafeHeight,RetractHeight,[..Operations.Select(o=>o.Value)])
        {RapidRate=RapidRate,PostProcessor=PostProcessor,ProgramNumber=UsesProgramNumber&&ProgramNumber!=1?ProgramNumber:null};
}

/// <summary>Setups, tools and operations of 2.5-axis machining: editing, generation with verification, a top view and the G-code program.</summary>
public partial class CamEditorViewModel:ObservableObject,IAsyncDisposable,IUnsavedChangesEditor
{
    private readonly CadDocumentViewModel document;
    private readonly IGeometryKernel kernel;
    private readonly Func<string,string?>? chooseProgram;
    private readonly IDialogService? dialogs;
    /// <summary>The edited data as it was read from or stored in the document; null when that data did not make a book.</summary>
    private CamBook? saved;
    private readonly Dictionary<Guid,CamResult> results=[];
    private CancellationTokenSource? cancellation;
    private bool disposed,loading;
    private CamBodyFeatures? features;
    private int reading;
    public const double PreviewWidth=560,PreviewHeight=400;
    public ObservableCollection<CamBodyChoice> Bodies {get;}=[];
    public ObservableCollection<CamSetupRow> Setups {get;}=[];
    public ObservableCollection<CamToolRow> Tools {get;}=[];
    public ObservableCollection<CamGeometryChoice> Geometries {get;}=[];
    public ObservableCollection<CamGeometryChoice> HeightFaces {get;}=[];
    public ObservableCollection<CamHoleChoice> Holes {get;}=[];
    public ObservableCollection<CamMessage> Messages {get;}=[];
    public IReadOnlyList<ExtrusionChoice<CamSide>> Sides {get;}=[new(CamSide.Outside,Strings.CamOutside),new(CamSide.Inside,Strings.CamInside)];
    public IReadOnlyList<ExtrusionChoice<CamEntry>> Entries {get;}=[new(CamEntry.Ramp,Strings.CamRamp),new(CamEntry.Plunge,Strings.CamPlunge)];
    public IReadOnlyList<ExtrusionChoice<CamHeightKind>> HeightKinds {get;}=[new(CamHeightKind.StockTop,Strings.CamHeightStockTop),new(CamHeightKind.StockBottom,Strings.CamHeightStockBottom),
        new(CamHeightKind.Geometry,Strings.CamHeightGeometry),new(CamHeightKind.Face,Strings.CamHeightFace),new(CamHeightKind.Value,Strings.CamHeightValue)];
    /// <summary>The controls a program can be written for; the choice is a value of the selected setup.</summary>
    public IReadOnlyList<ExtrusionChoice<CamPostProcessor>> PostProcessors {get;}=[
        new(CamPostProcessor.GenericIso,Strings.CamPostGenericIso),new(CamPostProcessor.Grbl,Strings.CamPostGrbl),new(CamPostProcessor.Fanuc,Strings.CamPostFanuc),
        new(CamPostProcessor.Haas,Strings.CamPostHaas),new(CamPostProcessor.LinuxCnc,Strings.CamPostLinuxCnc)];
    [ObservableProperty] private CamSetupRow? selectedSetup;
    [ObservableProperty,NotifyCanExecuteChangedFor(nameof(RemoveToolCommand))] private CamToolRow? selectedTool;
    [ObservableProperty] private CamOperationRow? selectedOperation;
    // What was checked and what not is said once, under the status line of the window.
    [ObservableProperty] private string status="";
    [ObservableProperty] private bool isWorking;
    [ObservableProperty] private string stockData="",boundaryData="",rapidData="",plungeData="",cutData="",backplotCutData="";
    [ObservableProperty] private double backplotProgress=1.0;
    [ObservableProperty] private double toolMarkerX=-20,toolMarkerY=-20;
    [ObservableProperty] private bool hasBackplot;
    private double previewLeft,previewLow,previewScale=1;
    private ImmutableArray<CamMove> previewPieces=[];
    public event EventHandler? CloseRequested;
    public bool CanEdit=>!disposed&&!IsWorking&&!document.IsReadOnly;
    public bool HasSetup=>SelectedSetup is not null;
    public bool HasOperation=>SelectedOperation is not null;

    public CamEditorViewModel(CadDocumentViewModel document,IGeometryKernel kernel,Func<string,string?>? chooseProgram=null,IDialogService? dialogs=null)
    {
        this.document=document;this.kernel=kernel;this.chooseProgram=chooseProgram;this.dialogs=dialogs;
        Holes.CollectionChanged+=(_,_)=>SelectMatchingHolesCommand.NotifyCanExecuteChanged();
        Reload(document.Session.Snapshot.Cam);document.Session.Changed+=OnDocumentChanged;
    }
    public string DialogIdentifier {get;set;}=ViewServiceIdentifiers.RootDialogHost;
    private CamBook? Edited(){try{return Book();}catch(CadValidationException){return null;}}
    /// <summary>Whether the setups, tools or operations differ from what the document holds (nothing is stored before Save or Generate).</summary>
    public bool HasUnsavedChanges=>!disposed&&!Equals(Edited(),saved);
    public bool NeedsCloseQuestion=>dialogs is not null&&HasUnsavedChanges;
    public Task<bool> ConfirmCloseAsync()=>!NeedsCloseQuestion?Task.FromResult(true):EditorQuestions.ConfirmCloseAsync(dialogs,DialogIdentifier,Strings.Cam,async()=>
    {
        await SaveAsync();return !HasUnsavedChanges;
    });
    private static string L(string text,params object?[] values)=>string.Format(CultureInfo.CurrentCulture,text,values);
    partial void OnIsWorkingChanged(bool value){OnPropertyChanged(nameof(CanEdit));NotifyCommands();}
    private bool CanUseSetup=>CanEdit&&SelectedSetup is not null;
    private bool CanUseOperation=>CanUseSetup&&SelectedOperation is not null;
    private bool CanMoveUp=>CanEdit&&SelectedSetup is {} setup&&SelectedOperation is {} op&&setup.Operations.IndexOf(op)>0;
    private bool CanRemoveTool=>CanEdit&&SelectedTool is not null;
    private bool CanSelectMatchingHoles=>SelectedOperation is {IsDrilling:true,Tool:not null}&&Holes.Count>0;
    private void NotifyCommands()
    {
        foreach(var c in new IRelayCommand[]{RemoveSetupCommand,RemoveToolCommand,AddContourCommand,AddPocketCommand,AddDrillingCommand,RemoveOperationCommand,MoveUpCommand,SelectMatchingHolesCommand,
            PickIn3DCommand,PlaceOriginCommand,GenerateCommand,GenerateAllCommand,UpdateReferencesCommand,ExportCommand})c.NotifyCanExecuteChanged();
    }

    private void Reload(CamBook book)
    {
        loading=true;
        try
        {
            var snapshot=document.Session.Snapshot;Guid? setup=SelectedSetup?.Id,operation=SelectedOperation?.Id;
            Bodies.Clear();
            foreach(var body in snapshot.Bodies.Values.Where(b=>b.Geometry.Kind==BodyKind.Solid).OrderBy(b=>b.Name,StringComparer.CurrentCulture).ThenBy(b=>b.Id.Value))Bodies.Add(new(body.Id,body.Name));
            Tools.Clear();foreach(var t in book.Tools.OrderBy(t=>t.Number))Tools.Add(CamToolRow.From(t));
            Setups.Clear();
            foreach(var s in book.Setups)
            {
                var choice=Bodies.FirstOrDefault(b=>b.Id==s.Body);
                if(choice is null){choice=new(s.Body,Strings.CamStaleReference);Bodies.Add(choice);}
                var angles=s.Frame.Rotation.ToEulerDegrees();
                var row=new CamSetupRow{Id=s.Id,Name=s.Name,Body=choice,OriginX=s.Frame.Translation.X,OriginY=s.Frame.Translation.Y,OriginZ=s.Frame.Translation.Z,AngleX=angles.X,AngleY=angles.Y,AngleZ=angles.Z,
                    MarginX=s.Stock.SideX,MarginY=s.Stock.SideY,MarginTop=s.Stock.Top,MarginBottom=s.Stock.Bottom,SafeHeight=s.SafeHeight,RetractHeight=s.RetractHeight,RapidRate=s.RapidRate,
                    PostProcessor=s.PostProcessor,ProgramNumber=s.Program};
                row.Rotation=s.Frame.Rotation;
                foreach(var o in s.Operations)row.Operations.Add(Row(o));
                Setups.Add(row);
            }
            SelectedSetup=Setups.FirstOrDefault(s=>s.Id==setup)??Setups.FirstOrDefault();
            SelectedOperation=SelectedSetup?.Operations.FirstOrDefault(o=>o.Id==operation)??SelectedSetup?.Operations.FirstOrDefault();
            SelectedTool=Tools.FirstOrDefault();
        }
        finally{loading=false;}
        saved=Edited();UpdateStates();
    }
    private CamOperationRow Row(CamOperation o)
    {
        CamGeometryChoice? Choice(CamFaceReference? face,CamSketchChain? chain)=>face is null&&chain is null?null:new(face,chain,Strings.CamStaleReference);
        var row=new CamOperationRow{Id=o.Id,Kind=o.Kind,Name=o.Name,IsEnabled=o.IsEnabled,Tool=Tools.FirstOrDefault(t=>t.Id==o.ToolId),Geometry=o.Kind==CamOperationKind.Drill?null:Choice(o.Faces.FirstOrDefault(),o.Chain),
            Side=o.Side,InnerBoundaries=o.InnerBoundaries,Climb=o.Climb,TipAtBottom=o.TipAtBottom,StepDown=o.StepDown,StepOver=o.StepOver,StockSide=o.StockSide,StockFloor=o.StockFloor,RampAngle=o.RampAngleDegrees,
            ChordTolerance=o.ChordTolerance,Entry=o.Entry,Holes=o.Kind==CamOperationKind.Drill?o.Faces:[],Generated=o.Generated};
        foreach(var (target,source) in new[]{(row.Top,o.Top),(row.Bottom,o.Bottom)}){target.Kind=source.Kind;target.Offset=source.Offset;target.Face=Choice(source.Face,null);}
        return row;
    }
    /// <summary>The edited data; nothing is stored in the document before Save or Generate.</summary>
    public CamBook Book()=>new([..Tools.Select(t=>t.Value)],[..Setups.Select(s=>s.Value)]);
    /// <summary>The edited data, checked tool by tool, operation by operation and setup by setup, so that a refusal names the one that is wrong and its value.</summary>
    public CamBook CheckedBook()
    {
        var id=document.Session.Snapshot.Id;
        static CadValidationException Named(string item,Exception error)=>new(L(Strings.CadItemProblemFormat,item,CadMessageText.Of(error)));
        foreach(var t in Tools)try{t.Value.Validate();}catch(CadValidationException e){throw Named(t.Label,e);}
        if(Tools.GroupBy(t=>t.Number).FirstOrDefault(g=>g.Count()>1) is {} twice)throw Named(twice.First().Label,CadMessage.Failure("CamToolNumbersUnique","Tool numbers must be unique."));
        foreach(var s in Setups)
        {
            foreach(var o in s.Operations)
            {
                if(o.Tool is not {} tool||!Tools.Contains(tool))throw new CadValidationException(L(Strings.CamOperationToolMissingFormat,o.Name));
                if(tool.IsDrill!=o.IsDrilling)throw Named(o.Name,CadMessage.Failure("CamToolKindMismatch","Drilling needs a drill; contours and pockets need an end mill."));
                try{o.Value.Validate(id);}catch(CadValidationException e){throw Named(o.Name,e);}
            }
            try{s.Value.Validate(id);}catch(CadValidationException e){throw Named(s.Name,e);}
        }
        return Book();
    }

    private void UpdateStates()
    {
        var snapshot=document.Session.Snapshot;
        foreach(var setup in Setups)
            foreach(var o in setup.Operations)
            {
                string label;
                try
                {
                    var book=new CamBook([..Tools.Select(t=>t.Value)],[]);var value=setup.Value;
                    label=CamService.State(snapshot,book,value,o.Value) switch{CamOperationState.Current=>Strings.CamCurrent,CamOperationState.Stale=>Strings.CamStale,_=>Strings.CamNotGenerated};
                }
                catch(CadValidationException){label=Strings.CamNotGenerated;}
                o.StateLabel=label;
            }
    }
    private void OnDocumentChanged(object? sender,DocumentChangeSet e)
    {
        if(disposed||IsWorking)return;
        Reload(document.Session.Snapshot.Cam);results.Clear();ShowPath();_=ReadBodyAsync();
    }
    partial void OnSelectedSetupChanged(CamSetupRow? oldValue,CamSetupRow? newValue)
    {
        if(oldValue is not null)oldValue.PropertyChanged-=OnSetupChanged;
        if(newValue is not null)newValue.PropertyChanged+=OnSetupChanged;
        OnPropertyChanged(nameof(HasSetup));NotifyCommands();
        if(loading)return;
        SelectedOperation=newValue?.Operations.FirstOrDefault();_=ReadBodyAsync();
    }
    private void OnSetupChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e)
    {
        if(!loading&&(e.PropertyName is nameof(CamSetupRow.Body) or nameof(CamSetupRow.OriginX) or nameof(CamSetupRow.OriginY) or nameof(CamSetupRow.OriginZ) or nameof(CamSetupRow.AngleX) or nameof(CamSetupRow.AngleY) or nameof(CamSetupRow.AngleZ)))
            _=ReadBodyAsync();
    }
    partial void OnSelectedOperationChanged(CamOperationRow? oldValue,CamOperationRow? newValue)
    {
        if(oldValue is not null)oldValue.PropertyChanged-=OnOperationChanged;
        if(newValue is not null)newValue.PropertyChanged+=OnOperationChanged;
        OnPropertyChanged(nameof(HasOperation));ListHoles();ShowPath();NotifyCommands();
    }
    private void OnOperationChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e)
    {if(e.PropertyName==nameof(CamOperationRow.Tool))SelectMatchingHolesCommand.NotifyCanExecuteChanged();}

    /// <summary>Reads the faces and holes of the body in setup coordinates and fills the choices. References that are no longer current stay, marked as out of date.</summary>
    public async Task ReadBodyAsync()
    {
        int run=++reading;var setup=SelectedSetup;CamBodyFeatures? read=null;var geometries=new List<CamGeometryChoice>();var heights=new List<CamGeometryChoice>();
        if(setup?.Body is {} body&&kernel is ICamKernel cam&&document.Session.Snapshot is var snapshot&&snapshot.Bodies.TryGetValue(body.Id,out var current))
            try
            {
                var found=await cam.InspectCamBodyAsync(snapshot,body.Id,setup.Frame,document.Session.Assets);
                var origins=await CamService.OriginsAsync(snapshot,body.Id,cam,document.Session.Assets);
                if(disposed||run!=reading)return;
                read=found;
                foreach(var f in found.Faces.OrderByDescending(f=>f.Z))
                {
                    var choice=new CamGeometryChoice(new(f.Face,origins.GetValueOrDefault(f.Face.FullTopologyIndex)),null,L(Strings.CamFaceFormat,f.Z,f.FacesUp?"↑":"↓",f.AreaMm2,f.Center.X,f.Center.Y));
                    geometries.Add(choice);heights.Add(choice);
                }
                foreach(var sketch in snapshot.Sketches.Values.Where(s=>s.PartId==current.PartId).OrderBy(s=>s.Name,StringComparer.CurrentCulture))
                {
                    int n=0;foreach(var chain in CamService.Chains(sketch))geometries.Add(new(null,chain,L(Strings.CamChainFormat,sketch.Name,++n,chain.Curves.Length)));
                }
            }
            catch(Exception e) when(e is not OperationCanceledException){if(run==reading)Status=L(Strings.ParameterError,CadMessageText.Of(e));}
        if(run!=reading||disposed)return;
        // The references are put back as the listed choices, which can differ in what they remember; an unchanged editor stays unchanged.
        bool unchanged=!HasUnsavedChanges;
        loading=true;
        try
        {
            // Replacing the lists makes bound pickers clear their selection, so the choices are taken first and put back as the listed objects.
            features=read;var chosen=(setup?.Operations??[]).Select(o=>(Row:o,o.Geometry,Top:o.Top.Face,Bottom:o.Bottom.Face)).ToArray();
            Geometries.Clear();foreach(var g in geometries)Geometries.Add(g);
            HeightFaces.Clear();foreach(var g in heights)HeightFaces.Add(g);
            CamGeometryChoice? Match(CamGeometryChoice? choice,ObservableCollection<CamGeometryChoice> list)
            {
                if(choice is null)return null;
                var same=list.FirstOrDefault(c=>choice.Face is {} f?c.Face?.Face==f.Face:choice.Chain is not null&&Equals(c.Chain,choice.Chain));
                if(same is not null)return same;
                var stale=choice with{Label=Strings.CamStaleReference};list.Add(stale);return stale;
            }
            foreach(var c in chosen)
            {
                c.Row.Geometry=Match(c.Geometry,Geometries);c.Row.Top.Face=Match(c.Top,HeightFaces);c.Row.Bottom.Face=Match(c.Bottom,HeightFaces);
            }
        }
        finally{loading=false;}
        if(unchanged)saved=Edited();
        ListHoles();ShowPath();
    }
    private void ListHoles()
    {
        foreach(var h in Holes)h.PropertyChanged-=OnHoleChanged;
        Holes.Clear();
        if(SelectedOperation is not {IsDrilling:true} op)return;
        foreach(var h in features?.Holes.OrderBy(h=>h.Center.X).ThenBy(h=>h.Center.Y)??Enumerable.Empty<CamHole>())
            Holes.Add(new(new(h.Face),h.Diameter,L(Strings.CamHoleFormat,h.Diameter,h.Center.X,h.Center.Y,h.TopZ,h.BottomZ,h.Through?Strings.CamThrough:"")){IsSelected=op.Holes.Any(f=>f.Face==h.Face)});
        foreach(var f in op.Holes.Where(f=>Holes.All(h=>h.Face.Face!=f.Face)))Holes.Add(new(f,double.NaN,Strings.CamStaleReference){IsSelected=true});
        foreach(var h in Holes)h.PropertyChanged+=OnHoleChanged;
    }
    private void OnHoleChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e)
    {if(SelectedOperation is {IsDrilling:true} op)op.Holes=[..Holes.Where(h=>h.IsSelected).Select(h=>h.Face)];}

    [RelayCommand] private void AddSetup()
    {
        if(!CanEdit)return;
        var body=Bodies.FirstOrDefault(b=>document.Selection.Items.Any(i=>i.BodyId==b.Id))??Bodies.FirstOrDefault(b=>document.Session.Snapshot.Bodies.ContainsKey(b.Id));
        if(body is null){Status=Strings.CamNoBody;return;}
        var setup=new CamSetupRow{Name=Strings.CamSetupName+" "+(Setups.Count+1),Body=body};
        Setups.Add(setup);SelectedSetup=setup;
    }
    [RelayCommand(CanExecute=nameof(CanUseSetup))] private void RemoveSetup(){if(CanEdit&&SelectedSetup is {} s){Setups.Remove(s);SelectedSetup=Setups.FirstOrDefault();}}
    private int NextNumber()=>Enumerable.Range(1,999).First(n=>Tools.All(t=>t.Number!=n));
    [RelayCommand] private void AddMill(){if(CanEdit)AddTool(new(){Kind=CamToolKind.EndMill,Number=NextNumber(),Name=Strings.CamEndMill});}
    [RelayCommand] private void AddDrillTool(){if(CanEdit)AddTool(new(){Kind=CamToolKind.Drill,Number=NextNumber(),Name=Strings.CamDrill,TipAngle=118,FluteLength=60,Spindle=2000,Feed=150,PlungeFeed=120});}
    private void AddTool(CamToolRow tool){Tools.Add(tool);SelectedTool=tool;}
    [RelayCommand(CanExecute=nameof(CanRemoveTool))] private void RemoveTool()
    {
        if(!CanEdit||SelectedTool is not {} tool)return;
        // An operation keeps its tool: a tool in use is not taken away, or nothing of the setup could be saved any more.
        var users=Setups.SelectMany(s=>s.Operations).Where(o=>o.Tool==tool).Select(o=>o.Name).ToArray();
        if(users.Length>0){Status=L(Strings.CamToolInUseFormat,tool.Label,string.Join(Strings.CadListSeparator,users));return;}
        Tools.Remove(tool);SelectedTool=Tools.FirstOrDefault();
    }
    [RelayCommand(CanExecute=nameof(CanUseSetup))] private void AddContour()=>AddOperation(CamOperationKind.Contour);
    [RelayCommand(CanExecute=nameof(CanUseSetup))] private void AddPocket()=>AddOperation(CamOperationKind.Pocket);
    [RelayCommand(CanExecute=nameof(CanUseSetup))] private void AddDrilling()=>AddOperation(CamOperationKind.Drill);
    private void AddOperation(CamOperationKind kind)
    {
        if(!CanEdit||SelectedSetup is not {} setup)return;
        var op=new CamOperationRow{Kind=kind,Tool=Tools.FirstOrDefault(t=>t.IsDrill==(kind==CamOperationKind.Drill)),StepDown=kind==CamOperationKind.Drill?0:2};
        op.Name=op.KindLabel+" "+(setup.Operations.Count+1);op.StateLabel=Strings.CamNotGenerated;
        if(op.Tool is {} tool&&kind==CamOperationKind.Pocket)op.StepOver=tool.Diameter*.4;
        if(kind==CamOperationKind.Contour)op.Bottom.Kind=CamHeightKind.StockBottom;
        if(kind!=CamOperationKind.Drill)op.Geometry=Geometries.FirstOrDefault(g=>g.Face is {} f&&features?.Faces.FirstOrDefault(x=>x.Face==f.Face) is {FacesUp:true} face&&(kind==CamOperationKind.Contour||face.Z<features.Bounds.Max.Z-1e-6));
        setup.Operations.Add(op);SelectedOperation=op;
        if(op.Tool is null)Status=L(Strings.CamNoMatchingToolFormat,kind==CamOperationKind.Drill?Strings.CamDrill:Strings.CamEndMill,op.Name);
    }
    [RelayCommand(CanExecute=nameof(CanUseOperation))] private void RemoveOperation()
    {
        if(!CanEdit||SelectedSetup is not {} setup||SelectedOperation is not {} op)return;
        setup.Operations.Remove(op);SelectedOperation=setup.Operations.FirstOrDefault();
    }
    [RelayCommand(CanExecute=nameof(CanMoveUp))] private void MoveUp()
    {
        if(!CanEdit||SelectedSetup is not {} setup||SelectedOperation is not {} op)return;
        int at=setup.Operations.IndexOf(op);if(at>0)setup.Operations.Move(at,at-1);
        MoveUpCommand.NotifyCanExecuteChanged();
    }
    [RelayCommand(CanExecute=nameof(CanSelectMatchingHoles))] private void SelectMatchingHoles()
    {
        if(SelectedOperation is not {IsDrilling:true,Tool:{} tool})return;
        foreach(var h in Holes)h.IsSelected=Math.Abs(h.Diameter-tool.Diameter)<1e-6;
    }
    /// <summary>Picks a face or cylindrical hole directly in the 3D viewport for the selected machining operation.</summary>
    [RelayCommand(CanExecute=nameof(CanUseOperation))] private async Task PickIn3DAsync()
    {
        if(!CanUseOperation||SelectedSetup?.Body is not {} body||SelectedOperation is not {} op)return;
        Status=op.IsDrilling?Strings.CamPickHolePrompt:Strings.CamPickFacePrompt;
        var pick=await document.PickModelAsync(TopologyKind.Face,Status);
        if(disposed||pick is null){Status="";return;}
        if(pick.Body!=body.Id){Status=Strings.CamPickOtherBody;return;}
        if(op.IsDrilling)
        {
            var hole=Holes.FirstOrDefault(h=>h.Face.Face.FullTopologyIndex==pick.Index);
            if(hole is null){Status=L(Strings.CamPickNotHoleFormat,pick.Index);return;}
            hole.IsSelected=!hole.IsSelected;
            Status=hole.IsSelected?L(Strings.CamPickHoleSelectedFormat,pick.Index,hole.Label):L(Strings.CamPickHoleClearedFormat,pick.Index);
        }
        else
        {
            var geom=Geometries.FirstOrDefault(g=>g.Face?.Face.FullTopologyIndex==pick.Index);
            if(geom is null){Status=L(Strings.CamPickNotFaceFormat,pick.Index);return;}
            op.Geometry=geom;
            Status=L(Strings.CamPickFaceSelectedFormat,pick.Index,geom.Label);
        }
    }
    /// <summary>Moves the origin to the top of the stock, keeping the directions of the setup.</summary>
    [RelayCommand(CanExecute=nameof(CanUseSetup))] private async Task PlaceOriginAsync(string where)
    {
        if(!CanEdit||SelectedSetup is not {} setup)return;
        if(features is null)await ReadBodyAsync();
        if(features is not {} found)return;
        var b=found.Bounds;
        var local=where=="Centre"?new Vector3d((b.Min.X+b.Max.X)/2,(b.Min.Y+b.Max.Y)/2,b.Max.Z+setup.MarginTop):new Vector3d(b.Min.X-setup.MarginX,b.Min.Y-setup.MarginY,b.Max.Z+setup.MarginTop);
        var origin=setup.Frame.Apply(local);loading=true;try{(setup.OriginX,setup.OriginY,setup.OriginZ)=(origin.X,origin.Y,origin.Z);}finally{loading=false;}
        await ReadBodyAsync();
    }

    private async Task Work(Func<CancellationToken,Task> action)
    {
        if(!CanEdit)return;
        IsWorking=true;Messages.Clear();var cancel=new CancellationTokenSource();cancellation=cancel;
        try{await action(cancel.Token);}
        catch(OperationCanceledException){}
        catch(Exception e){var text=CadMessageText.Of(e);Status=L(Strings.ParameterError,text);Messages.Add(text);}
        finally{IsWorking=false;cancel.Dispose();if(ReferenceEquals(cancellation,cancel))cancellation=null;UpdateStates();}
    }
    private async Task Store(CamBook book,CancellationToken token)
    {
        if(!book.Equals(document.Session.Snapshot.Cam))await document.Session.ExecuteAsync(new SetCamCommand(book,Strings.Cam),token);
        Reload(book);
    }
    private (ICamKernel Kernel,IExactTopologyResolver References) Native()=>kernel is ICamKernel cam&&kernel is IExactTopologyResolver references?(cam,references):throw new NotSupportedException(Strings.CamKernelNoToolPaths);
    [RelayCommand] private Task SaveAsync()=>Work(async token=>{await Store(CheckedBook(),token);await ReadBodyAsync();Status=Strings.CamSaved;});
    [RelayCommand(CanExecute=nameof(CanUseOperation))] private Task GenerateAsync()=>SelectedOperation is {} op?GenerateAsync([op.Id]):Task.CompletedTask;
    [RelayCommand(CanExecute=nameof(CanUseSetup))] private Task GenerateAllAsync()=>SelectedSetup is {} s?GenerateAsync([..s.Operations.Where(o=>o.IsEnabled).Select(o=>o.Id)]):Task.CompletedTask;
    private Task GenerateAsync(ImmutableArray<Guid> operations)=>Work(async token=>
    {
        if(SelectedSetup is not {} setup)return;
        var (cam,references)=Native();var book=CheckedBook();var snapshot=document.Session.Snapshot;var made=new List<CamResult>();
        foreach(var id in operations)
        {
            var name=setup.Operations.First(o=>o.Id==id).Name;
            try
            {
                var r=await CamService.GenerateAsync(snapshot,book,setup.Id,id,cam,references,document.Session.Assets,token);
                made.Add(r);results[id]=r;Messages.Add(Report(r));
                foreach(var m in r.Messages)Messages.Add(name+": "+m);
            }
            catch(CadValidationException e){results.Remove(id);Messages.Add(L(Strings.CadItemProblemFormat,name,CadMessageText.Of(e)));}
            if(disposed)return;
        }
        // The edited data and the generation records are one undo step; a refused operation keeps no record.
        var refused=operations.Where(id=>made.All(r=>r.Operation.Id!=id)).ToHashSet();
        var next=CamService.Record(book,setup.Id,made);
        next=next with{Setups=[..next.Setups.Select(s=>s.Id!=setup.Id?s:s with{Operations=[..s.Operations.Select(o=>refused.Contains(o.Id)?o with{Generated=null}:o)]})]};
        await Store(next,token);await ReadBodyAsync();
        Status=Messages.FirstOrDefault()?.Text??"";
    });
    private static string Report(CamResult r)=>L(Strings.CamGeneratedFormat,r.Operation.Name,r.Generated.CutLengthMm,TimeSpan.FromSeconds(Math.Round(r.Generated.Seconds)),r.Path.Moves.Length,
        double.IsInfinity(r.Check.SmallestExcessMm)?"—":r.Check.SmallestExcessMm.ToString("0.####",CultureInfo.CurrentCulture),r.Check.MeshTriangles,r.Check.MeshDeflectionMm);
    [RelayCommand(CanExecute=nameof(CanUseSetup))] private Task UpdateReferencesAsync()=>Work(async token=>
    {
        if(SelectedSetup is not {} setup)return;
        var (cam,_)=Native();
        var refreshed=await CamService.RefreshAsync(document.Session.Snapshot,CheckedBook(),setup.Id,cam,document.Session.Assets,token);
        await Store(refreshed.Book,token);await ReadBodyAsync();
        foreach(var u in refreshed.Unresolved)Messages.Add(u);
        Status=L(Strings.CamRefreshedFormat,refreshed.Updated,refreshed.Unresolved.Length);
    });
    [RelayCommand(CanExecute=nameof(CanUseSetup))] private Task ExportAsync()=>Work(async token=>
    {
        if(SelectedSetup is not {} setup)return;
        var (cam,references)=Native();var book=CheckedBook();
        var program=await CamService.ProgramAsync(document.Session.Snapshot,book,setup.Id,cam,references,document.Session.Assets,token);
        foreach(var m in program.Messages)Messages.Add(m);
        foreach(var r in program.Results)results[r.Operation.Id]=r;
        await Store(CamService.Record(book,setup.Id,program.Results),token);await ReadBodyAsync();
        if(chooseProgram?.Invoke(document.DisplayName+" "+setup.Name) is not {Length:>0} path)return;
        await File.WriteAllTextAsync(path,program.GCode,Encoding.ASCII,token);
        Status=L(Strings.CamExportedFormat,path);
    });
    [RelayCommand] private void Close(){cancellation?.Cancel();CloseRequested?.Invoke(this,EventArgs.Empty);}

    partial void OnBackplotProgressChanged(double value)=>UpdateBackplot();
    private string FormatPoint(Point2d p)=>string.Create(CultureInfo.InvariantCulture,$"{10+(p.X-previewLeft)*previewScale:0.##},{PreviewHeight-10-(p.Y-previewLow)*previewScale:0.##}");
    private (double X,double Y) CanvasPoint(Point2d p)=>(10+(p.X-previewLeft)*previewScale,PreviewHeight-10-(p.Y-previewLow)*previewScale);
    private void DrawMove(StringBuilder text,CamMove piece,ref Point2d? at)
    {
        var s=piece.Plan;
        if(at!=s.Start)text.Append('M').Append(FormatPoint(s.Start));
        if(s.IsArc){var radius=(s.Radius*previewScale).ToString("0.###",CultureInfo.InvariantCulture);text.Append('A').Append(radius).Append(',').Append(radius).Append(" 0 0 ").Append(s.Sweep>0?'0':'1').Append(' ').Append(FormatPoint(s.End));}
        else text.Append('L').Append(FormatPoint(s.End));
        at=s.End;
    }
    private void UpdateBackplot()
    {
        if(previewPieces.IsDefaultOrEmpty){BackplotCutData="";HasBackplot=false;ToolMarkerX=-20;ToolMarkerY=-20;return;}
        HasBackplot=true;
        double progress=Math.Clamp(BackplotProgress,0,1);
        int count=Math.Clamp((int)Math.Round(progress*previewPieces.Length),0,previewPieces.Length);
        var done=new StringBuilder();Point2d? at=null;Point2d marker=previewPieces[0].Plan.Start;
        for(int i=0;i<count;i++)
        {
            var piece=previewPieces[i];
            if(!piece.IsVertical&&piece.Kind!=CamMoveKind.Rapid)DrawMove(done,piece,ref at);
            marker=piece.Plan.End;
        }
        BackplotCutData=done.ToString();
        var (cx,cy)=CanvasPoint(marker);
        ToolMarkerX=cx-5;ToolMarkerY=cy-5;
    }

    /// <summary>The top view of the selected operation's last path: stock, boundary and the moves, scaled into the preview.</summary>
    private void ShowPath()
    {
        StockData=BoundaryData=RapidData=PlungeData=CutData=BackplotCutData="";previewPieces=[];HasBackplot=false;ToolMarkerX=-20;ToolMarkerY=-20;
        if(SelectedSetup is not {} setup||features is not {} found)return;
        var r=SelectedOperation is {} op&&results.TryGetValue(op.Id,out var last)?last:null;
        double x0=found.Bounds.Min.X-setup.MarginX,x1=found.Bounds.Max.X+setup.MarginX,y0=found.Bounds.Min.Y-setup.MarginY,y1=found.Bounds.Max.Y+setup.MarginY;
        double left=x0,right=x1,low=y0,high=y1;
        foreach(var m in r?.Path.Moves??[])
        {
            var b=CamGeometry.Bounds(m.Plan);left=Math.Min(left,b.MinX);right=Math.Max(right,b.MaxX);low=Math.Min(low,b.MinY);high=Math.Max(high,b.MaxY);
        }
        previewLeft=left;previewLow=low;
        previewScale=Math.Min((PreviewWidth-20)/Math.Max(right-left,1e-6),(PreviewHeight-20)/Math.Max(high-low,1e-6));
        void Draw(StringBuilder text,CamMove move,ref Point2d? at)
        {
            foreach(var piece in CamGCode.Pieces(move))DrawMove(text,piece,ref at);
        }
        StockData=$"M{FormatPoint(new(x0,y0))}L{FormatPoint(new(x1,y0))}L{FormatPoint(new(x1,y1))}L{FormatPoint(new(x0,y1))}Z";
        if(r is null)return;
        var boundary=new StringBuilder();Point2d? b0=null;
        foreach(var s in r.Boundary)Draw(boundary,new(CamMoveKind.Cut,new(s.Start.X,s.Start.Y,0),new(s.End.X,s.End.Y,0),s.Center,s.Sweep),ref b0);
        StringBuilder rapid=new(),plunge=new(),cut=new();Point2d? a0=null,a1=null,a2=null;
        var flatPieces=ImmutableArray.CreateBuilder<CamMove>();
        foreach(var m in r.Path.Moves)
        {
            foreach(var piece in CamGCode.Pieces(m))flatPieces.Add(piece);
            if(m.IsVertical)continue;
            if(m.Kind==CamMoveKind.Rapid)Draw(rapid,m,ref a0);else if(m.Kind==CamMoveKind.Plunge)Draw(plunge,m,ref a1);else Draw(cut,m,ref a2);
        }
        (BoundaryData,RapidData,PlungeData,CutData)=(boundary.ToString(),rapid.ToString(),plunge.ToString(),cut.ToString());
        previewPieces=flatPieces.ToImmutable();
        UpdateBackplot();
    }
    public ValueTask DisposeAsync()
    {
        if(disposed)return ValueTask.CompletedTask;
        disposed=true;cancellation?.Cancel();document.Session.Changed-=OnDocumentChanged;SelectedSetup=null;return ValueTask.CompletedTask;
    }
}
