using System.Collections.Immutable;
using System.Globalization;
using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Strings = Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.ViewModels;

/// <summary>The names of the forming tools in the interface language.</summary>
public static class SheetMetalFormText
{
    public static string Tool(SheetMetalFormTool tool)=>tool switch
    {
        SheetMetalFormTool.Dimple=>Strings.SheetMetalFormDimple,
        SheetMetalFormTool.ExtrudedHole=>Strings.SheetMetalFormExtrudedHole,
        SheetMetalFormTool.Louver=>Strings.SheetMetalFormLouver,
        SheetMetalFormTool.LancedBridge=>Strings.SheetMetalFormLancedBridge,
        _=>Strings.SheetMetalForm
    };
}

/// <summary>
/// The forming tool (2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): its values are in the tool form of the Properties panel
/// while it runs, as a helix's are; the tool (dimple, extruded hole, louver, lanced bridge), up or down, its sizes, the bend radius and
/// K-factor (from the sheet the face belongs to) and the angle it is turned by about the face's normal. The first click in the main view
/// picks a flat face of a sheet-metal body and places a form there; every further click on that face adds one, a click on a form removes
/// it, a click on another face starts again there. Each change is previewed; Enter keeps the forms as one feature, Esc gives them up. A
/// forming tool in the tree opens here again with its face and points.
/// </summary>
public partial class CadDocumentViewModel
{
    public const string SheetMetalFormKind="SheetMetalForm";
    public bool IsSheetMetalFormTool=>ToolKind==SheetMetalFormKind;
    /// <summary>The position boxes and the part, layer and material a new body goes to: a forming tool has none, it changes the body it is placed on.</summary>
    public bool UsesBodyPlacement=>!IsSheetMetalFormTool;
    public IReadOnlyList<ExtrusionEndChoice> SheetMetalFormTools=>
        [..Enum.GetValues<SheetMetalFormTool>().Select(t=>new ExtrusionEndChoice(t.ToString(),SheetMetalFormText.Tool(t)))];
    public IReadOnlyList<ExtrusionEndChoice> SheetMetalFormDirections=>
        [new(nameof(SheetMetalBendDirection.Up),Strings.SheetMetalFormUp),new(nameof(SheetMetalBendDirection.Down),Strings.SheetMetalFormDown)];
    /// <summary>The name of a <see cref="Cadoryx.Db.Features.SheetMetalFormTool"/>.</summary>
    [ObservableProperty] private string sheetMetalFormTool=nameof(Cadoryx.Db.Features.SheetMetalFormTool.Dimple);
    /// <summary>"Up" or "Down".</summary>
    [ObservableProperty] private string sheetMetalFormDirection=nameof(SheetMetalBendDirection.Up);
    [ObservableProperty] private double sheetMetalFormDiameter=20;
    [ObservableProperty] private double sheetMetalFormHeight=4;
    [ObservableProperty] private double sheetMetalFormDraftAngle=15;
    [ObservableProperty] private double sheetMetalFormDieRadius=1;
    [ObservableProperty] private double sheetMetalFormPunchRadius=2;
    [ObservableProperty] private double sheetMetalFormLength=30;
    [ObservableProperty] private double sheetMetalFormWidth=12;
    [ObservableProperty] private double sheetMetalFormBendRadius=1;
    [ObservableProperty] private double sheetMetalFormKFactor=.44;
    [ObservableProperty] private double sheetMetalFormAngle;
    /// <summary>The face and the places the forms are at, said in words.</summary>
    [ObservableProperty] private string sheetMetalFormPlacementText=string.Empty;
    private bool loadingSheetMetalForm;
    // The face picked: the body it is on, the face's frame in the body's coordinates (z its outward normal), the sheet's thickness there,
    // the geometry the forms are made on, and the places in the face's frame.
    private BodyId? sheetMetalFormBody;
    private RigidTransform3d sheetMetalFormPlane=RigidTransform3d.Identity;
    private double sheetMetalFormThickness;
    private GeometryAssetRef? sheetMetalFormSource;
    private readonly List<Point2d> sheetMetalFormPoints=[];
    private int sheetMetalFormPickRun;
    /// <summary>The places of the forms on the picked face, in its frame.</summary>
    public IReadOnlyList<Point2d> SheetMetalFormPoints=>sheetMetalFormPoints;
    public bool HasSheetMetalFormFace=>sheetMetalFormSource is not null;

    private SheetMetalFormTool FormTool=>Enum.TryParse<SheetMetalFormTool>(SheetMetalFormTool,out var tool)?tool:Cadoryx.Db.Features.SheetMetalFormTool.Dimple;
    private bool FormUses(string value)=>IsSheetMetalFormTool&&SheetMetalFormRecipe.Uses(FormTool,value);
    public bool UsesSheetMetalFormDiameter=>FormUses("Diameter");
    public bool UsesSheetMetalFormDraft=>FormUses("DraftAngle");
    public bool UsesSheetMetalFormDieRadius=>FormUses("DieRadius");
    public bool UsesSheetMetalFormPunchRadius=>FormUses("PunchRadius");
    public bool UsesSheetMetalFormLength=>FormUses("Length");
    public bool UsesSheetMetalFormWidth=>FormUses("Width");
    public string SheetMetalFormDiameterLabel=>FormTool==Cadoryx.Db.Features.SheetMetalFormTool.ExtrudedHole?Strings.SheetMetalFormHoleDiameter:Strings.SheetMetalFormMouthDiameter;
    public string SheetMetalFormHeightLabel=>FormTool switch
    {
        Cadoryx.Db.Features.SheetMetalFormTool.Dimple=>Strings.SheetMetalFormDepth,
        Cadoryx.Db.Features.SheetMetalFormTool.ExtrudedHole=>Strings.SheetMetalFormFlangeHeight,
        Cadoryx.Db.Features.SheetMetalFormTool.Louver=>Strings.SheetMetalFormOpeningHeight,
        _=>Strings.SheetMetalFormHeight
    };

    private void NotifySheetMetalFormChanged()
    {
        foreach(var name in new[]{nameof(IsSheetMetalFormTool),nameof(UsesBodyPlacement),nameof(UsesSheetMetalFormDiameter),nameof(UsesSheetMetalFormDraft),
            nameof(UsesSheetMetalFormDieRadius),nameof(UsesSheetMetalFormPunchRadius),nameof(UsesSheetMetalFormLength),nameof(UsesSheetMetalFormWidth),
            nameof(SheetMetalFormDiameterLabel),nameof(SheetMetalFormHeightLabel),nameof(HasSheetMetalFormFace)})OnPropertyChanged(name);
    }
    partial void OnSheetMetalFormToolChanged(string value){NotifySheetMetalFormChanged();SheetMetalFormChanged();}
    partial void OnSheetMetalFormDirectionChanged(string value)=>SheetMetalFormChanged();
    partial void OnSheetMetalFormDiameterChanged(double value)=>SheetMetalFormChanged();
    partial void OnSheetMetalFormHeightChanged(double value)=>SheetMetalFormChanged();
    partial void OnSheetMetalFormDraftAngleChanged(double value)=>SheetMetalFormChanged();
    partial void OnSheetMetalFormDieRadiusChanged(double value)=>SheetMetalFormChanged();
    partial void OnSheetMetalFormPunchRadiusChanged(double value)=>SheetMetalFormChanged();
    partial void OnSheetMetalFormLengthChanged(double value)=>SheetMetalFormChanged();
    partial void OnSheetMetalFormWidthChanged(double value)=>SheetMetalFormChanged();
    partial void OnSheetMetalFormBendRadiusChanged(double value)=>SheetMetalFormChanged();
    partial void OnSheetMetalFormKFactorChanged(double value)=>SheetMetalFormChanged();
    partial void OnSheetMetalFormAngleChanged(double value)=>SheetMetalFormChanged();
    private void SheetMetalFormChanged(){if(!loadingSheetMetalForm&&IsSheetMetalFormTool)InvalidatePreview();}
    // The picking goes on while the tool runs; it ends with the tool (Enter, Esc, another tool or editing another feature).
    partial void OnModelingModeChanged(CadModelingMode value){if(value!=CadModelingMode.Tool||!IsSheetMetalFormTool)StopSheetMetalFormPick();}

    /// <summary>A new forming tool: no face yet, the values it had last time, and the pick of the face begins.</summary>
    private void ResetSheetMetalForm()
    {
        loadingSheetMetalForm=true;
        try{sheetMetalFormBody=null;sheetMetalFormSource=null;sheetMetalFormPlane=RigidTransform3d.Identity;sheetMetalFormThickness=0;sheetMetalFormPoints.Clear();}
        finally{loadingSheetMetalForm=false;}
        UpdateSheetMetalFormText();NotifySheetMetalFormChanged();
        if(!IsSheetMetalFormTool)StopSheetMetalFormPick();
    }
    /// <summary>Puts a forming tool from the tree into the form: its values, its face and its places on the source the feature is made on.</summary>
    private void LoadSheetMetalForm(FeatureDefinition feature,SheetMetalFormRecipe form)
    {
        loadingSheetMetalForm=true;
        try
        {
            SheetMetalFormTool=form.Tool.ToString();SheetMetalFormDirection=form.Direction.ToString();
            SheetMetalFormDiameter=form.Diameter;SheetMetalFormHeight=form.Height;SheetMetalFormDraftAngle=ShownDegrees(form.DraftAngleRadians);
            SheetMetalFormDieRadius=form.DieRadius;SheetMetalFormPunchRadius=form.PunchRadius;SheetMetalFormLength=form.Length;SheetMetalFormWidth=form.Width;
            SheetMetalFormBendRadius=form.BendRadius;SheetMetalFormKFactor=form.KFactor;SheetMetalFormAngle=ShownDegrees(form.AngleRadians);
            sheetMetalFormBody=feature.OutputBodyId;sheetMetalFormPlane=form.Plane;
            sheetMetalFormSource=feature.Inputs.Length==1&&Session.Snapshot.Features.TryGetValue(feature.Inputs[0],out var input)?input.Result:form.Source;
            sheetMetalFormPoints.Clear();sheetMetalFormPoints.AddRange(form.Points);sheetMetalFormThickness=0;
        }
        finally{loadingSheetMetalForm=false;}
        UpdateSheetMetalFormText();NotifySheetMetalFormChanged();
    }

    /// <summary>The forms of the panel on the picked face.</summary>
    private SheetMetalFormRecipe SheetMetalFormFromForm()
    {
        if(sheetMetalFormSource is not {} source||sheetMetalFormPoints.Count==0)throw new CadValidationException(Strings.SheetMetalFormNeedsPoints);
        var tool=FormTool;double U(string name,double value)=>SheetMetalFormRecipe.Uses(tool,name)?value:0;
        return new SheetMetalFormRecipe(source,sheetMetalFormPlane,[..sheetMetalFormPoints],tool,
            Enum.TryParse<SheetMetalBendDirection>(SheetMetalFormDirection,out var direction)?direction:SheetMetalBendDirection.Up,
            SheetMetalFormAngle*Math.PI/180,U("Diameter",SheetMetalFormDiameter),SheetMetalFormHeight,U("DraftAngle",SheetMetalFormDraftAngle*Math.PI/180),
            U("DieRadius",SheetMetalFormDieRadius),U("PunchRadius",SheetMetalFormPunchRadius),U("Length",SheetMetalFormLength),U("Width",SheetMetalFormWidth),
            SheetMetalFormBendRadius,SheetMetalFormKFactor);
    }
    /// <summary>The command that adds the forms to the body they are placed on.</summary>
    private ICadDocumentCommand SheetMetalFormCommand(SheetMetalFormRecipe recipe)=>
        new Cadoryx.Commands.Features.AddSheetMetalFormCommand(sheetMetalFormBody??throw new CadValidationException(Strings.SheetMetalFormNeedsPoints),recipe,ObjectName);

    private void UpdateSheetMetalFormText()
    {
        SheetMetalFormPlacementText=sheetMetalFormSource is null||sheetMetalFormBody is not {} body?Strings.SheetMetalFormNoFace:
            string.Format(Strings.SheetMetalFormPlacedFormat,Session.Snapshot.Bodies.TryGetValue(body,out var value)?value.Name:"?",
                sheetMetalFormThickness>0?sheetMetalFormThickness.ToString("0.###",CultureInfo.CurrentCulture):"–",sheetMetalFormPoints.Count);
        OnPropertyChanged(nameof(SheetMetalFormPoints));OnPropertyChanged(nameof(HasSheetMetalFormFace));
    }

    /// <summary>Starts picking in the main view (again): each pick adds or removes a form until the tool ends.</summary>
    [RelayCommand] private void PickSheetMetalFormFace()
    {
        if(!IsSheetMetalFormTool||ModelingMode!=CadModelingMode.Tool||IsDetached)return;
        if(EditingFeature is null){sheetMetalFormSource=null;sheetMetalFormBody=null;sheetMetalFormPoints.Clear();UpdateSheetMetalFormText();InvalidatePreview();}
        StartSheetMetalFormPick();
    }
    /// <summary>Takes all the forms away; the face stays picked.</summary>
    [RelayCommand] private void ClearSheetMetalFormPoints()
    {
        if(!IsSheetMetalFormTool)return;
        sheetMetalFormPoints.Clear();UpdateSheetMetalFormText();InvalidatePreview();
    }
    private void StartSheetMetalFormPick()
    {
        if(!IsSheetMetalFormTool||ModelingMode!=CadModelingMode.Tool||IsDetached)return;
        _=PickSheetMetalFormLoopAsync(++sheetMetalFormPickRun);
    }
    private void StopSheetMetalFormPick()
    {
        bool picking=sheetMetalFormPicking;sheetMetalFormPickRun++;sheetMetalFormPicking=false;
        if(picking)CancelModelPick();
    }
    private bool sheetMetalFormPicking;
    private async Task PickSheetMetalFormLoopAsync(int run)
    {
        // Why the last click was refused stays in the status bar while the next click is awaited.
        string? refused=null;
        while(run==sheetMetalFormPickRun&&IsSheetMetalFormTool&&ModelingMode==CadModelingMode.Tool&&!IsDetached)
        {
            ModelPick? pick;
            sheetMetalFormPicking=true;
            try{pick=await PickModelAsync(TopologyKind.Face,refused??(sheetMetalFormSource is null?Strings.SheetMetalFormPickFaceHint:Strings.SheetMetalFormPickPointsHint));}
            finally{if(run==sheetMetalFormPickRun)sheetMetalFormPicking=false;}
            refused=null;
            // Esc, the end of the tool or another pick ended this one.
            if(pick is null||run!=sheetMetalFormPickRun||!IsSheetMetalFormTool||ModelingMode!=CadModelingMode.Tool)return;
            try{await TakeSheetMetalFormPickAsync(pick);}
            catch(StaleDocumentException){}
            catch(Exception error){refused=CadMessageText.Of(error);}
        }
    }

    /// <summary>
    /// A click in the main view: on a form, it is taken away; on the picked face (or the body made from it, at the face's level), a
    /// form is added there; elsewhere the face clicked is read (it must be a flat face of sheet metal) and the forms start again there.
    /// </summary>
    internal async Task TakeSheetMetalFormPickAsync(ModelPick pick)
    {
        var snapshot=Session.Snapshot;
        if(pick.LocalPoint is not {} at)throw new CadValidationException(Strings.SheetMetalFormNotSheetMetal);
        var inPlane=sheetMetalFormPlane.Inverse().Apply(at);
        // The view shows the preview while the tool works: its formed body is a new body of the preview, not of the document.
        bool previewBody=!snapshot.Bodies.ContainsKey(pick.Body)&&PreviewScene is {} preview&&preview.Items.Any(i=>i.BodyId==pick.Body);
        bool sameBody=sheetMetalFormSource is not null&&(pick.Body==sheetMetalFormBody||previewBody);
        if(sameBody&&FormAt(new(inPlane.X,inPlane.Y)) is int index)
        {
            sheetMetalFormPoints.RemoveAt(index);UpdateSheetMetalFormText();InvalidatePreview();await PreviewChangedValuesAsync();return;
        }
        if(sameBody&&Math.Abs(inPlane.Z)<=1e-4)
        {
            sheetMetalFormPoints.Add(new(PickedFrames.Clicked(inPlane.X,SnapToGrid,GridSpacingMm),PickedFrames.Clicked(inPlane.Y,SnapToGrid,GridSpacingMm)));UpdateSheetMetalFormText();InvalidatePreview();await PreviewChangedValuesAsync();return;
        }
        if(!SheetMetalFlatViewCommands.IsSheetMetal(snapshot,pick.Body))throw new CadValidationException(Strings.SheetMetalFormNotSheetMetal);
        var reader=kernel as ISheetMetalFormFaceReader??throw new CadValidationException(Strings.SheetMetalFormNotSheetMetal);
        var body=snapshot.Bodies[pick.Body];
        var face=await reader.ReadFormFaceAsync(body.Geometry,pick.Index,pick.Fingerprint,Session.Assets);
        if(IsDetached||Session.Snapshot.StateId!=snapshot.StateId)throw new StaleDocumentException();
        var local=face.Plane.Inverse().Apply(at);
        loadingSheetMetalForm=true;
        try
        {
            sheetMetalFormBody=pick.Body;sheetMetalFormPlane=face.Plane;sheetMetalFormThickness=face.ThicknessMm;
            sheetMetalFormPoints.Clear();sheetMetalFormPoints.Add(new(PickedFrames.Clicked(local.X,SnapToGrid,GridSpacingMm),PickedFrames.Clicked(local.Y,SnapToGrid,GridSpacingMm)));
            // A new form takes the bend radius and K-factor of the sheet it is on; a form being edited keeps its own and its source.
            if(EditingFeature is null)
            {
                sheetMetalFormSource=body.Geometry;
                if(SheetMetalSource.Defaults(snapshot,pick.Body) is {} defaults){SheetMetalFormBendRadius=defaults.BendRadius;SheetMetalFormKFactor=defaults.KFactor;}
            }
            else if(snapshot.Features.TryGetValue(EditingFeature.Value,out var editing)&&editing.Inputs.Length==1&&snapshot.Features.TryGetValue(editing.Inputs[0],out var input))
                sheetMetalFormSource=input.Result;
        }
        finally{loadingSheetMetalForm=false;}
        UpdateSheetMetalFormText();NotifySheetMetalFormChanged();InvalidatePreview();await PreviewChangedValuesAsync();
    }

    /// <summary>The form whose footprint holds the point, or null; without a shape for the values, the form within 3 mm. A form
    /// reopened from the tree has no measured thickness: its footprint is taken for a thin sheet.</summary>
    private int? FormAt(Point2d point)
    {
        FormShape? shape=null;
        try{shape=SheetMetalForms.Shape(SheetMetalFormFromForm(),sheetMetalFormThickness>0?sheetMetalFormThickness:.1);}
        catch(Exception){shape=null;}
        double angle=SheetMetalFormAngle*Math.PI/180,c=Math.Cos(angle),s=Math.Sin(angle);
        for(int i=0;i<sheetMetalFormPoints.Count;i++)
        {
            double dx=point.X-sheetMetalFormPoints[i].X,dy=point.Y-sheetMetalFormPoints[i].Y;
            bool inside=shape is null?double.Hypot(dx,dy)<=3:shape.Round?double.Hypot(dx,dy)<=shape.HalfX:
                Math.Abs(dx*c+dy*s)<=shape.HalfX&&Math.Abs(-dx*s+dy*c)<=shape.HalfY;
            if(inside)return i;
        }
        return null;
    }
}
