using System.Collections.Immutable;
using Cadoryx.Db;

namespace Cadoryx.Rendering;

public sealed record SceneItem(OccurrencePath Path,BodyId BodyId,GeometryAssetRef Geometry,RigidTransform3d WorldTransform,uint Argb,bool PreserveSourceStyles=false,CadMaterialAppearance? MaterialAppearance=null);
public sealed record CadScene(DocumentId DocumentId,DocumentStateId StateId,ImmutableArray<SceneItem> Items)
{
    public ImmutableArray<EngineeringDimension> Dimensions {get;init;}=[];
    public LengthUnit DimensionUnit {get;init;}=LengthUnit.Millimeter;
    public int DimensionDecimalPlaces {get;init;}=3;
    public static CadScene FromDocument(DocumentSnapshot document)
    {
        var items=ImmutableArray.CreateBuilder<SceneItem>();
        foreach(var occurrence in document.EnumerateOccurrences())
        {
            if(!occurrence.IsVisible||document.Definitions[occurrence.DefinitionId] is not PartDefinition part)continue;
            foreach(var id in part.Bodies)
            {
                var body=document.Bodies[id];var layer=document.Layers[body.LayerId];
                if(!body.IsVisible||!layer.IsVisible||body.Geometry.Kind==BodyKind.Empty)continue;
                var appearance=occurrence.AppearanceOverride??body.Appearance;
                bool preserve=occurrence.AppearanceOverride is null&&!appearance.ByLayer&&appearance.PreserveSourceStyles&&body.Geometry.Source is not null;
                var material=occurrence.AppearanceOverride is null&&body.MaterialId is {} materialId?document.Materials[materialId].Appearance:null;
                if(preserve&&material?.OverrideSourceStyles!=true)material=null;
                // Keep the XDE presentation (including face visibility). The renderer applies
                // an explicitly authored material override to that presentation's shading.
                items.Add(new(occurrence.Path,id,body.Geometry,occurrence.WorldTransform,appearance.ByLayer?layer.Argb:appearance.Argb,preserve,material));
            }
        }
        return new(document.Id,document.StateId,items.ToImmutable()){
            Dimensions=[..document.Dimensions.Values.OrderBy(d=>d.Id)],DimensionUnit=document.Settings.DisplayUnit,
            DimensionDecimalPlaces=document.Settings.DecimalPlaces};
    }
}
/// <summary>
/// The axonometric views look down on the model from one of its four upper corners: <see cref="Axonometric"/> from the front right,
/// the others from the front left, the back right and the back left.
/// </summary>
public enum CadProjection { Axonometric, Front, Top, Right, Left, Back, Bottom, AxonometricFrontLeft, AxonometricBackRight, AxonometricBackLeft, Dimetric, Trimetric }
/// <summary>
/// <see cref="HiddenLine"/> draws only the edges and outlines: the faces take the background's colour and hide what is behind them.
/// </summary>
public enum CadDisplayMode { Shaded, Wireframe, XRay, HiddenLine }
/// <summary>What a click in the view picks: whole bodies, faces, edges or (G4, 2026-12-09) vertices.</summary>
public enum CadSelectionLevel { Entity, Face, Edge, Vertex }
/// <summary>The outline the next selection is drawn with (2026-12-05, as Blender's lasso and circle select): none is the click and the dragged rectangle.</summary>
public enum CadSelectionShape { None, Lasso, Circle }
public sealed record ViewportCapabilities(bool WpfOverlay,bool SubshapeSelection,bool SnapshotCapture);
public interface ICadViewport : IDisposable
{
    ViewportCapabilities Capabilities { get; }
    void SetScene(CadScene scene);
    void FitAll();
    void SetProjection(CadProjection projection);
    void SetDisplayMode(CadDisplayMode mode);
}
