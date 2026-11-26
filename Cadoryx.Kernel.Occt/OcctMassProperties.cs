using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel : IMassPropertiesProvider
{
    /// <summary>OCCT volume properties: centre of mass and the inertia tensor about it, at unit density.</summary>
    public async Task<BodyMassProperties> MeasureMassPropertiesAsync(GeometryAssetRef geometry,IAssetStore assets,CancellationToken token=default)
    {
        geometry.Validate();
        if(geometry.Kind is not (BodyKind.Solid or BodyKind.Compound))throw CadMessage.Failure("Kernel.MassPropertiesNeedSolid","Mass properties need a solid body.");
        using var hold=assets.Acquire(geometry.AssetId);
        return await Run(()=>
        {
            using var shape=OcctGeometryBridge.ReadShape(geometry,assets);
            using var properties=new global::OCCT.GProp_GProps();
            global::OCCT.BRepGProp.VolumeProperties(shape,properties);
            using var center=properties.CentreOfMass();using var matrix=properties.MatrixOfInertia();
            double volume=properties.Mass();
            if(!double.IsFinite(volume)||volume<=0)throw CadMessage.Failure("Kernel.BodyNoMeasurableVolume","The body has no measurable volume.");
            return new BodyMassProperties(volume,new(center.X(),center.Y(),center.Z()),
                matrix.Value(1,1),matrix.Value(2,2),matrix.Value(3,3),matrix.Value(1,2),matrix.Value(1,3),matrix.Value(2,3));
        },token).ConfigureAwait(false);
    }
}
