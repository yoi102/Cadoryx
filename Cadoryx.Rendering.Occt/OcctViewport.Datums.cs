using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Occt;

namespace Cadoryx.Rendering.Occt;

/// <summary>
/// The datums of the document drawn in the view (2026-12-09, step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): planes as squares, axes as
/// lines and points as small balls, pale blue, grey when frozen; the datum tool's preview orange and over the model. None can be picked.
/// </summary>
public sealed partial class OcctViewport
{
    private const int MaxDatumGlyphs=2000;
    private readonly List<(Shape Shape,ViewerPresentation Presentation)> datumGlyphs=[];
    public int DatumGlyphCount=>datumGlyphs.Count;

    public void SetDatumGlyphs(IReadOnlyList<DatumGlyph> glyphs)
    {
        ArgumentNullException.ThrowIfNull(glyphs);
        if(glyphs.Count>MaxDatumGlyphs)throw new ArgumentOutOfRangeException(nameof(glyphs));
        foreach(var glyph in glyphs)
        {
            glyph.Frame.Validate();
            if(!double.IsFinite(glyph.Size)||glyph.Size<=0||!Enum.IsDefined(glyph.Kind)||!Enum.IsDefined(glyph.State))throw new ArgumentOutOfRangeException(nameof(glyphs));
        }
        ClearDatumGlyphs();
        try
        {
            foreach(var glyph in glyphs)
            {
                var frame=glyph.Frame;Vector3d At(double x,double y,double z)=>frame.Apply(new Vector3d(x,y,z));
                var origin=frame.Translation;double half=glyph.Size/2;
                switch(glyph.Kind)
                {
                    case DatumGlyphKind.Plane:
                    {
                        using var polygon=new global::OCCT.BRepBuilderAPI_MakePolygon();
                        foreach(var p in new[]{At(-half,-half,0),At(half,-half,0),At(half,half,0),At(-half,half,0)}){using var native=new global::OCCT.gp_Pnt(p.X,p.Y,p.Z);polygon.Add(native);}
                        polygon.Close();
                        AddDatumGlyph(polygon.Wire(),glyph.State);
                        break;
                    }
                    case DatumGlyphKind.Axis:
                    {
                        using var polygon=new global::OCCT.BRepBuilderAPI_MakePolygon();
                        foreach(var p in new[]{At(0,0,-half),At(0,0,half)}){using var native=new global::OCCT.gp_Pnt(p.X,p.Y,p.Z);polygon.Add(native);}
                        AddDatumGlyph(polygon.Wire(),glyph.State);
                        break;
                    }
                    default:
                    {
                        using var transform=OcctGeometryBridge.ToNative(RigidTransform3d.Translate(origin.X,origin.Y,origin.Z));
                        using var sphereMaker=new global::OCCT.BRepPrimAPI_MakeSphere(Math.Clamp(4/PixelsPerMillimeter(origin),.02,100));
                        AddDatumGlyph(sphereMaker.Shape(),glyph.State,transform,true);
                        break;
                    }
                }
            }
        }
        catch(Exception error)
        {
            Exception? failure=error;
            RunCleanup(()=>PreserveGraphicsFailure(error),ref failure);
            RunCleanup(ClearDatumGlyphs,ref failure);
            throw;
        }
        viewer.Redraw();
    }

    private void AddDatumGlyph(Shape shape,DatumGlyphState state,global::OCCT.gp_Trsf? transform=null,bool ball=false)
    {
        ViewerPresentation? presentation=null;
        try
        {
            presentation=viewer.Display(shape);
            presentation.SetColor(state switch{DatumGlyphState.Preview=>new(1,.45,.05),DatumGlyphState.Stale=>new(.55,.55,.55),
                DatumGlyphState.Marked=>new(.9,.1,.25),DatumGlyphState.Fixed=>new(.1,.7,.3),_=>new(.35,.6,.85)});
            // The preview stands over the model, as the sketch overlay does; the datums of the document are hidden behind it like its bodies.
            // The rips and the fixed face of Convert to Sheet Metal (2026-12-10) stand over it as the preview does.
            if(state is DatumGlyphState.Preview or DatumGlyphState.Marked or DatumGlyphState.Fixed)presentation.SetOverlay(true);
            if(ball)presentation.SetDisplayMode(ViewerDisplayMode.Shaded); // A ball, not the wireframe seam.
            presentation.SetSelectionKind(global::OCCT.TopAbs_ShapeEnum.TopAbs_COMPSOLID);if(transform is not null)presentation.SetTransform(transform);
            datumGlyphs.Add((shape,presentation));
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
    private void ClearDatumGlyphs()
    {
        Exception? failure=null;
        foreach(var (shape,presentation) in datumGlyphs)
        {DisposeOwnedResource(presentation,ref failure);DisposeOwnedResource(shape,ref failure);}
        datumGlyphs.Clear();ThrowCleanupFailure(failure);
    }
}
