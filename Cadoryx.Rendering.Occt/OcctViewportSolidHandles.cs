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
    private (int X,int Y) dragHandlePixel,dragAxisPixel;
    private int dragStartX,dragStartY;
    private double lastDragValue;
    private GeometryRecipe? solidHandleRecipe;
    private RigidTransform3d solidHandleOccurrence=RigidTransform3d.Identity;
    public event EventHandler<(SolidDimension Dimension,double Value)>? SolidHandleChanged;
    public event EventHandler<(SolidDimension Dimension,double Initial,bool Commit)>? SolidHandleFinished;
    public IReadOnlyList<double> SolidHandleScreenRadii=>solidHandles.Select(h=>
        (h.Shape.GetBoundingBox().Maximum.X-h.Shape.GetBoundingBox().Minimum.X)*
        PixelsPerMillimeter(h.Handle.WorldPoint)/2).ToArray();

    public void SetSolidHandles(GeometryRecipe? recipe,RigidTransform3d occurrence)
    {
        ClearSolidHandles();
        solidHandleRecipe=recipe;solidHandleOccurrence=occurrence;
        if(recipe is null)return;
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

    private void ClearSolidHandles()
    {
        Exception? failure=null;
        foreach(var (_,shape,presentation) in solidHandles){DisposeOwnedResource(presentation,ref failure);DisposeOwnedResource(shape,ref failure);}
        solidHandles.Clear();solidHandleRecipe=null;hoveredSolidHandle=-1;
        if(!disposed)RunCleanup(viewer.Redraw,ref failure);
        ThrowCleanupFailure(failure);
    }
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
            var axis=WorldToScreen(handle.WorldPoint+handle.WorldAxis);
            double dx=axis.X-point.X,dy=axis.Y-point.Y;
            if(dx*dx+dy*dy<4)continue;
            best=i;bestDistance=distance;
        }
        return best;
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
        int index=SolidHandleAt(x,y,onBall);
        if(index<0)return false;
        var handle=solidHandles[index].Handle;
        var point=WorldToScreen(handle.WorldPoint);
        var axis=WorldToScreen(handle.WorldPoint+handle.WorldAxis);
        SetSolidHandleHover(index);
        draggingSolidHandle=handle;dragHandlePixel=point;dragAxisPixel=axis;
        dragStartX=x;dragStartY=y;lastDragValue=handle.Value;
        return true;
    }

    private void MoveSolidHandle(int x,int y)
    {
        if(draggingSolidHandle is not {} handle)return;
        double value=SolidDimensionHandles.DragValue(handle.Value,dragStartX,dragStartY,x,y,
            dragHandlePixel,dragAxisPixel);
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
