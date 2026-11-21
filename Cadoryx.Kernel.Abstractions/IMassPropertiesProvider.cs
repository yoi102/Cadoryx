using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions;

/// <summary>
/// Volume, centre of mass and the inertia tensor about the centre of mass of a solid at unit density, in its own
/// coordinates (mm³, mm, mm⁵); multiply the tensor by a density in kg/mm³ for kg·mm². <see cref="BodyMassProperties.Ixy"/> and the
/// other off-diagonal entries are tensor entries, the products of inertia negated (−∫xy dm).
/// </summary>
public sealed record BodyMassProperties(double VolumeMm3,Vector3d CenterOfMass,double Ixx,double Iyy,double Izz,double Ixy,double Ixz,double Iyz);

public interface IMassPropertiesProvider
{
    Task<BodyMassProperties> MeasureMassPropertiesAsync(GeometryAssetRef geometry,IAssetStore assets,CancellationToken token=default);
}
