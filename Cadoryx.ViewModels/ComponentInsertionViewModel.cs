using System.Collections.Immutable;
using System.Collections.ObjectModel;
using Cadoryx.Commands;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>
/// Insert component (2026-12-09, A1 of the comparison with other CAD): one button of the assembly tab, then what to insert is chosen in
/// the Properties panel (a part or an assembly of the document, or a part of another file) and every click in the view places one more,
/// at the clicked point of a face, or on the work plane under a click beside the model. Before, a component was inserted from the
/// instance's closed "Structure" section of the Properties panel, which only showed with an instance selected, at the parent's origin,
/// and moved by typing its numbers. The component goes into the assembly instance that is selected when the command starts, or else
/// into the top assembly; it is placed with the assembly's axes, and its mates are added with Mate afterwards. Each placement is one
/// step, which Ctrl+Z takes back; Esc ends. While it runs, what is chosen follows the pointer in the view (2026-12-09): it stands where a
/// click there would place it, on the face under the pointer or on the work plane beside the model, and goes with Esc, leaving nothing.
/// </summary>
public partial class ComponentInsertionViewModel : ObservableObject
{
    private readonly CadDocumentViewModel document;
    private OccurrencePath? target;
    /// <summary>A point on the work plane the view gave for a click beside the model; the waiting pick is ended so that it is placed.</summary>
    private Vector3d? pending;
    private bool waiting;
    private Quaterniond previewRotation=Quaterniond.Identity;
    private Vector3d? lastHoverWorld;
    /// <summary>The files whose parts are choices of this run, kept open so that their bodies can be shown under the pointer.</summary>
    private readonly Dictionary<string,LoadedDocument> sources=new(StringComparer.OrdinalIgnoreCase);
    private static string Label(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
    public ComponentInsertionViewModel(CadDocumentViewModel document)
    {
        this.document=document;
        document.PropertyChanged+=OnDocumentProperty;
    }
    /// <summary>The command is running: the Properties panel shows what to insert, and clicks in the view place it.</summary>
    [ObservableProperty] private bool isActive;
    [ObservableProperty] private ComponentChoice? selectedChoice;
    /// <summary>Automatically grounds (fixes) the first component placed into an empty assembly.</summary>
    [ObservableProperty] private bool autoFixFirst=true;
    /// <summary>The assembly the components go into, in words.</summary>
    [ObservableProperty] private string targetText="";
    /// <summary>What the last click did, or why nothing can be placed.</summary>
    [ObservableProperty] private string status="";
    public ObservableCollection<ComponentChoice> Choices {get;}=[];
    /// <summary>
    /// The bodies of what is chosen, each with its place in the component's own coordinates, which the view shows under the pointer
    /// while the command runs (2026-12-09); none while it does not.
    /// </summary>
    [ObservableProperty] private ImmutableArray<SceneItem> previewItems=[];
    /// <summary>The world placement a click at the pointer would give the component, or null while the pointer is on no face and off the work plane.</summary>
    [ObservableProperty] private RigidTransform3d? previewPlacement;
    /// <summary>How many components this run of the command has placed.</summary>
    public int Placed {get;private set;}
    public string Title=>Label("InsertComponent","Insert component");
    public string ChoicesLabel=>Label("InsertComponentChoices","What to insert");
    public string FromFileLabel=>Label("InsertComponentFromFile","From file…");
    public string FromFileHint=>Label("InsertComponentFromFileHint","Link a part of another .cadoryx file; it is placed as the others are.");
    public string PickHint=>Label("InsertComponentPick","Click a face or a place beside the model: each click places one component there. X, Y or Z turns it 90° (Shift: back). Esc ends.");
    private string ChooseFirst=>Label("InsertComponentChooseFirst","Choose what to insert first.");
    public bool CanChooseFile=>document.ExternalPartStorage is not null&&document.ExternalPartFiles is not null;
    public void RefreshLanguage(){OnPropertyChanged(string.Empty);if(IsActive)LoadChoices(null);}

    /// <summary>The run of the command now going on, or the last one (tests wait for it).</summary>
    public Task Running {get;private set;}=Task.CompletedTask;
    /// <summary>
    /// Starts the command: the choices are listed, and the view waits for the clicks that place them. The button stays usable while
    /// the command runs: a second click leaves the command as it is.
    /// </summary>
    [RelayCommand] private void Start()
    {
        if(IsActive||document.IsReadOnly||document.IsClosingRequested)return;
        if(document.RefuseEdit())return;
        document.DeactivateOtherPanelTools(this);
        if(document.Session.IsRolledBack){document.ToolStatus=Strings.HistoryEditRequiresEnd;return;}
        var snapshot=document.Session.Snapshot;
        target=TargetOf(snapshot,document.Selection.Occurrence);
        TargetText=string.Format(Label("InsertComponentIntoFormat","Into: {0}"),TargetName(snapshot,target));
        Placed=0;Status="";previewRotation=Quaterniond.Identity;lastHoverWorld=null;
        LoadChoices(null);
        IsActive=true;
        Running=RunGuardedAsync();
    }
    private async Task RunGuardedAsync()
    {
        try{await RunAsync();}
        // The command ends first: what is said while it waits is its prompt and goes with it.
        catch(Exception ex){End();document.Report(ex);}
        finally{End();}
        void End(){waiting=false;pending=null;IsActive=false;}
    }
    partial void OnIsActiveChanged(bool value)
    {
        // Ended (Esc, another command, a failure): the preview goes, and the files of the run are let go.
        if(!value)
        {
            PreviewPlacement=null;previewRotation=Quaterniond.Identity;lastHoverWorld=null;
            foreach(var source in sources.Values)source.Dispose();
            sources.Clear();
        }
        RefreshPreview();
        document.RaiseInsertingComponent();
    }
    /// <summary>
    /// The point the view has under the pointer (2026-12-09): on the face there, or on the work plane beside the model, as the click there
    /// gives it; null when there is none. The component's preview stands there, rotated by any X/Y/Z steps applied.
    /// </summary>
    public void Hover(Vector3d? world)
    {
        lastHoverWorld=world;
        PreviewPlacement=IsActive&&world is {} point?new RigidTransform3d(point,previewRotation):null;
    }
    /// <summary>Rotates the ghost insertion preview (and subsequent placements) by <paramref name="degrees"/> around <paramref name="axis"/>.</summary>
    public void RotatePreview(Vector3d axis,double degrees=90)
    {
        if(!IsActive||axis.Length<=1e-9)return;
        previewRotation=Quaterniond.FromAxisAngle(axis.Normalized(),degrees*Math.PI/180.0)*previewRotation;
        if(lastHoverWorld is {} point)PreviewPlacement=new RigidTransform3d(point,previewRotation);
        string axisName=Math.Abs(axis.X)>0.5?"X":Math.Abs(axis.Y)>0.5?"Y":"Z";
        Status=document.ToolStatus=string.Format(System.Globalization.CultureInfo.CurrentCulture,Label("InsertComponentRotatedFormat","Turned {0:+0;-0}° about {1}."),degrees,axisName);
    }
    private void RefreshPreview()=>PreviewItems=IsActive&&SelectedChoice is {} choice?ItemsOf(choice):[];
    /// <summary>The bodies of a choice in its own coordinates: a part's, or an assembly's through the places of its components.</summary>
    private ImmutableArray<SceneItem> ItemsOf(ComponentChoice choice)
    {
        var snapshot=choice.SourcePath is {} file?sources.TryGetValue(file,out var loaded)?loaded.Snapshot:null:document.Session.Snapshot;
        if(snapshot is null)return [];
        var items=ImmutableArray.CreateBuilder<SceneItem>();var at=new OccurrencePath(snapshot.Id,[]);
        void Collect(DefinitionId id,RigidTransform3d place,int depth)
        {
            if(depth>32||!snapshot.Definitions.TryGetValue(id,out var definition))return;
            if(definition is AssemblyDefinition assembly){foreach(var slot in assembly.Children)Collect(slot.DefinitionId,place*slot.LocalTransform,depth+1);return;}
            if(definition is not PartDefinition part)return;
            foreach(var bodyId in part.Bodies)
                if(snapshot.Bodies.TryGetValue(bodyId,out var body)&&body.IsVisible&&body.Geometry.Kind!=BodyKind.Empty&&
                   snapshot.Layers.TryGetValue(body.LayerId,out var layer)&&layer.IsVisible)
                    items.Add(new(at,bodyId,body.Geometry,place,body.Appearance.ByLayer?layer.Argb:body.Appearance.Argb));
        }
        Collect(choice.Id,RigidTransform3d.Identity,0);
        return items.ToImmutable();
    }
    /// <summary>Ends the command (Esc, another command that takes the view's clicks).</summary>
    public void Stop()
    {
        if(!IsActive)return;
        pending=null;IsActive=false;
        if(waiting)document.CancelModelPick();
    }
    /// <summary>
    /// The view's point for a click that hit no face of the model: the work plane under the click. The component is placed there as it is
    /// at a clicked face.
    /// </summary>
    public void PlaceAt(Vector3d world)
    {
        if(!IsActive||!waiting)return;
        pending=world;document.CancelModelPick();
    }
    private async Task RunAsync()
    {
        // What the last click did, or why it did nothing, stays in the status bar while the next click is awaited (2026-12-16: the words of
        // the next pick covered it at once); it says itself how the command goes on.
        string? told=null;
        while(IsActive&&!document.IsDetached)
        {
            if(Choices.Count==0)Status=Label("InsertComponentNothing","There is no part or assembly to insert yet: make a part first, or choose From file…");
            waiting=true;
            var pick=await document.PickModelAsync(TopologyKind.Face,told??PickHint);
            waiting=false;
            Vector3d? at=pick?.WorldPoint??pending;pending=null;
            // Esc, or another pick that took the view: the command ends.
            if(at is not {} point)
            {
                if(pick is null)break;
                continue;
            }
            if(!IsActive)break;
            told=await PlaceAsync(point);
        }
    }
    /// <summary>Places the component; returns what the click did, or why it did nothing, for the status bar.</summary>
    private async Task<string?> PlaceAsync(Vector3d world)
    {
        if(SelectedChoice is not {} choice)return Status=document.ToolStatus=ChooseFirst;
        if(document.IsReadOnly||document.IsClosingRequested||document.IsLockedByEditor){Stop();return null;}
        try
        {
            var snapshot=document.Session.Snapshot;var parent=target??new OccurrencePath(snapshot.Id,[]);
            var targetAssemblyId=parent.Slots.IsEmpty?snapshot.RootAssemblyId:OccurrencePlacement.Resolve(snapshot,parent).Slot.DefinitionId;
            bool wasEmpty=snapshot.Definitions.TryGetValue(targetAssemblyId,out var parentDef)&&parentDef is AssemblyDefinition asm&&asm.Children.IsEmpty;
            var slotId=ComponentSlotId.New();
            // The clicked point in the coordinates of the assembly it goes into, carrying the preview rotation.
            var local=AssemblyComponentCommands.WorldOf(snapshot,parent).Inverse()*new RigidTransform3d(world,previewRotation);
            if(choice.SourcePath is {} file)
            {
                if(document.ExternalPartStorage is not {} storage)return null;
                var definition=DefinitionId.New();
                var link=ExternalPartCommands.Link(storage,file,parent,definition,slotId,choice.Name,choice.Id,document.Session.FilePath);
                await document.Session.ExecuteAsync(AssemblyComponentCommands.PlaceLinked(link,local,AutoFixFirst&&wasEmpty,choice.Name));
                // The part is in the document now: the next clicks place more of the same definition, not more links.
                LoadChoices(definition);
            }
            else
            {
                if(!AssemblyComponentCommands.CanGoInto(snapshot,choice.Id,parent))
                    throw CadMessage.Failure("Ui.ComponentCannotGoInto","{0} cannot go into {1}: an assembly cannot hold itself.",choice.Name,TargetName(snapshot,parent));
                await document.Session.ExecuteAsync(AssemblyComponentCommands.Place(parent,choice.Id,slotId,choice.Name,local,AutoFixFirst&&wasEmpty));
            }
            Placed++;
            return Status=document.ToolStatus=string.Format(Label("InsertComponentPlacedFormat","{0} placed. Click again for another; Esc ends."),choice.Name);
        }
        catch(Exception ex){Status=CadMessageText.Of(ex);document.Report(ex);return document.ToolStatus;}
    }
    partial void OnSelectedChoiceChanged(ComponentChoice? value)
    {
        if(value is not null&&Status==ChooseFirst)
        {
            Status="";
            if(IsActive&&document.ToolStatus==ChooseFirst)document.ToolStatus=PickHint;
        }
        RefreshPreview();
    }

    /// <summary>Lists a part of another file to insert: its first click links it, as the instance's section does.</summary>
    [RelayCommand] private async Task FromFileAsync()
    {
        if(!IsActive||document.ExternalPartStorage is not {} storage||document.ExternalPartFiles?.OpenDocument() is not {} file)return;
        try
        {
            var source=await storage.LoadAsync(file,document.Session.Assets);
            var parts=source.Snapshot.Definitions.Values.OfType<PartDefinition>().Where(p=>!p.Bodies.IsEmpty).OrderBy(p=>p.Name).ToArray();
            if(parts.Length==0||!IsActive){source.Dispose();if(parts.Length==0)Status=Strings.ExternalPartNoSource;return;}
            // Kept open while the command runs, so that its parts follow the pointer as the document's do.
            if(sources.Remove(file,out var earlier))earlier.Dispose();
            sources[file]=source;
            var name=Path.GetFileName(file);ComponentChoice? first=null;
            foreach(var part in parts)
            {
                var choice=new ComponentChoice(part.Id,part.Name,part.Name+" · "+name,file);
                Choices.Add(choice);first??=choice;
            }
            SelectedChoice=first;Status="";
        }
        catch(Exception ex){Status=CadMessageText.Of(ex);document.Report(ex);}
    }

    /// <summary>The parts and assemblies of the document that can go into the target, then the parts of files listed in this run.</summary>
    private void LoadChoices(DefinitionId? select)
    {
        var snapshot=document.Session.Snapshot;var parent=target??new OccurrencePath(snapshot.Id,[]);
        var previous=SelectedChoice;var files=Choices.Where(c=>c.SourcePath is not null).ToArray();
        Choices.Clear();
        foreach(var definition in snapshot.Definitions.Values.Where(d=>d.Id!=snapshot.RootAssemblyId&&AssemblyComponentCommands.CanGoInto(snapshot,d.Id,parent))
                    .OrderBy(d=>d is AssemblyDefinition).ThenBy(d=>d.Name,StringComparer.CurrentCultureIgnoreCase))
            Choices.Add(new(definition.Id,definition.Name,definition.Name+" · "+(definition is PartDefinition?Strings.Part:Strings.Assembly)));
        // A part of a file just linked is now one of the document's: its file choice goes.
        foreach(var file in files)if(select is null||!ReferenceEquals(file,previous))Choices.Add(file);
        SelectedChoice=select is {} id?Choices.FirstOrDefault(c=>c.SourcePath is null&&c.Id==id):
            previous is not null?Choices.FirstOrDefault(c=>c.Id==previous.Id&&c.SourcePath==previous.SourcePath):null;
        SelectedChoice??=Choices.FirstOrDefault();
        RefreshPreview();
    }
    /// <summary>The selected instance when it is an assembly that can be changed here, else the top assembly (null).</summary>
    private static OccurrencePath? TargetOf(DocumentSnapshot snapshot,OccurrencePath? selected)
    {
        if(selected is null||selected.Slots.IsEmpty)return null;
        try
        {
            var placement=OccurrencePlacement.Resolve(snapshot,selected);
            return snapshot.Definitions[placement.Slot.DefinitionId] is AssemblyDefinition&&!snapshot.ExternalParts.ContainsKey(placement.Slot.DefinitionId)?selected:null;
        }
        catch(CadValidationException){return null;}
    }
    private static string TargetName(DocumentSnapshot snapshot,OccurrencePath? path)
    {
        if(path is null||path.Slots.IsEmpty)return Label("InsertComponentTopAssembly","the top assembly");
        try{return OccurrencePlacement.Resolve(snapshot,path).Slot.Name;}
        catch(CadValidationException){return Label("InsertComponentTopAssembly","the top assembly");}
    }
    private void OnDocumentProperty(object? sender,System.ComponentModel.PropertyChangedEventArgs e)
    {
        // A tool, an editor or a sketch drawn in the view takes the view's clicks: the insertion ends (as the mate does). A close that
        // asks about saving does not end it: Cancel there keeps it (audit of 2026-12-14); a close that goes ahead stops it.
        if(IsActive&&e.PropertyName is nameof(CadDocumentViewModel.ModelingMode) or nameof(CadDocumentViewModel.IsLockedByEditor) or
               nameof(CadDocumentViewModel.IsViewportConstructing) or nameof(CadDocumentViewModel.IsReadOnly)&&
           (document.ModelingMode!=CadModelingMode.None||document.IsLockedByEditor||document.IsViewportConstructing||document.IsReadOnly))Stop();
    }
}

/// <summary>A part or an assembly to insert: one of the document's definitions, or a part of another file (<see cref="SourcePath"/>).</summary>
public sealed record ComponentChoice(DefinitionId Id,string Name,string Text,string? SourcePath=null);
