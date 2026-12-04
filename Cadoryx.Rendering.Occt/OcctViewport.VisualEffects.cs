using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Rendering;

namespace Cadoryx.Rendering.Occt;

/// <summary>
/// The visual effects of the view (2026-12-04, fifth batch): where the key light comes from, the shadows it casts, and a ground
/// under the model that takes them. They belong to the shaded display: the ground is not drawn in the other display modes,
/// whose faces are not lit or not drawn.
/// </summary>
public sealed partial class OcctViewport
{
    private CadVisualEffects visualEffects;
    private ViewerPresentation? ground;
    private Shape? groundShape;

    /// <summary>The effects asked for.</summary>
    public CadVisualEffects VisualEffects=>visualEffects;
    /// <summary>A light of the view casts shadows now.</summary>
    public bool CastsShadows=>visualEffects.CastsShadows;
    /// <summary>The ground as drawn (its centre and half sizes along X and Y), or null while none is drawn.</summary>
    public (Vector3d Center,double HalfX,double HalfY)? GroundShown {get;private set;}

    public void SetVisualEffects(CadVisualEffects effects)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(!Enum.IsDefined(effects.Lighting))throw new ArgumentOutOfRangeException(nameof(effects));
        if(effects==visualEffects)return;
        bool lights=effects.Lighting!=visualEffects.Lighting||effects.CastsShadows!=visualEffects.CastsShadows;
        var previous=visualEffects;visualEffects=effects;
        try{if(lights)ApplyLightRig();RebuildGround();}
        catch{visualEffects=previous;throw;}
        viewer.Redraw();
    }

    // The key light comes with the eye, from its upper left and about 33° off the line of sight (2026-12-03), or from a side
    // fixed in the model's space with a weak light from the eye beside it, so that the faces turned from the sun still show
    // their shape. Measured on this pipeline: with Phong shading a directional light's Intensity is not used, only its colour,
    // so the lights are dimmed by their colours; the ambient light's Intensity is used.
    private void ApplyLightRig()
    {
        var ambient=new ViewerLightDefinition(ViewerLightKind.Ambient,new(1,1,1)){Intensity=1.2};
        var fromEye=new ViewerXyz(0.2,-0.5,-0.843);
        if(CadVisualEffects.SunDirection(visualEffects.Lighting) is not {} sun)
        {
            viewer.Rendering.ReplaceLightRig([ambient,
                new(ViewerLightKind.Directional,new(0.8,0.8,0.8)){Direction=fromEye,Intensity=1,Headlight=true}]);
            return;
        }
        viewer.Rendering.ReplaceLightRig([ambient,
            new(ViewerLightKind.Directional,new(0.7,0.7,0.7)){Direction=new(sun.X,sun.Y,sun.Z),Intensity=1,CastShadows=visualEffects.CastsShadows},
            new(ViewerLightKind.Directional,new(0.22,0.22,0.22)){Direction=fromEye,Intensity=1,Headlight=true}]);
    }

    private void ClearGround()
    {
        Exception? failure=null;
        DisposeOwnedResource(ground,ref failure);ground=null;
        DisposeOwnedResource(groundShape,ref failure);groundShape=null;
        GroundShown=null;
        ThrowCleanupFailure(failure);
    }

    // The ground lies under what is shown, so it is made anew when the shown bodies, the display mode or the background change.
    // The caller redraws.
    private void RebuildGround()
    {
        ClearGround();
        if(!visualEffects.Ground||mode!=CadDisplayMode.Shaded||
           SceneEnvelope.Measure(entries.Values.Select(entry=>entry.Item)) is not {} bounds||
           CadVisualEffects.GroundUnder(bounds.Min,bounds.Max) is not {} under)return;
        Shape? shape=null;ViewerPresentation? presentation=null;
        try
        {
            var c=under.Center;
            using var boundaryMaker=new global::OCCT.BRepBuilderAPI_MakePolygon();
            foreach(var (x,y) in new[]{(c.X-under.HalfX,c.Y-under.HalfY),(c.X+under.HalfX,c.Y-under.HalfY),(c.X+under.HalfX,c.Y+under.HalfY),(c.X-under.HalfX,c.Y+under.HalfY)})
                boundaryMaker.Add(new global::OCCT.gp_Pnt(x,y,c.Z));
            boundaryMaker.Close();using var wire=boundaryMaker.Wire();
            using var faceMaker=new global::OCCT.BRepBuilderAPI_MakeFace(wire,false);
            shape=faceMaker.Face();
            presentation=viewer.Display(shape);
            // A little lighter than the background's lower colour, so that it reads as a floor on a dark and on a light background.
            var b=backgroundBottom;
            presentation.SetColor(new(b.Red+(1-b.Red)*0.18,b.Green+(1-b.Green)*0.18,b.Blue+(1-b.Blue)*0.18));
            presentation.SetDisplayMode(ViewerDisplayMode.Shaded);
            // A section cuts the model, not the floor it stands on; and the floor is never picked (it has no solid).
            presentation.SetUnclipped();
            presentation.SetSelectionKind(global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);
            ground=presentation;groundShape=shape;GroundShown=under;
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
