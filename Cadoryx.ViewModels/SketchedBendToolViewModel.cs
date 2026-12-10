using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>A bend position the sketched bend tool offers, with its text.</summary>
public sealed record SketchedBendPositionChoice(SheetMetalBendPosition Position,string Text);

/// <summary>
/// Sketched bend (2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5), as SOLIDWORKS' Sketched Bend PropertyManager works: the button
/// starts the tool; the sketch of bend lines is the one selected in the model tree, or the one drawn on the face clicked in the view, and the
/// click on that face also says which side of the wall stays. Its values (angle, direction, bend position, radius and K-factor, the last two
/// from the sheet the body was made with) are in the Properties panel while it runs. Enter bends, Esc ends without it. Editing the feature
/// from the model tree opens the tool again with its values.
/// </summary>
public partial class SketchedBendToolViewModel : ObservableObject
{
    private readonly CadDocumentViewModel document;
    private bool loading;
    private static string Label(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
    public SketchedBendToolViewModel(CadDocumentViewModel document)
    {
        this.document=document;
        document.PropertyChanged+=OnDocumentProperty;
    }
    [ObservableProperty] private bool isActive;
    /// <summary>The sketched bend being edited; null while a new one is made.</summary>
    [ObservableProperty] private FeatureId? editing;
    /// <summary>The sketch whose drawn straight lines are the bend lines.</summary>
    [ObservableProperty] private SketchId? sketch;
    /// <summary>The sheet-metal body a new bend bends: the one whose face was clicked.</summary>
    [ObservableProperty] private BodyId? body;
    /// <summary>Where the face was clicked, in the sketch's coordinates: the side of the wall that holds it stays.</summary>
    [ObservableProperty] private Point2d? fixedPoint;
    /// <summary>The bend angle (degrees).</summary>
    [ObservableProperty] private double angle=90;
    /// <summary>Down instead of up (away from the side the sketch's face looks at).</summary>
    [ObservableProperty] private bool flip;
    public ObservableCollection<SketchedBendPositionChoice> Positions {get;}=[];
    [ObservableProperty] private SketchedBendPositionChoice? selectedPosition;
    /// <summary>The inner bend radius (mm).</summary>
    [ObservableProperty] private double bendRadius=1;
    [ObservableProperty] private double kFactor=.5;
    [ObservableProperty] private string name="";
    [ObservableProperty] private string status="";
    /// <summary>The run of the tool now going on, or the last one (tests wait for it).</summary>
    public Task Running {get;private set;}=Task.CompletedTask;

    public string Title=>Editing is null?Label("SketchedBend","Sketched bend"):Label("SketchedBendEditTitle","Edit sketched bend");
    public string SketchLabel=>Label("SketchedBendSketch","Bend lines");
    public string BodyLabel=>Label("SketchedBendBody","Body");
    public string FixedSideLabel=>Label("SketchedBendFixedSide","Side that stays");
    public string AngleLabel=>Label("SketchedBendAngle","Bend angle (°)");
    public string FlipLabel=>Label("SketchedBendFlip","Flip the bend direction");
    public string PositionLabel=>Label("SketchedBendPosition","Bend position");
    public string RadiusLabel=>Label("SketchedBendRadius","Bend radius (mm)");
    public string KFactorLabel=>Label("SketchedBendKFactor","K-factor");
    public string NameLabel=>Label("SketchedBendName","Name");
    public string PickHint=>Label("SketchedBendPick","Click the face the bend lines are drawn on, on the side of the wall that stays (or select their sketch in the model tree first). Enter bends, Esc ends.");
    /// <summary>The chosen sketch and how many bend lines it has, or what to do to choose one.</summary>
    public string SketchText=>Sketch is {} id&&document.Session.Snapshot.Sketches.TryGetValue(id,out var s)?
        string.Format(CultureInfo.CurrentCulture,Label("SketchedBendSketchFormat","{0} · {1} line(s)"),s.Name,SheetMetalSketchedBends.Lines(s).Length):
        Label("SketchedBendNoSketch","Not chosen: select the sketch in the model tree, or click the face it is drawn on");
    public string BodyText=>BodyId() is {} id&&document.Session.Snapshot.Bodies.TryGetValue(id,out var b)?b.Name:"";
    public bool ShowsBody=>BodyText.Length>0;
    public string FixedText=>FixedPoint is null?Label("SketchedBendFixedNotPicked","Click the side of the wall that stays"):
        Label("SketchedBendFixedPicked","Picked: the side of the wall you clicked stays");
    /// <summary>A new bend is named here; an edited one keeps its name (the model tree renames it).</summary>
    public bool ShowsName=>Editing is null;
    private BodyId? BodyId()=>Editing is {} id&&document.Session.Snapshot.Features.TryGetValue(id,out var feature)?feature.OutputBodyId:Body;

    public void RefreshLanguage()
    {
        loading=true;
        try{LoadPositions(SelectedPosition?.Position);}
        finally{loading=false;}
        OnPropertyChanged(string.Empty);
    }

    /// <summary>Starts the tool for a new bend; the sketch selected in the model tree, if it has straight lines, is taken.</summary>
    [RelayCommand] private void Start()
    {
        if(document.IsReadOnly||document.IsClosingRequested)return;
        if(IsActive){if(Editing is null)return;Close();}
        if(!Prepare())return;
        Load(null,null,null,90,false,SheetMetalBendPosition.BendCenterline,1,.5,"");
        IsActive=true;TakeSelectedSketch();
        Running=RunGuardedAsync();
    }
    /// <summary>Opens the tool on a sketched bend with its values (the model tree's Edit).</summary>
    public void Edit(FeatureId id)
    {
        if(document.IsReadOnly||document.IsClosingRequested)return;
        if(!document.Session.Snapshot.Features.TryGetValue(id,out var feature)||feature.Recipe is not SheetMetalSketchedBendRecipe recipe)return;
        if(IsActive)Close();
        if(!Prepare())return;
        Load(id,recipe.Sketch,recipe.FixedPoint,recipe.AngleDegrees,recipe.Direction==SheetMetalBendDirection.Down,recipe.Position,recipe.BendRadius,recipe.KFactor,feature.Name);
        IsActive=true;
        Running=RunGuardedAsync();
    }
    /// <summary>Whatever else has the view gives way; false when the document cannot be edited now.</summary>
    private bool Prepare()
    {
        if(document.RefuseEdit())return false;
        if(document.IsViewportSketching)document.CancelViewportSketch();
        if(document.ModelingMode!=CadModelingMode.None)document.CancelModeling();
        document.AssemblyConstraints.CancelPick();
        if(document.IsInsertingComponent)document.ComponentInsertion.Stop();
        if(document.IsDatumToolActive)document.DatumTool.Stop();
        if(document.Session.IsRolledBack){document.ToolStatus=Strings.HistoryEditRequiresEnd;return false;}
        return true;
    }
    private void Load(FeatureId? id,SketchId? sketchId,Point2d? at,double degrees,bool down,SheetMetalBendPosition position,double radius,double k,string text)
    {
        loading=true;
        try
        {
            Editing=id;Sketch=sketchId;Body=null;FixedPoint=at;Angle=degrees;Flip=down;LoadPositions(position);BendRadius=radius;KFactor=k;Name=text;Status="";
        }
        finally{loading=false;}
        NotifyShown();
    }
    private async Task RunGuardedAsync()
    {
        try{await RunAsync();}
        catch(Exception ex){document.Report(ex);}
        finally{Close();}
    }
    private async Task RunAsync()
    {
        while(IsActive&&!document.IsDetached)
        {
            var pick=await document.PickModelAsync(TopologyKind.Face,PickHint);
            // Esc, Enter, or another command that took the view: the tool ends.
            if(pick is null||!IsActive)break;
            TakePick(pick);
        }
    }
    /// <summary>Ends the tool without bending (Esc, another command).</summary>
    public void Stop()
    {
        if(!IsActive)return;
        Close();
    }
    private void Close()
    {
        if(!IsActive)return;
        IsActive=false;
        if(document.IsModelPickPending)document.CancelModelPick();
    }
    partial void OnIsActiveChanged(bool value)=>document.RaiseSketchedBend();
    /// <summary>Esc ends the tool, Enter bends (the main window hands both keys over wherever the keyboard is).</summary>
    public bool HandleKey(bool enter)
    {
        if(!IsActive)return false;
        if(enter)_=ConfirmAsync();else Stop();
        return true;
    }

    /// <summary>
    /// A face clicked in the view: the sketch with straight lines on its plane (the one chosen, else the first by name) becomes the bend
    /// sketch, the click the fixed point, and for a new bend its body the body to bend, with that sheet's radius and K-factor.
    /// </summary>
    internal void TakePick(ModelPick pick)
    {
        var snapshot=document.Session.Snapshot;
        if(pick.LocalPoint is not {} at||!snapshot.Bodies.TryGetValue(pick.Body,out var picked))
        {Status=Label("SketchedBendOffSketchFace","Click the face the bend lines are drawn on, on the side that stays.");return;}
        if(Editing is {} id)
        {
            if(!snapshot.Features.TryGetValue(id,out var feature)||feature.PartId!=picked.PartId)
            {Status=Label("SketchedBendOffSketchFace","Click the face the bend lines are drawn on, on the side that stays.");return;}
        }
        else if(!SheetMetalFlatViewCommands.IsSheetMetal(snapshot,pick.Body))
        {Status=Label("SketchedBendNeedsSheetMetal","Click a face of a sheet-metal body.");return;}
        var onFace=snapshot.Sketches.Values.Where(s=>s.PartId==picked.PartId&&!SheetMetalSketchedBends.Lines(s).IsEmpty&&OnPlane(s.Plane,at))
            .OrderBy(s=>s.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
        var chosen=onFace.FirstOrDefault(s=>s.Id==Sketch)??(Editing is null?onFace.FirstOrDefault():null);
        if(chosen is null)
        {
            Status=Editing is not null?
                Label("SketchedBendOffSketchFace","Click the face the bend lines are drawn on, on the side that stays."):
                Label("SketchedBendNoSketchOnFace","No sketch with straight lines lies on that face: draw the bend lines in a sketch on the face first.");
            return;
        }
        var local=chosen.Plane.Inverse().Apply(at);
        loading=true;
        try
        {
            Sketch=chosen.Id;FixedPoint=new Point2d(local.X,local.Y);
            if(Editing is null&&Body!=pick.Body)
            {
                Body=pick.Body;
                if(SheetMetalSource.Defaults(snapshot,pick.Body) is {} sheet){BendRadius=sheet.BendRadius;KFactor=sheet.KFactor;}
            }
            Status="";
        }
        finally{loading=false;}
        NotifyShown();
    }
    private static bool OnPlane(RigidTransform3d plane,Vector3d point)=>Math.Abs(plane.Inverse().Apply(point).Z)<=1e-3;
    /// <summary>The sketch selected in the model tree is taken for a new bend when it has straight lines; the side that stays is then clicked anew.</summary>
    private void TakeSelectedSketch()
    {
        if(!IsActive||Editing is not null||document.SelectedSketchId is not {} id||id==Sketch)return;
        var snapshot=document.Session.Snapshot;
        if(!snapshot.Sketches.TryGetValue(id,out var chosen))return;
        if(SheetMetalSketchedBends.Lines(chosen).IsEmpty)
        {Status=Label("SketchedBendNeedsSketch","Choose the bend lines first: select their sketch in the model tree, or click the face they are drawn on.");return;}
        loading=true;
        try{Sketch=id;FixedPoint=null;Body=null;Status=Label("SketchedBendNeedsFixedSide","Click the side of the wall that stays.");}
        finally{loading=false;}
        NotifyShown();
    }
    private void NotifyShown()
    {
        foreach(var property in new[]{nameof(Title),nameof(SketchText),nameof(BodyText),nameof(ShowsBody),nameof(FixedText),nameof(ShowsName)})OnPropertyChanged(property);
    }
    partial void OnEditingChanged(FeatureId? value){if(!loading)NotifyShown();}

    /// <summary>Enter: the bend is made (or the edited one changed), one undo step, and the tool ends; what is missing or refused is said.</summary>
    [RelayCommand] private async Task ConfirmAsync()
    {
        if(!IsActive)return;
        var snapshot=document.Session.Snapshot;
        if(Sketch is not {} sketchId||!snapshot.Sketches.TryGetValue(sketchId,out var chosen))
        {Status=Label("SketchedBendNeedsSketch","Choose the bend lines first: select their sketch in the model tree, or click the face they are drawn on.");return;}
        if(FixedPoint is not {} at){Status=Label("SketchedBendNeedsFixedSide","Click the side of the wall that stays.");return;}
        if(document.IsReadOnly||document.IsClosingRequested||document.RefuseEdit())return;
        var direction=Flip?SheetMetalBendDirection.Down:SheetMetalBendDirection.Up;var position=SelectedPosition?.Position??SheetMetalBendPosition.BendCenterline;
        try
        {
            if(Editing is {} id)
            {
                if(!snapshot.Features.TryGetValue(id,out var feature)||feature.Recipe is not SheetMetalSketchedBendRecipe old){Close();return;}
                var recipe=(old with{Sketch=sketchId,FixedPoint=at,AngleDegrees=Angle,Direction=direction,Position=position,BendRadius=BendRadius,KFactor=KFactor}).Refresh(snapshot);
                recipe.Validate();
                await document.Session.ExecuteAsync(new RecomputeCommand(id,recipe));
                document.ToolStatus=string.Format(CultureInfo.CurrentCulture,Label("SketchedBendChangedFormat","{0} changed."),feature.Name);
            }
            else
            {
                if(Body is not {} bodyId||!snapshot.Bodies.TryGetValue(bodyId,out var source)||source.Producer is not {} producer||!snapshot.Features.TryGetValue(producer,out var made))
                {Status=Label("SketchedBendNoBody","The sketch's part has no sheet-metal body to bend.");return;}
                var recipe=new SheetMetalSketchedBendRecipe(made.Result,sketchId,chosen.Plane,SheetMetalSketchedBends.Lines(chosen),at,Angle,direction,position,BendRadius,KFactor);
                var text=Name.Trim() is {Length:>0} typed?typed:NextName(snapshot);
                await document.Session.ExecuteAsync(new AddSheetMetalSketchedBendCommand(bodyId,recipe,text));
                document.ToolStatus=string.Format(CultureInfo.CurrentCulture,Label("SketchedBendMadeFormat","{0} made."),text);
            }
            Close();
        }
        catch(Exception ex){Status=CadMessageText.Of(ex);document.Report(ex);}
    }
    private static string NextName(DocumentSnapshot snapshot)
    {
        var format=Label("SketchedBendNameFormat","Sketched bend {0}");
        var names=snapshot.Features.Values.Select(f=>f.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        for(int n=snapshot.Features.Values.Count(f=>f.Recipe is SheetMetalSketchedBendRecipe)+1;;n++)
        {var candidate=string.Format(CultureInfo.CurrentCulture,format,n);if(!names.Contains(candidate))return candidate;}
    }

    private void LoadPositions(SheetMetalBendPosition? keep)
    {
        var position=keep??SelectedPosition?.Position??SheetMetalBendPosition.BendCenterline;
        Positions.Clear();
        foreach(var (p,key,text) in new[]{(SheetMetalBendPosition.BendCenterline,"SketchedBendPositionCenterline","Bend centre line"),
                    (SheetMetalBendPosition.MaterialInside,"SketchedBendPositionMaterialInside","Material inside"),
                    (SheetMetalBendPosition.MaterialOutside,"SketchedBendPositionMaterialOutside","Material outside"),
                    (SheetMetalBendPosition.BendOutside,"SketchedBendPositionBendOutside","Bend outside")})
            Positions.Add(new(p,Label(key,text)));
        SelectedPosition=Positions.FirstOrDefault(p=>p.Position==position)??Positions[0];
    }
    private void OnDocumentProperty(object? sender,PropertyChangedEventArgs e)
    {
        if(!IsActive)return;
        // A sketch selected in the model tree while the tool runs is the bend sketch.
        if(e.PropertyName==nameof(CadDocumentViewModel.SelectedSketchId)){TakeSelectedSketch();return;}
        // A tool, an editor or a sketch drawn in the view takes the view's clicks: the tool ends (as the datum tool does).
        if(e.PropertyName is nameof(CadDocumentViewModel.ModelingMode) or nameof(CadDocumentViewModel.IsLockedByEditor) or
               nameof(CadDocumentViewModel.IsViewportConstructing) or nameof(CadDocumentViewModel.IsReadOnly) or nameof(CadDocumentViewModel.IsClosingRequested) or
               nameof(CadDocumentViewModel.IsInsertingComponent) or nameof(CadDocumentViewModel.IsDatumToolActive)&&
           (document.ModelingMode!=CadModelingMode.None||document.IsLockedByEditor||document.IsViewportConstructing||document.IsReadOnly||document.IsClosingRequested||
            document.IsInsertingComponent||document.IsDatumToolActive))Stop();
    }
}
