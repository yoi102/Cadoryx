using System.Globalization;
using System.Text.Json.Serialization;

namespace Cadoryx.Db.Features;

/// <summary>
/// A thread on a cylindrical face of a body (2026-12-09, docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 2 and §1 B). <see cref="Frame"/> has
/// its origin on the face's axis at the end the thread starts from and its Z axis along the axis into the face, so the thread runs from
/// Z 0 to <see cref="MetricThreadSpec.DepthMm"/>. <see cref="DiameterMm"/> is the face's diameter: the thread's major diameter on a shaft
/// (<see cref="External"/>), its tap drill in a hole. Symbolic, the body is unchanged and the thread is drawn over it and listed; modeled,
/// the 60° basic profile is cut along an exact helix.
/// </summary>
public sealed record ThreadFeatureRecipe(GeometryAssetRef Source,RigidTransform3d Frame,double DiameterMm,bool External,MetricThreadSpec Thread):GeometryRecipe
{
    /// <summary>How far the picked diameter may be from the catalog's.</summary>
    public const double DiameterTolerance=1e-6;
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    /// <summary>The thread's row of the tables; a common metric coarse size (M3-M16 but M14) is written in the older table's form.</summary>
    [JsonIgnore] public ThreadSize Size=>Thread is null?throw CadMessage.Failure("Db.ThreadFeatureNeedsCatalogSize","A thread feature needs a size from the thread tables."):MetricThreadHoles.Row(Thread);
    /// <summary>The diameter of the face the thread needs: the major diameter on a shaft, the tap drill in a hole.</summary>
    public static double FaceDiameter(ThreadSize size,bool external)=>external?size.MajorMm:size.PilotMm??double.NaN;
    public override void Validate()
    {
        Source.Validate();Frame.Validate();
        if(Thread is null)throw CadMessage.Failure("Db.ThreadFeatureNeedsCatalogSize","A thread feature needs a size from the thread tables.");
        Thread.Validate();var size=Size;
        if(Thread.Through||!double.IsFinite(DiameterMm)||DiameterMm<=0||DiameterMm>10000)
            throw CadMessage.Failure("Db.InvalidThreadFeature","A thread feature needs a length from the end of a cylindrical face.");
        if(size.Tapered)throw CadMessage.Failure("Db.ThreadFeatureTapered","A tapered thread needs a conical face; tap Rc and NPT threads with the hole tool.");
        if(External&&!size.External)throw CadMessage.Failure("Db.ThreadSizeHoleOnly","This thread size is for holes only.");
        if(!External&&!size.Internal)throw CadMessage.Failure("Db.ThreadSizeShaftOnly","This thread size is for shafts only; choose an internal size.");
        if(Thread.Representation==ThreadHoleRepresentation.Modeled&&Thread.Profile!=(External?MetricThreadHoles.ExternalProfile:MetricThreadHoles.ModeledProfile))
            throw CadMessage.Failure("Db.InvalidCatalogThread","Invalid thread specification for its catalog size.");
        double needed=FaceDiameter(size,External);
        if(Math.Abs(DiameterMm-needed)>DiameterTolerance)
            throw CadMessage.Failure("Db.ThreadFeatureDiameterDiffers",
                $"The face is ⌀{Text(DiameterMm)} mm; a {size.Size} thread needs ⌀{Text(needed)} mm (the major diameter on a shaft, the tap drill in a hole).",
                Text(DiameterMm),size.Size,Text(needed));
    }
    private static string Text(double value)=>value.ToString("0.###",CultureInfo.InvariantCulture);
}
