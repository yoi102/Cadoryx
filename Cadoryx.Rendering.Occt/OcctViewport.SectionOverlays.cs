using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Rendering;

namespace Cadoryx.Rendering.Occt;

public sealed partial class OcctViewport
{
    /// <summary>A drawn section sheet: a rectangle Center ± U·HalfU ± V·HalfV in the plane with normal N.</summary>
    private readonly record struct SectionSheet(SectionAxis Axis,Vector3d Center,Vector3d U,Vector3d V,Vector3d N,double HalfU,double HalfV);
    private IReadOnlyList<SectionView> visibleSections=[];
    private bool showSectionPlanes;
    private readonly List<(Shape Shape,ViewerPresentation Presentation)> sectionOverlays=[];
    private readonly List<SectionSheet> sectionSheets=[];
    private ViewerTransformGizmo? sectionGizmo;
    public int SectionPlaneVisualCount=>showSectionPlanes?visibleSections.Count(section=>section.Enabled):0;
    /// <summary>Where the active plane's gizmo is (the point of the plane nearest the model's center), while the planes are shown.</summary>
    public Vector3d? SectionGizmoCenter=>sectionGizmo is {} gizmo?new(gizmo.Center.X,gizmo.Center.Y,gizmo.Center.Z):null;
    /// <summary>The active plane's gizmo axes: X and Y lie in the plane (the arcs turn it about them), Z is its normal (the arrow).</summary>
    public GizmoFrame? SectionGizmoFrame=>sectionGizmo?.Frame;
    /// <summary>The section gizmo part a press at the point would grab.</summary>
    public TransformGizmoPart? HitSectionGizmo(int x,int y)=>sectionGizmo?.Hit(x,y);
    private void ClearSectionOverlays()
    {
        Exception? failure=null;
        foreach(var (shape,presentation) in sectionOverlays)
        {DisposeOwnedResource(presentation,ref failure);DisposeOwnedResource(shape,ref failure);}
        sectionOverlays.Clear();sectionSheets.Clear();ThrowCleanupFailure(failure);
    }
    private void ClearSectionGizmo()
    {
        if(sectionGizmo is null)return;
        Exception? failure=null;DisposeOwnedResource(sectionGizmo,ref failure);sectionGizmo=null;ThrowCleanupFailure(failure);
    }
    private void RebuildSectionOverlays()
    {
        ClearSectionOverlays();
        if(!showSectionPlanes||SceneEnvelope.Measure(entries.Values.Select(entry=>entry.Item)) is not {} bounds){ClearSectionGizmo();return;}
        bool activeShown=false;
        try
        {
            foreach(var section in visibleSections.Where(section=>section.Enabled))
            {
                var (u,v,n)=SectionPlaneGeometry.Frame(section.Axis,section.UnitNormal);
                var center=SectionPlaneGeometry.Center(bounds,n,section.OffsetMm);
                // Wide enough to stand out around the model's box on every side, as the untilted sheet did (0.6 of the box size).
                double HalfAlong(Vector3d axis)
                {
                    double half=0;
                    foreach(var x in new[]{bounds.Min.X,bounds.Max.X})foreach(var y in new[]{bounds.Min.Y,bounds.Max.Y})foreach(var z in new[]{bounds.Min.Z,bounds.Max.Z})
                        half=Math.Max(half,Math.Abs((new Vector3d(x,y,z)-center).Dot(axis)));
                    return Math.Max(half*1.2,1);
                }
                var sheet=new SectionSheet(section.Axis,center,u,v,n,HalfAlong(u),HalfAlong(v));
                sectionSheets.Add(sheet);
                var du=u*sheet.HalfU;var dv=v*sheet.HalfV;
                using var boundaryMaker=new global::OCCT.BRepBuilderAPI_MakePolygon();
                foreach(var point in new[]{center-du-dv,center+du-dv,center+du+dv,center-du+dv})
                    using(var nativePoint=new global::OCCT.gp_Pnt(point.X,point.Y,point.Z))
                        boundaryMaker.Add(nativePoint);
                boundaryMaker.Close();using var wire=boundaryMaker.Wire();
                using var faceMaker=new global::OCCT.BRepBuilderAPI_MakeFace(wire,false);
                var face=faceMaker.Face();
                bool active=section.Axis==currentSection.Axis;
                // The chosen plane is a little more opaque than the others.
                AddSectionOverlay(face,section.Axis switch{SectionAxis.X=>new(1,.15,.12),SectionAxis.Y=>new(.1,.85,.3),_=>new(.15,.5,1)},active?.6:.8,
                    global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);
                if(!active)continue;
                activeShown=true;
                // The gizmo is kept and moved rather than rebuilt, so it does not blink while the plane is dragged or the view turns.
                var frame=new GizmoFrame(u,v,n);var anchor=new ViewerXyz(center.X,center.Y,center.Z);
                if(sectionGizmo is {} kept&&kept.Scale==HandleScale){kept.SetCenter(anchor);kept.SetFrame(frame);}
                else{ClearSectionGizmo();sectionGizmo=new ViewerTransformGizmo(viewer,anchor,frame,HandleScale,TransformGizmoParts.SectionPlane);}
            }
            if(!activeShown)ClearSectionGizmo();
        }
        catch(Exception error)
        {
            Exception? failure=error;
            RunCleanup(()=>PreserveGraphicsFailure(error),ref failure);
            RunCleanup(ClearSectionOverlays,ref failure);
            RunCleanup(ClearSectionGizmo,ref failure);
            throw;
        }
    }
    private void AddSectionOverlay(Shape shape,ViewerColor color,double transparency,global::OCCT.TopAbs_ShapeEnum unselectableKind)
    {
        ViewerPresentation? presentation=null;
        try
        {
            presentation=viewer.Display(shape);presentation.SetColor(color);presentation.SetTransparency(transparency);
            presentation.SetDisplayMode(ViewerDisplayMode.Shaded);
            // The plane is a translucent sheet drawn with the model, so what is in front of it hides it instead of being tinted (on top it
            // tinted the whole model), and the section's own clipping, on which it lies, leaves it whole (it was cut away and never seen on a
            // real desktop). Before 2026-12-01 it was only an outline. It is picked in screen space (PickSectionSheet), not by AIS.
            presentation.SetUnclipped();
            presentation.SetSelectionKind(unselectableKind);
            sectionOverlays.Add((shape,presentation));
        }
        catch(Exception error)
        {
            Exception? failure=error;
            RunCleanup(()=>PreserveGraphicsFailure(error),ref failure);
            DisposeOwnedResource(presentation,ref failure);
            DisposeOwnedResource(shape,ref failure);
            throw;
        }
    }
    /// <summary>The axis of the nearest drawn sheet the pick ray at the point passes through, if any.</summary>
    public SectionAxis? PickSectionSheet(int x,int y)
    {
        if(sectionSheets.Count==0)return null;
        var native=viewer.GetPickRay(x,y);
        var ray=new GizmoRay(new(native.Origin.X,native.Origin.Y,native.Origin.Z),new(native.Direction.X,native.Direction.Y,native.Direction.Z));
        SectionAxis? best=null;double nearest=double.PositiveInfinity;
        foreach(var sheet in sectionSheets)
        {
            if(TransformGizmoMath.PlaneIntersection(sheet.Center,sheet.N,ray) is not {} hit)continue;
            var local=hit-sheet.Center;
            if(Math.Abs(local.Dot(sheet.U))>sheet.HalfU||Math.Abs(local.Dot(sheet.V))>sheet.HalfV)continue;
            double depth=(hit-ray.Origin).Dot(ray.Direction.Normalized());
            if(depth<nearest){nearest=depth;best=sheet.Axis;}
        }
        return best;
    }
}
