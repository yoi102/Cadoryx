using OCCT;

namespace Cadoryx.NativeOcct.Xde;

/// <summary>One parent-bound occurrence and its independently owned composed world location.</summary>
public sealed class XdeOccurrence : IDisposable
{
    private readonly TopLoc_Location worldLocation;
    internal XdeOccurrence(XdeLabel occurrenceLabel, XdeLabel referredLabel,
        IReadOnlyList<string> path, TopLoc_Location worldLocation)
    {
        OccurrenceLabel = occurrenceLabel;
        ReferredLabel = referredLabel;
        Path = Array.AsReadOnly(path.ToArray());
        this.worldLocation = worldLocation;
    }
    public XdeLabel OccurrenceLabel { get; }
    public XdeLabel ReferredLabel { get; }
    public IReadOnlyList<string> Path { get; }
    public int Depth => Path.Count;
    public bool IsAssembly => ReferredLabel.IsAssembly;
    public TopLoc_Location GetWorldLocation() => new(worldLocation);
    public TopoDS_Shape GetLocatedShape()
    {
        using var shape = ReferredLabel.Shape;
        return shape.Located(worldLocation, false);
    }
    public void Dispose() => worldLocation?.Dispose();
}
