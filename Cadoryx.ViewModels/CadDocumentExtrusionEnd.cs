using System.Collections.ObjectModel;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Strings = Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.ViewModels;

/// <summary>One end condition of the extrusion tool: its key and its name in the interface language.</summary>
public sealed record ExtrusionEndChoice(string Key,string Label);
/// <summary>A datum plane an extrusion can stop at.</summary>
public sealed record ExtrusionDatumChoice(Guid Id,string Label);

/// <summary>
/// The end conditions of the extrusion tool (2026-12-09, from the comparison with other CAD): the tool's own form had only a blind
/// depth, and "up to a face", "up to a point", both directions or through all were in the separate extrusion editor, where the face was
/// chosen from a list of "#topology index" entries and a point or plane was typed as coordinates. Now the form offers them all, the face
/// or point is clicked on the model in the main view, a datum plane is chosen by its name, and an extrusion added to or cut from a
/// body is one feature (as SOLIDWORKS' boss and cut extrudes and FreeCAD's pad and pocket are) instead of a body and a Boolean.
/// </summary>
public partial class CadDocumentViewModel
{
    private static string Text(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
    /// <summary>The end conditions that fit the chosen result: through all only cuts, up to next needs a body to add to or cut from.</summary>
    public IReadOnlyList<ExtrusionEndChoice> ExtrusionEnds=>
    [
        new("Blind",Text("ExtrusionEndBlind","Blind")),
        new("Symmetric",Text("ExtrusionEndSymmetric","Mid-plane")),
        new("TwoSides",Text("ExtrusionEndTwoSides","Two directions")),
        ..SketchFeatureResult=="Cut"?new[]{new ExtrusionEndChoice("Through",Text("ExtrusionEndThrough","Through all"))}:[],
        ..SketchFeatureResult!="NewBody"?new[]{new ExtrusionEndChoice("Next",Text("ExtrusionEndNext","Up to next"))}:[],
        new("Face",Text("ExtrusionEndFace","Up to face")),
        new("Point",Text("ExtrusionEndPoint","Up to point")),
        ..ExtrusionDatums.Count>0?new[]{new ExtrusionEndChoice("Plane",Text("ExtrusionEndPlane","Up to datum plane"))}:[],
    ];
    /// <summary>"Blind", "Symmetric", "TwoSides", "Through", "Next", "Face", "Point" or "Plane".</summary>
    [ObservableProperty] private string extrusionEnd="Blind";
    /// <summary>The depth of the second direction of a two-direction extrusion, in mm.</summary>
    [ObservableProperty] private double extrusionBackward=10;
    /// <summary>The extrusion goes the other way (against the sketch's normal).</summary>
    [ObservableProperty] private bool extrusionReversed;
    /// <summary>The datum plane an "up to datum plane" extrusion stops at.</summary>
    [ObservableProperty] private ExtrusionDatumChoice? selectedExtrusionDatum;
    public ObservableCollection<ExtrusionDatumChoice> ExtrusionDatums {get;}=[];
    private ExactPlanarLimit? extrusionLimitFace;
    private Vector3d? extrusionLimitPoint;
    /// <summary>What the face or point of an "up to" extrusion is, or a hint to click one.</summary>
    [ObservableProperty] private string extrusionLimitText=string.Empty;

    public bool IsExtrudeTool=>ToolKind=="Extrude";
    /// <summary>The depth box: only for the depths that are a distance (blind, mid-plane, two directions).</summary>
    public bool UsesExtrusionDistance=>!IsExtrudeTool||ExtrusionEnd is "Blind" or "Symmetric" or "TwoSides";
    public bool UsesExtrusionBackward=>IsExtrudeTool&&ExtrusionEnd=="TwoSides";
    public bool CanReverseExtrusion=>IsExtrudeTool&&ExtrusionEnd is not ("Symmetric" or "TwoSides");
    public bool UsesExtrusionLimitPick=>IsExtrudeTool&&ExtrusionEnd is "Face" or "Point";
    public bool UsesExtrusionDatum=>IsExtrudeTool&&ExtrusionEnd=="Plane";
    /// <summary>Draft and thin wall are features made after a blind extrusion; they are offered only with a blind depth.</summary>
    public bool CanUseExtrusionExtras=>IsExtrudeTool&&ExtrusionEnd=="Blind"&&!ExtrusionReversed;

    private void NotifyExtrusionEndChanged()
    {
        foreach(var name in new[]{nameof(IsExtrudeTool),nameof(UsesExtrusionDistance),nameof(UsesExtrusionBackward),nameof(CanReverseExtrusion),nameof(UsesExtrusionLimitPick),nameof(UsesExtrusionDatum),nameof(CanUseExtrusionExtras),nameof(HasSizeZ),nameof(SizeZLabel)})
            OnPropertyChanged(name);
    }
    partial void OnExtrusionEndChanged(string value)
    {
        NotifyExtrusionEndChanged();
        // A draft or thin wall follows a blind extrusion only; another end drops them rather than keeping values it hides.
        if(value!="Blind"){ExtrusionDraftDegrees=0;ExtrusionThinWall=0;}
        if(value is not ("Face" or "Point")){extrusionLimitFace=null;extrusionLimitPoint=null;}
        if(value=="Plane"&&SelectedExtrusionDatum is null)SelectedExtrusionDatum=ExtrusionDatums.FirstOrDefault();
        ExtrusionLimitText=value=="Face"?(extrusionLimitFace is null?Text("ExtrusionPickFaceHint","Click the face to stop at."):ExtrusionLimitText):
            value=="Point"?(extrusionLimitPoint is null?Text("ExtrusionPickPointHint","Click the point to stop at."):ExtrusionLimitText):string.Empty;
        // A changed value is previewed by itself (2026-12-05); an end that still needs its face or point waits for the click in the
        // view, which a drawing in progress would take for itself.
        InvalidatePreview();
        if(ModelingMode==CadModelingMode.Tool&&value is "Face" or "Point"&&extrusionLimitFace is null&&extrusionLimitPoint is null&&!IsReadOnly)
        {UseTypedValues();_=PickExtrusionLimitCommand.ExecuteAsync(null);}
    }
    partial void OnExtrusionBackwardChanged(double value)=>InvalidatePreview();
    partial void OnExtrusionReversedChanged(bool value){OnPropertyChanged(nameof(CanUseExtrusionExtras));if(value){ExtrusionDraftDegrees=0;ExtrusionThinWall=0;}InvalidatePreview();}
    partial void OnSelectedExtrusionDatumChanged(ExtrusionDatumChoice? value)=>InvalidatePreview();
    partial void OnSketchFeatureResultChanged(string value)
    {
        InvalidatePreview();OnPropertyChanged(nameof(ExtrusionEnds));
        if(!ExtrusionEnds.Any(e=>e.Key==ExtrusionEnd))ExtrusionEnd="Blind";
    }

    /// <summary>A new tool starts blind, in the sketch's direction, with the target part's datum planes to choose from.</summary>
    private void ResetExtrusionEnd()
    {
        extrusionLimitFace=null;extrusionLimitPoint=null;ExtrusionLimitText=string.Empty;
        ExtrusionEnd="Blind";ExtrusionReversed=false;RefreshExtrusionDatums();
    }
    private void RefreshExtrusionDatums()
    {
        var selected=SelectedExtrusionDatum?.Id;ExtrusionDatums.Clear();
        foreach(var plane in Session.Snapshot.Datums.Planes.Values.Where(p=>p.PartId==SelectedTargetPart&&!p.IsStale).OrderBy(p=>p.Name))
            ExtrusionDatums.Add(new(plane.Id,plane.Name));
        SelectedExtrusionDatum=ExtrusionDatums.FirstOrDefault(d=>d.Id==selected);
        OnPropertyChanged(nameof(ExtrusionEnds));
    }

    /// <summary>
    /// Clicks the face (up to face) or the point (up to point) on the model in the main view. Faces must be planar: the extrusion stops
    /// on the face's plane, as in the extrusion editor; the point is the clicked point on a face or edge, and the extrusion stops on the
    /// plane through it, square to the extrusion.
    /// </summary>
    [RelayCommand] private async Task PickExtrusionLimitAsync()
    {
        if(ExtrusionEnd is not ("Face" or "Point")||IsReadOnly)return;
        bool face=ExtrusionEnd=="Face";
        var pick=await PickModelAsync(face?TopologyKind.Face:TopologyKind.Edge,face?Text("ExtrusionPickFaceHint","Click the face to stop at."):Text("ExtrusionPickPointHint","Click the point to stop at."));
        if(pick is null||IsDetached)return;
        try
        {
            if(!face)
            {
                var raw=pick.LocalPoint??throw new CadValidationException(Text("ExtrusionPickPointHint","Click the point to stop at."));
                var p=new Vector3d(PickedFrames.Clicked(raw.X,SnapToGrid,GridSpacingMm),PickedFrames.Clicked(raw.Y,SnapToGrid,GridSpacingMm),PickedFrames.Clicked(raw.Z,SnapToGrid,GridSpacingMm));
                extrusionLimitPoint=p;
                ExtrusionLimitText=string.Format(Text("ExtrusionLimitPointText","Point ({0:0.###}, {1:0.###}, {2:0.###}) mm"),p.X,p.Y,p.Z);
            }
            else
            {
                var resolver=kernel as IExtrusionLimitResolver??throw new CadValidationException(Strings.UnsupportedFeatureEdit);
                using var capture=Session.Capture();var snapshot=capture.Snapshot;
                var faces=await resolver.EnumeratePlanarLimitsAsync(snapshot,Session.Assets);
                var producer=snapshot.Bodies.TryGetValue(pick.Body,out var body)?body.Producer:null;
                var match=faces.FirstOrDefault(f=>f.Selection.FeatureId==producer&&f.Selection.FullTopologyIndex==pick.Index)
                    ??throw new CadValidationException(Text("ExtrusionFaceNotPlanar","Pick a flat face: the extrusion stops on the face's plane."));
                extrusionLimitFace=match;
                ExtrusionLimitText=string.Format(Text("ExtrusionLimitFaceText","Face of {0}"),snapshot.Features[match.Selection.FeatureId].Name);
            }
            UseTypedValues();InvalidatePreview();await PreviewChangedValuesAsync();
        }
        catch(Exception error){ToolStatus=CadMessageText.Of(error);}
    }

    /// <summary>
    /// The options of the extrusion being made or edited, or null for a plain blind extrusion of a new body (as before). Operation and
    /// source are given by the caller: a new body, or the body added to or cut from.
    /// </summary>
    private ExtrusionOptions? ExtrusionEndOptions(ExtrusionOperation operation,GeometryAssetRef? source)
    {
        var side=ExtrusionEnd switch{"Symmetric"=>ExtrusionSide.Symmetric,"TwoSides"=>ExtrusionSide.TwoSides,_=>ExtrusionReversed?ExtrusionSide.Negative:ExtrusionSide.Positive};
        if(ExtrusionEnd=="Blind"&&side==ExtrusionSide.Positive&&operation==ExtrusionOperation.NewBody)return null;
        switch(ExtrusionEnd)
        {
            case "Blind" or "Symmetric":return new(side,0,operation,source);
            case "TwoSides":
                if(!(ExtrusionBackward>1e-6&&ExtrusionBackward<=1_000_000))throw new CadValidationException(Text("ExtrusionBackwardInvalid","Enter the depth of the second direction."));
                return new(side,ExtrusionBackward,operation,source);
            case "Through":return new(side,0,operation,source,ExtrusionTermination.Through);
            case "Next":return new(side,0,operation,source,ExtrusionTermination.Next);
            case "Face":
                var face=extrusionLimitFace??throw new CadValidationException(Text("ExtrusionPickFaceHint","Click the face to stop at."));
                return new(side,0,operation,source,ExtrusionTermination.PlanarFace,LimitFace:face.Selection,LimitGeometry:face.Geometry);
            case "Point":
                var point=extrusionLimitPoint??throw new CadValidationException(Text("ExtrusionPickPointHint","Click the point to stop at."));
                return new(side,0,operation,source,ExtrusionTermination.Vertex,RigidTransform3d.Translate(point.X,point.Y,point.Z));
            case "Plane":
                var id=SelectedExtrusionDatum?.Id??throw new CadValidationException(Text("ExtrusionChooseDatum","Choose the datum plane to stop at."));
                var plane=Session.Snapshot.Datums.Planes[id];
                return new(side,0,operation,source,ExtrusionTermination.Plane,plane.Frame,plane.Id,plane.Revision);
            default:throw new CadValidationException(Strings.UnsupportedFeatureEdit);
        }
    }

    /// <summary>Whether the tool form can show and edit these options; others stay with the extrusion editor.</summary>
    private static bool FormCanEdit(ExtrusionOptions options)=>options.FromSurface is null&&options.SupportFace is null&&
        options.Termination is not ExtrusionTermination.FiniteSurface&&options.BackwardTermination==ExtrusionTermination.Distance&&options.BackwardLimit is null&&
        !(options.Termination==ExtrusionTermination.Plane&&options.Datum is null)&&
        !(options.Side==ExtrusionSide.TwoSides&&options.Termination!=ExtrusionTermination.Distance)&&
        !(options.Side==ExtrusionSide.Symmetric&&options.Termination!=ExtrusionTermination.Distance);

    /// <summary>Puts a feature's options into the form (see <see cref="FormCanEdit"/>).</summary>
    private void LoadExtrusionEnd(ExtrusionOptions? options)
    {
        RefreshExtrusionDatums();extrusionLimitFace=null;extrusionLimitPoint=null;
        if(options is null){ExtrusionEnd="Blind";ExtrusionReversed=false;SketchFeatureResult="NewBody";return;}
        SketchFeatureResult=options.Operation switch{ExtrusionOperation.Fuse=>"Add",ExtrusionOperation.Cut=>"Cut",_=>"NewBody"};
        ExtrusionReversed=options.Side==ExtrusionSide.Negative;
        if(options.LimitFace is {} face&&options.LimitGeometry is {} geometry)
        {
            extrusionLimitFace=new(face,geometry);
            ExtrusionLimitText=string.Format(Text("ExtrusionLimitFaceText","Face of {0}"),Session.Snapshot.Features.TryGetValue(face.FeatureId,out var owner)?owner.Name:"?");
        }
        if(options.Termination==ExtrusionTermination.Vertex&&options.LimitPlane is {} at)
        {
            extrusionLimitPoint=at.Translation;
            ExtrusionLimitText=string.Format(Text("ExtrusionLimitPointText","Point ({0:0.###}, {1:0.###}, {2:0.###}) mm"),at.Translation.X,at.Translation.Y,at.Translation.Z);
        }
        if(options.Datum is {} datum)SelectedExtrusionDatum=ExtrusionDatums.FirstOrDefault(d=>d.Id==datum);
        if(options.Side==ExtrusionSide.TwoSides)ExtrusionBackward=options.Backward;
        ExtrusionEnd=options.Side switch
        {
            ExtrusionSide.Symmetric=>"Symmetric",ExtrusionSide.TwoSides=>"TwoSides",
            _=>options.Termination switch
            {
                ExtrusionTermination.Through=>"Through",ExtrusionTermination.Next=>"Next",ExtrusionTermination.PlanarFace=>"Face",
                ExtrusionTermination.Vertex=>"Point",ExtrusionTermination.Plane=>"Plane",_=>"Blind"
            }
        };
    }

    /// <summary>
    /// The body an extrusion or revolution is added to or cut from: the one selected, or with nothing selected the only solid of the part
    /// the shape is made in (2026-12-06: the cut failed, and the body could not be selected while the tool was at work). While the history
    /// is rolled back it is a body shown at the rollback bar (2026-12-14: the body at the end was taken, which the insertion at the bar
    /// refused, so a feature added to or cut from a body could not be inserted there, in series or not).
    /// </summary>
    private BodyId ResultTargetBody()
    {
        var bodies=Selection.Items.Select(i=>i.BodyId).Distinct().ToArray();
        var shown=Session.DisplaySnapshot;
        var parts=shown.Definitions.Values.OfType<PartDefinition>().Select(p=>p.Id).Take(2).ToArray();
        if(bodies.Length==0&&(SelectedTargetPart??(parts.Length==1?parts[0]:null)) is {} part)
        {
            var only=shown.Bodies.Values.Where(b=>b.PartId==part&&b.Geometry.Kind==BodyKind.Solid).Select(b=>b.Id).Take(2).ToArray();
            if(only.Length==1)bodies=only;
        }
        if(bodies.Length!=1)throw new CadValidationException(Text("FeatureResultNeedsBody","Select the one body to add to or cut from."));
        return bodies[0];
    }

    /// <summary>
    /// The extrusion as one command when it is one feature: with an end condition other than a blind depth, or added to or cut from a
    /// body without a draft or thin wall after it. Null leaves the extrusion to the body-and-Boolean path (a draft or thin wall of the
    /// extruded solid before it is added or cut).
    /// </summary>
    private ICadDocumentCommand? SingleExtrusionCommand(ExtrudeRecipe recipe)
    {
        bool extras=Math.Abs(ExtrusionDraftDegrees)>1e-9||ExtrusionThinWall>0;
        if(SketchFeatureResult=="NewBody")
        {
            var options=ExtrusionEndOptions(ExtrusionOperation.NewBody,null);
            if(options is null)return null;
            if(extras)throw new CadValidationException(Text("ExtrusionExtrasNeedBlind","Draft and thin wall go with a blind depth in the sketch's direction."));
            var part=SelectedTargetPart;
            return new AddBodyCommand(recipe with{Options=part is {} p?options.Refresh(Session.Snapshot,p):options},ObjectName,part,SelectedCreationLayer,SelectedCreationMaterial,
                UseLinkedSketch?CurrentSketchSource():null);
        }
        if(extras)
        {
            if(ExtrusionEnd!="Blind"||ExtrusionReversed)throw new CadValidationException(Text("ExtrusionExtrasNeedBlind","Draft and thin wall go with a blind depth in the sketch's direction."));
            return null;
        }
        var target=Session.Snapshot.Bodies[ResultTargetBody()];
        var operation=SketchFeatureResult=="Cut"?ExtrusionOperation.Cut:ExtrusionOperation.Fuse;
        var made=ExtrusionEndOptions(operation,target.Geometry)!;
        return new AddExtrusionCommand(recipe with{Options=made.Refresh(Session.Snapshot,target.PartId)},ObjectName,target.PartId,target.Id,
            UseLinkedSketch?CurrentSketchSource():null);
    }

    /// <summary>
    /// The options of an extrusion feature being edited in the form: its source stays, its end is the form's, and one added to or cut from a
    /// body takes the form's choice of the two (P11, 2026-12-09). Between that and a body of its own it cannot change: the inputs differ.
    /// </summary>
    private ExtrusionOptions? EditedExtrusionOptions(FeatureDefinition feature)
    {
        var old=(feature.Recipe as ExtrudeRecipe)?.Options;
        var operation=old?.Operation??ExtrusionOperation.NewBody;
        if((operation==ExtrusionOperation.NewBody)!=(SketchFeatureResult=="NewBody"))
            throw CadMessage.Failure("Commands.ChangingExtrusionOperationRequires","An extrusion that makes its own body and one added to or cut from a body are different features: delete it and make the other.");
        if(operation!=ExtrusionOperation.NewBody)operation=SketchFeatureResult=="Cut"?ExtrusionOperation.Cut:ExtrusionOperation.Fuse;
        var source=operation==ExtrusionOperation.NewBody?null:Session.Snapshot.Features[feature.Inputs.Single()].Result;
        var options=ExtrusionEndOptions(operation,source);
        return options is null?null:options.Refresh(Session.Snapshot,feature.PartId);
    }
}
