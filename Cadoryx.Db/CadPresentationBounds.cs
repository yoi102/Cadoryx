namespace Cadoryx.Db;

/// <summary>
/// Explicit finite display extent. This does not replace the geometry's bounds
/// or trim unbounded geometry. A null record means unknown legacy metadata;
/// a record with no FinitePart means no finite display extent was found.
/// </summary>
public sealed record CadPresentationBounds(Bounds3d? FinitePart,bool HasUnboundedExtents)
{
    public void Validate()=>FinitePart?.Validate();
}
