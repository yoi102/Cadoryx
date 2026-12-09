using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Strings = Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.ViewModels;

/// <summary>
/// The ends of the revolve tool (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, 2026-12-09), as the extrusion tool has them: an angle in the
/// sketch's direction or reversed, half the angle each way (mid-plane), a second angle the other way (two directions), or up to a flat face
/// or a vertex clicked on the model in the main view, where the revolution stops at the angle at which its profile's plane passes through
/// the vertex or lies in the face's plane. The revolution, its end and the face or vertex are all in the same form; an "up to" end turns
/// one way only.
/// </summary>
public partial class CadDocumentViewModel
{
    /// <summary>The ends of a revolution: by its angle, mid-plane, two directions, up to a face or up to a vertex.</summary>
    public IReadOnlyList<ExtrusionEndChoice> RevolveEndChoices=>
    [
        new("Angle",Text("RevolveEndAngle","Angle")),
        new("Symmetric",Text("ExtrusionEndSymmetric","Mid-plane")),
        new("TwoSides",Text("ExtrusionEndTwoSides","Two directions")),
        new("Face",Text("ExtrusionEndFace","Up to face")),
        new("Point",Text("RevolveEndVertex","Up to vertex")),
    ];
    /// <summary>"Angle", "Symmetric", "TwoSides", "Face" or "Point".</summary>
    [ObservableProperty] private string revolveEnd="Angle";
    /// <summary>The angle of the second direction of a two-direction revolution, in degrees.</summary>
    [ObservableProperty] private double revolveSecondAngle=90;
    /// <summary>The revolution turns the other way about its axis.</summary>
    [ObservableProperty] private bool revolveReversed;
    /// <summary>What the face or vertex of an "up to" revolution is, or a hint to click one.</summary>
    [ObservableProperty] private string revolveLimitText=string.Empty;
    private RevolveLimit? revolveLimit;

    /// <summary>The angle box: for the ends that are an angle (not up to a face or vertex).</summary>
    public bool UsesRevolveAngle=>IsRevolveTool&&RevolveEnd is "Angle" or "Symmetric" or "TwoSides";
    public bool UsesRevolveSecondAngle=>IsRevolveTool&&RevolveEnd=="TwoSides";
    public bool CanReverseRevolve=>IsRevolveTool&&RevolveEnd is "Angle" or "Face" or "Point";
    public bool UsesRevolveLimitPick=>IsRevolveTool&&RevolveEnd is "Face" or "Point";

    private void NotifyRevolveEndChanged()
    {
        foreach(var name in new[]{nameof(UsesRevolveAngle),nameof(UsesRevolveSecondAngle),nameof(CanReverseRevolve),nameof(UsesRevolveLimitPick)})OnPropertyChanged(name);
    }
    partial void OnRevolveEndChanged(string value)
    {
        NotifyRevolveEndChanged();
        if(value is not ("Face" or "Point")||revolveLimit is {} limit&&(limit.Kind==RevolveLimitKind.PlanarFace)!=(value=="Face"))revolveLimit=null;
        RevolveLimitText=value=="Face"?(revolveLimit is null?Text("RevolvePickFaceHint","Click a flat face through the axis to turn up to."):RevolveLimitText):
            value=="Point"?(revolveLimit is null?Text("RevolvePickVertexHint","Click near the end of an edge to turn up to that vertex."):RevolveLimitText):string.Empty;
        InvalidatePreview();
        // As with the extrusion's ends: an end that still needs its face or vertex waits for the click in the view.
        if(ModelingMode==CadModelingMode.Tool&&value is "Face" or "Point"&&revolveLimit is null&&!IsReadOnly)
        {UseTypedValues();_=PickRevolveLimitCommand.ExecuteAsync(null);}
    }
    partial void OnRevolveSecondAngleChanged(double value)=>InvalidatePreview();
    partial void OnRevolveReversedChanged(bool value)=>InvalidatePreview();

    private void ResetRevolveEnd()
    {
        revolveLimit=null;RevolveLimitText=string.Empty;RevolveEnd="Angle";RevolveReversed=false;RevolveSecondAngle=90;
    }

    /// <summary>
    /// Clicks the flat face (up to face) or the vertex (up to vertex: the nearer end of a straight edge, or a round edge's centre) on the
    /// model in the main view. The face's plane is kept exactly, with the clicked point laid onto it to say which half of the plane about the
    /// axis the revolution stops in; both are kept in the coordinates of the part the revolution is made in.
    /// </summary>
    [RelayCommand] private async Task PickRevolveLimitAsync()
    {
        if(RevolveEnd is not ("Face" or "Point")||IsReadOnly)return;
        try
        {
            var part=SelectedTargetPart??throw new CadValidationException(Strings.SelectTargetPart);
            if(RevolveEnd=="Point")
            {
                var point=await PickModelPointAsync(Text("RevolvePickVertexHint","Click near the end of an edge to turn up to that vertex."));
                if(point is null||IsDetached)return;
                var at=point.In(Session.Snapshot,part);
                revolveLimit=new(RevolveLimitKind.Vertex,at,Vector3d.Zero);
                RevolveLimitText=string.Format(Text("RevolveLimitVertexText","Vertex ({0:0.###}, {1:0.###}, {2:0.###}) mm"),at.X,at.Y,at.Z);
            }
            else
            {
                var pick=await PickModelAsync(TopologyKind.Face,Text("RevolvePickFaceHint","Click a flat face through the axis to turn up to."));
                if(pick is null||IsDetached)return;
                var picked=await ResolveModelPickAsync(pick);
                if(picked.Kind!=PickedGeometryKind.Plane)throw new CadValidationException(Text("RevolveFaceNotPlanar","Pick a flat face: the revolution stops in the face's plane."));
                var clicked=pick.LocalPoint??picked.Point;
                // The click lands on the shaded mesh; laid onto the exact plane it only says which half of the plane is meant.
                var normal=picked.Direction.Normalized();var onPlane=clicked-normal*(clicked-picked.Point).Dot(normal);
                var bodyPart=Session.Snapshot.Bodies[pick.Body].PartId;
                if(bodyPart!=part)
                {
                    var world=WorldOf(pick.Path);var target=Session.Snapshot.EnumerateOccurrences().FirstOrDefault(o=>o.DefinitionId==part)?.WorldTransform??RigidTransform3d.Identity;
                    var inverse=target.Inverse();onPlane=inverse.Apply(world.Apply(onPlane));normal=inverse.Rotation.Rotate(world.Rotation.Rotate(normal)).Normalized();
                }
                revolveLimit=new(RevolveLimitKind.PlanarFace,onPlane,normal);
                RevolveLimitText=string.Format(Text("RevolveLimitFaceText","Face of {0}"),Session.Snapshot.Bodies[pick.Body].Name);
            }
            UseTypedValues();InvalidatePreview();await PreviewChangedValuesAsync();
        }
        catch(Exception error){ToolStatus=CadMessageText.Of(error);}
    }

    /// <summary>The revolution with the form's end: its direction, second angle and the face or vertex it turns up to.</summary>
    private RevolveRecipe WithRevolveEnd(RevolveRecipe recipe)
    {
        switch(RevolveEnd)
        {
            case "Symmetric":return recipe with{Side=ExtrusionSide.Symmetric};
            case "TwoSides":
                if(!(RevolveSecondAngle>1e-6&&RevolveSecondAngle<=360))throw new CadValidationException(Text("RevolveSecondAngleInvalid","Enter the angle of the second direction, up to 360°."));
                return recipe with{Side=ExtrusionSide.TwoSides,SecondAngleRadians=RevolveSecondAngle*Math.PI/180};
            case "Face" or "Point":
                var limit=revolveLimit??throw new CadValidationException(RevolveEnd=="Face"?Text("RevolvePickFaceHint","Click a flat face through the axis to turn up to."):
                    Text("RevolvePickVertexHint","Click near the end of an edge to turn up to that vertex."));
                return recipe with{Side=RevolveReversed?ExtrusionSide.Negative:ExtrusionSide.Positive,Limit=limit};
            default:return RevolveReversed?recipe with{Side=ExtrusionSide.Negative}:recipe;
        }
    }

    /// <summary>An angle in degrees as the form shows it: rounded at 1e-10°, so that 30° kept in radians comes back as 30.</summary>
    private static double ShownDegrees(double radians)=>Math.Round(radians*180/Math.PI,10);
    /// <summary>Puts a revolution's end into the form.</summary>
    private void LoadRevolveEnd(RevolveRecipe recipe)
    {
        revolveLimit=recipe.Limit;RevolveReversed=recipe.Side==ExtrusionSide.Negative;
        if(recipe.Side==ExtrusionSide.TwoSides)RevolveSecondAngle=ShownDegrees(recipe.SecondAngleRadians);
        if(recipe.Limit is {} limit)
            RevolveLimitText=limit.Kind==RevolveLimitKind.Vertex?string.Format(Text("RevolveLimitVertexText","Vertex ({0:0.###}, {1:0.###}, {2:0.###}) mm"),limit.Point.X,limit.Point.Y,limit.Point.Z):
                Text("RevolveLimitFaceKept","The face picked before");
        RevolveEnd=recipe.Limit is {} kept?(kept.Kind==RevolveLimitKind.Vertex?"Point":"Face"):
            recipe.Side switch{ExtrusionSide.Symmetric=>"Symmetric",ExtrusionSide.TwoSides=>"TwoSides",_=>"Angle"};
    }
}
