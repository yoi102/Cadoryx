using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Abstractions.Drawings;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.NativeOcct.Drawings;

namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel : ITechnicalDrawingKernel
{
    internal Action? DrawingNativeStarted {get;set;}
    public Task<DrawingProjectionResult> ProjectAsync(IReadOnlyList<GeometryInstance> instances,
        DrawingViewKind kind,Vector3d? sectionNormal,double sectionOffsetMm,
        IAssetStore assets,CancellationToken token=default,double sectionHatchSpacingMm=2.5,
        IReadOnlyList<SectionHatchPattern>? sectionHatchPatterns=null)
    {
        if(!Enum.IsDefined(kind)||!double.IsFinite(sectionOffsetMm)||Math.Abs(sectionOffsetMm)>1e9)
            throw CadMessage.Failure("Kernel.DrawingProjectionInvalid","Invalid drawing projection.");
        if((kind==DrawingViewKind.Section||kind==DrawingViewKind.Auxiliary)&&sectionNormal is not {} normal)
            throw CadMessage.Failure("Kernel.SectionProjectionNeedsPlane","Section projection needs a cutting plane.");
        if(sectionNormal is {} n&&Math.Abs(n.Length-1)>1e-8)
            throw CadMessage.Failure("Kernel.SectionNormalNotUnit","Section normal must be unit length.");
        if(!double.IsFinite(sectionHatchSpacingMm)||sectionHatchSpacingMm<=0||sectionHatchSpacingMm>1e9)
            throw CadMessage.Failure("Kernel.SectionHatchSpacingInvalid","Section hatch spacing must be finite and positive.");
        var inputs=ReviewInputs(instances,1,256);
        var patterns=sectionHatchPatterns?.ToArray()??inputs.Select((_,index)=>
            new SectionHatchPattern(index%2==0?45:135,sectionHatchSpacingMm)).ToArray();
        if(patterns.Length!=inputs.Length||patterns.Any(p=>p is null||
           !double.IsFinite(p.AngleDegrees)||p.AngleDegrees is <0 or >=180||
           !double.IsFinite(p.SpacingMm)||p.SpacingMm<=0||p.SpacingMm>1e9))
            throw CadMessage.Failure("Kernel.BrokenOutHatchPatternsInvalid","Invalid source-aligned section hatch patterns.");
        if(drawingExecutor is {} executor)
            return executor.ProjectAsync(inputs,kind,sectionNormal,sectionOffsetMm,assets,token,sectionHatchSpacingMm,patterns);
        return Run(() =>
        {
            var shapes=new List<Shape>();
            try
            {
                foreach(var input in inputs)
                {token.ThrowIfCancellationRequested();shapes.Add(WorldShape(input,assets));}
                DrawingProjection projection=kind switch
                {
                    DrawingViewKind.Front=>DrawingProjection.Front,
                    DrawingViewKind.Top=>DrawingProjection.Top,
                    DrawingViewKind.Right=>DrawingProjection.Right,
                    DrawingViewKind.Isometric=>DrawingProjection.Isometric,
                    // 2026-12-09: the other three views of a box, with the axes of DrawingProjectionAxes (a bottom view keeps the front at its top).
                    DrawingViewKind.Left=>new(new(0,0,0),new(-1,0,0),new(0,0,1)),
                    DrawingViewKind.Bottom=>new(new(0,0,0),new(0,0,-1),new(0,-1,0)),
                    DrawingViewKind.Back=>new(new(0,0,0),new(0,1,0),new(0,0,1)),
                    DrawingViewKind.Section or DrawingViewKind.Auxiliary=>new(new(0,0,0),new(sectionNormal!.Value.X,sectionNormal.Value.Y,sectionNormal.Value.Z),
                        Math.Abs(sectionNormal.Value.Z)<.9?new(0,0,1):new(0,1,0)),
                    _=>throw CadMessage.Failure("Kernel.DrawingProjectionUnsupported","Unsupported drawing projection.")
                };
                if(kind==DrawingViewKind.Section)
                {
                    DrawingNativeStarted?.Invoke();
                    return ProjectSection(shapes,projection,sectionNormal!.Value,
                        sectionOffsetMm,patterns,token);
                }
                DrawingNativeStarted?.Invoke();return Project(shapes,projection,token);
            }
            finally{foreach(var shape in shapes)shape?.Dispose();}
        },token);
    }

    private static DrawingProjectionResult Project(IReadOnlyList<Shape> shapes,DrawingProjection projection,CancellationToken token)
    {
        using var view=TechnicalDrawing.CreateView(shapes,projection,new DrawingOptions
        {Algorithm=DrawingAlgorithm.Exact,IsoparameterCount=0,SamplesPerCurve=32});
        var strokes=ImmutableArray.CreateBuilder<DrawingStroke>();
        double minX=double.PositiveInfinity,minY=double.PositiveInfinity,maxX=double.NegativeInfinity,maxY=double.NegativeInfinity;
        int points=0;
        foreach(var layer in view.Layers)
        {
            token.ThrowIfCancellationRequested();
            var kind=layer.Category switch
            {
                DrawingEdgeCategory.Sharp=>DrawingLineKind.Sharp,
                DrawingEdgeCategory.Smooth=>DrawingLineKind.Smooth,
                DrawingEdgeCategory.Sewn=>DrawingLineKind.Sewn,
                DrawingEdgeCategory.Outline=>DrawingLineKind.Outline,
                _=>DrawingLineKind.Isoparameter
            };
            foreach(var line in TechnicalDrawing.CopyPolylines(layer.Shape,32))
            {
                if(line.Points.Count<2)continue;
                points+=line.Points.Count;
                if(strokes.Count>=100000||points>1000000)throw CadMessage.Failure("Kernel.DrawingProjectionPolylineBudget","Drawing projection exceeds its polyline budget.");
                var coordinates=ImmutableArray.CreateBuilder<Point2d>(line.Points.Count);
                foreach(var point in line.Points)
                {
                    if(!double.IsFinite(point.X)||!double.IsFinite(point.Y))
                        throw CadMessage.Failure("Kernel.DrawingProjectionNonFinitePoint","Drawing projection contains a non-finite point.");
                    coordinates.Add(new(point.X,point.Y));
                    minX=Math.Min(minX,point.X);maxX=Math.Max(maxX,point.X);
                    minY=Math.Min(minY,point.Y);maxY=Math.Max(maxY,point.Y);
                }
                strokes.Add(new(kind,layer.Visibility==DrawingVisibility.Hidden,coordinates.ToImmutable(),line.Closed));
            }
        }
        if(strokes.Count==0)throw CadMessage.Failure("Kernel.ProjectionNoGeometry","Projection has no visible or hidden geometry.");
        return new(strokes.ToImmutable(),new(minX,minY),new(maxX,maxY));
    }
}
