using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Occt;
using Cadoryx.Db.Features;

namespace Cadoryx.Rendering.Occt;

public sealed partial class OcctViewport
{
    private readonly List<(SolidDimensionHandle Handle,Shape Shape,ViewerPresentation Presentation)> solidHandles=[];
    private SolidDimensionHandle? draggingSolidHandle;
    private int hoveredSolidHandle=-1;
    private static readonly ViewerColor SolidHandleColor=new(1,0.58,0.08),SolidHandleHoverColor=new(1,0.8,0.5);
    /// <summary>Ball radius and catch radius of a size handle, in device-independent pixels.</summary>
    private const double SolidHandleRadius=8,SolidHandleCatch=14;
    /// <summary>Screen length (pixels) of the axis stretch a drag follows, and the shortest one still dragged rather than seen end-on.</summary>
    private const double SolidHandleAxisPixels=100,SolidHandleEndOn=10;
    private (int X,int Y) dragHandlePixel,dragAxisPixel;
    private double dragAxisUnits=1;
    private int dragStartX,dragStartY;
    private double lastDragValue;
    private GeometryRecipe? solidHandleRecipe;
    private RigidTransform3d solidHandleOccurrence=RigidTransform3d.Identity;
    public event EventHandler<(SolidDimension Dimension,double Value)>? SolidHandleChanged;
    public event EventHandler<(SolidDimension Dimension,double Initial,bool Commit)>? SolidHandleFinished;
    public IReadOnlyList<double> SolidHandleScreenRadii=>solidHandles.Select(h=>
        (h.Shape.GetBoundingBox().Maximum.X-h.Shape.GetBoundingBox().Minimum.X)*
        PixelsPerMillimeter(h.Handle.WorldPoint)/2).ToArray();

    /// <summary>
    /// The size balls of the recipe. The old balls go and the new ones come in one frame: a frame without them between made
    /// them blink on every refresh, and a commit refreshes them several times (2026-12-02).
    /// </summary>
    public void SetSolidHandles(GeometryRecipe? recipe,RigidTransform3d occurrence)
    {
        bool had=solidHandles.Count>0;
        ClearSolidHandles(redraw:false);
        solidHandleRecipe=recipe;solidHandleOccurrence=occurrence;
        if(recipe is null){if(had)viewer.Redraw();return;}
        var handles=SolidDimensionHandles.Describe(recipe,occurrence);
        try
        {
            foreach(var handle in handles)
            {
                using var shapeMaker=new global::OCCT.BRepPrimAPI_MakeSphere(Math.Clamp(SolidHandleRadius*HandleScale/PixelsPerMillimeter(handle.WorldPoint),0.5,8*HandleScale));
                var shape=shapeMaker.Shape();
                ViewerPresentation? presentation=null;
                try
                {
                    presentation=viewer.Display(shape);
                    using var transform=OcctGeometryBridge.ToNative(RigidTransform3d.Translate(
                        handle.WorldPoint.X,handle.WorldPoint.Y,handle.WorldPoint.Z));
                    presentation.SetTransform(transform);
                    presentation.SetColor(SolidHandleColor);
                    // A ball, not the wireframe default: that draws only the sphere's seam, a faint ring.
                    presentation.SetDisplayMode(ViewerDisplayMode.Shaded);
                    presentation.SetOverlay(true);
                    presentation.SetSelectionKind(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE); // Sphere has no edges; model picking stays intact.
                }
                catch{presentation?.Dispose();shape?.Dispose();throw;}
                solidHandles.Add((handle,shape,presentation));
            }
            viewer.Redraw();
        }
        catch{ClearSolidHandles();throw;}
    }

    private void ClearSolidHandles(bool redraw=true)
    {
        Exception? failure=null;int solidHandleCount=solidHandles.Count;
        foreach(var (_,shape,presentation) in solidHandles){DisposeOwnedResource(presentation,ref failure);DisposeOwnedResource(shape,ref failure);}
        solidHandles.Clear();solidHandleRecipe=null;hoveredSolidHandle=-1;
        if(redraw&&!disposed){if(solidHandleCount>0)HandleClearRedraws++;RunCleanup(viewer.Redraw,ref failure);}
        ThrowCleanupFailure(failure);
    }
    /// <summary>Frames drawn with the size balls or the gizmo just taken away; a refresh that keeps them draws none.</summary>
    public int HandleClearRedraws {get;private set;}
    /// <summary>How many move gizmos this view has made; a refresh for the same part keeps its gizmo.</summary>
    public int TransformGizmosBuilt {get;private set;}
    /// <summary>
    /// While the view's own drag is being committed, the handles stay as they are and cannot be grabbed: the refreshes of
    /// the commit (new scene, new selection) took them away and brought them back, and they blinked (2026-12-02).
    /// </summary>
    public bool HandlesPaused {get;set;}
    public void UpdateSolidHandlePositions(GeometryRecipe? recipe,RigidTransform3d occurrence)
    {
        if(recipe is null||solidHandles.Count==0)return;
        var points=SolidDimensionHandles.Describe(recipe,occurrence).ToDictionary(h=>h.Dimension);
        foreach(var (handle,_,presentation) in solidHandles)
        {
            if(!points.TryGetValue(handle.Dimension,out var next))continue;
            using var transform=OcctGeometryBridge.ToNative(RigidTransform3d.Translate(
                next.WorldPoint.X,next.WorldPoint.Y,next.WorldPoint.Z));
            presentation.SetTransform(transform);
        }
        viewer.Redraw();
    }

    /// <summary>
    /// The nearest size handle within reach of the point, or -1: with <paramref name="onBall"/> only where its ball is
    /// drawn, otherwise within the wider catch radius. A handle whose axis is seen end-on is never reached, which
    /// leaves camera navigation available there.
    /// </summary>
    private int SolidHandleAt(int x,int y,bool onBall)
    {
        int best=-1;double bestDistance=double.PositiveInfinity;
        for(int i=0;i<solidHandles.Count;i++)
        {
            var handle=solidHandles[i].Handle;
            var point=WorldToScreen(handle.WorldPoint);
            double distance=Math.Sqrt(Math.Pow(point.X-x,2)+Math.Pow(point.Y-y,2));
            double reach=onBall?BallPixels(i)+1:SolidHandleCatch*HandleScale;
            if(distance>reach||distance>=bestDistance)continue;
            var (axis,_)=ScreenAxis(handle);
            double dx=axis.X-point.X,dy=axis.Y-point.Y;
            if(dx*dx+dy*dy<SolidHandleEndOn*SolidHandleEndOn)continue;
            best=i;bestDistance=distance;
        }
        return best;
    }

    /// <summary>
    /// The screen point a stretch of the handle's axis reaches, about <see cref="SolidHandleAxisPixels"/> long when seen
    /// side-on, and how many value units (axis vectors) that stretch spans. A single axis vector (1 mm for a length)
    /// rounds to a pixel or two once the camera is zoomed out, which made every handle look end-on and its drag coarse.
    /// </summary>
    private ((int X,int Y) Pixel,double Units) ScreenAxis(SolidDimensionHandle handle)
    {
        double perMillimetre=PixelsPerMillimeter(handle.WorldPoint),length=handle.WorldAxis.Length;
        double units=SolidHandleAxisPixels/(perMillimetre*length);
        if(!double.IsFinite(units)||units<=0)units=1;
        return (WorldToScreen(handle.WorldPoint+handle.WorldAxis*units),units);
    }

    private double BallPixels(int index)
    {
        var (handle,shape,_)=solidHandles[index];
        var box=shape.GetBoundingBox();
        return (box.Maximum.X-box.Minimum.X)*PixelsPerMillimeter(handle.WorldPoint)/2;
    }

    /// <summary>Brightens one size ball (-1: none); returns true when the highlight changed.</summary>
    private bool SetSolidHandleHover(int index)
    {
        if(index==hoveredSolidHandle)return false;
        if(hoveredSolidHandle>=0&&hoveredSolidHandle<solidHandles.Count)solidHandles[hoveredSolidHandle].Presentation.SetColor(SolidHandleColor);
        hoveredSolidHandle=index;
        if(index>=0)solidHandles[index].Presentation.SetColor(SolidHandleHoverColor);
        return true;
    }

    private bool TryStartSolidHandle(int x,int y,bool onBall)
    {
        if(HandlesPaused)return false;
        int index=SolidHandleAt(x,y,onBall);
        if(index<0)return false;
        var handle=solidHandles[index].Handle;
        var point=WorldToScreen(handle.WorldPoint);
        var (axis,units)=ScreenAxis(handle);
        SetSolidHandleHover(index);
        draggingSolidHandle=handle;dragHandlePixel=point;dragAxisPixel=axis;dragAxisUnits=units;
        dragStartX=x;dragStartY=y;lastDragValue=handle.Value;
        return true;
    }

    private void MoveSolidHandle(int x,int y)
    {
        if(draggingSolidHandle is not {} handle)return;
        double value=SolidDimensionHandles.DragValue(handle.Value,dragStartX,dragStartY,x,y,
            dragHandlePixel,dragAxisPixel,axisUnits:dragAxisUnits);
        if(handle.Dimension==SolidDimension.RevolveAngle)value=Math.Clamp(value,0.001,Math.PI*2);
        if(Math.Abs(value-lastDragValue)<1e-7)return;
        lastDragValue=value;
        SolidHandleChanged?.Invoke(this,(handle.Dimension,value));
    }

    private void FinishSolidHandle(bool commit)
    {
        if(draggingSolidHandle is not {} handle)return;
        draggingSolidHandle=null;
        SolidHandleFinished?.Invoke(this,(handle.Dimension,handle.Value,commit));
    }
}
