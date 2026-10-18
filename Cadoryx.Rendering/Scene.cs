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
public enum CadProjection { Axonometric, Front, Top, Right, Left, Back, Bottom }
public enum CadDisplayMode { Shaded, Wireframe, XRay }
public enum CadSelectionLevel { Entity, Face, Edge }
public sealed record ViewportCapabilities(bool WpfOverlay,bool SubshapeSelection,bool SnapshotCapture);
public interface ICadViewport : IDisposable
{
    ViewportCapabilities Capabilities { get; }
    void SetScene(CadScene scene);
    void FitAll();
    void SetProjection(CadProjection projection);
    void SetDisplayMode(CadDisplayMode mode);
}
