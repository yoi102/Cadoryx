using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Occt;
using Cadoryx.Rendering;

namespace Cadoryx.Rendering.Occt;

public sealed partial class OcctViewport
{
    private IReadOnlyList<SectionView> visibleSections=[];
    private bool showSectionPlanes;
    private Vector3d? sectionGripPoint;
    private readonly List<(Shape Shape,ViewerPresentation Presentation)> sectionOverlays=[];
    public int SectionPlaneVisualCount=>showSectionPlanes?visibleSections.Count(section=>section.Enabled):0;
    public Vector3d? SectionGripWorldPoint=>sectionGripPoint;
    private void ClearSectionOverlays()
    {
        Exception? failure=null;
        foreach(var (shape,presentation) in sectionOverlays)
        {DisposeOwnedResource(presentation,ref failure);DisposeOwnedResource(shape,ref failure);}
        sectionOverlays.Clear();sectionGripPoint=null;ThrowCleanupFailure(failure);
    }
    private void RebuildSectionOverlays()
    {
        ClearSectionOverlays();
        if(!showSectionPlanes||SceneEnvelope.Measure(entries.Values.Select(entry=>entry.Item)) is not {} bounds)return;
        var center=(bounds.Min+bounds.Max)/2;var size=bounds.Max-bounds.Min;
        try
        {
            foreach(var section in visibleSections.Where(section=>section.Enabled))
            {
                var origin=section.Axis switch
                {SectionAxis.X=>center with{X=section.OffsetMm},SectionAxis.Y=>center with{Y=section.OffsetMm},_=>center with{Z=section.OffsetMm}};
                var u=section.Axis==SectionAxis.X?new Vector3d(0,Math.Max(size.Y*.6,1),0):new Vector3d(Math.Max(size.X*.6,1),0,0);
                var v=section.Axis==SectionAxis.Z?new Vector3d(0,Math.Max(size.Y*.6,1),0):new Vector3d(0,0,Math.Max(size.Z*.6,1));
                ModelPoint P(Vector3d point)=>new(point.X,point.Y,point.Z);
                using var boundaryMaker=new global::OCCT.BRepBuilderAPI_MakePolygon();
                foreach(var point in new[]{P(origin-u-v),P(origin+u-v),P(origin+u+v),P(origin-u+v)})
                    boundaryMaker.Add(new global::OCCT.gp_Pnt(point.X,point.Y,point.Z));
                boundaryMaker.Close();using var wire=boundaryMaker.Wire();
                using var faceMaker=new global::OCCT.BRepBuilderAPI_MakeFace(wire,false);
                var face=faceMaker.Face();
                AddSectionOverlay(face,section.Axis switch{SectionAxis.X=>new(1,.15,.12),SectionAxis.Y=>new(.1,.85,.3),_=>new(.15,.5,1)},.75,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);
                if(section.Axis!=currentSection.Axis)continue;
                sectionGripPoint=origin;
                using var transform=OcctGeometryBridge.ToNative(RigidTransform3d.Translate(origin.X,origin.Y,origin.Z));
                using var sphereMaker=new global::OCCT.BRepPrimAPI_MakeSphere(Math.Clamp(8/PixelsPerMillimeter(origin),.05,100));
                var sphere=sphereMaker.Shape();
                AddSectionOverlay(sphere,new(1,.6,.05),0,global::OCCT.TopAbs_ShapeEnum.TopAbs_COMPSOLID,transform,true);
            }
        }
        catch(Exception error)
        {
            Exception? failure=error;
            RunCleanup(()=>PreserveGraphicsFailure(error),ref failure);
            RunCleanup(ClearSectionOverlays,ref failure);
            throw;
        }
    }
    private void AddSectionOverlay(Shape shape,ViewerColor color,double transparency,global::OCCT.TopAbs_ShapeEnum unselectableKind,global::OCCT.gp_Trsf? transform=null,bool ball=false)
    {
        ViewerPresentation? presentation=null;
        try
        {
            presentation=viewer.Display(shape);presentation.SetColor(color);presentation.SetTransparency(transparency);
            presentation.SetDisplayMode(ViewerDisplayMode.Shaded);
            // The grip ball stays on top of everything. The plane is a translucent sheet drawn with the model, so what is in front of it hides
            // it instead of being tinted (on top it tinted the whole model), and the section's own clipping, on which it lies, leaves it whole
            // (it was cut away and never seen on a real desktop). Before 2026-12-01 it was only an outline.
            if(ball)presentation.SetOverlay(true);else presentation.SetUnclipped();
            presentation.SetSelectionKind(unselectableKind);
            if(transform is not null)presentation.SetTransform(transform);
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
}
