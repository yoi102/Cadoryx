using OCCT;

namespace Cadoryx.NativeOcct.Drawings;

public enum DrawingAlgorithm { Exact, Polygonal }
public enum DrawingVisibility { Visible, Hidden }
public enum DrawingEdgeCategory { Sharp, Smooth, Sewn, Outline, Isoparameter }

public readonly record struct DrawingProjection(ModelPoint Origin, ModelPoint ViewDirection,
    ModelPoint UpDirection, bool Perspective = false, double Focus = 1000)
{
    public static DrawingProjection Front => new(new(0, 0, 0), new(0, -1, 0), new(0, 0, 1));
    public static DrawingProjection Top => new(new(0, 0, 0), new(0, 0, 1), new(0, 1, 0));
    public static DrawingProjection Right => new(new(0, 0, 0), new(1, 0, 0), new(0, 0, 1));
    public static DrawingProjection Isometric => new(new(0, 0, 0), new(1, -1, 1), new(0, 0, 1));
}

public sealed record DrawingOptions
{
    public DrawingAlgorithm Algorithm { get; init; } = DrawingAlgorithm.Exact;
    public int IsoparameterCount { get; init; }
    public double Deflection { get; init; } = 0.1;
    public int SamplesPerCurve { get; init; } = 24;
}

public sealed record DrawingPolyline(IReadOnlyList<ModelPoint> Points, bool Closed);

public sealed class DrawingLayer : IDisposable
{
    internal DrawingLayer(DrawingEdgeCategory category, DrawingVisibility visibility, TopoDS_Shape shape)
        => (Category, Visibility, Shape) = (category, visibility, shape);

    public DrawingEdgeCategory Category { get; }
    public DrawingVisibility Visibility { get; }
    public TopoDS_Shape Shape { get; }
    public void Dispose() => Shape.Dispose();
}

public sealed class DrawingView : IDisposable
{
    private bool disposed;

    internal DrawingView(DrawingProjection projection, DrawingOptions options, DrawingLayer[] layers)
    {
        Projection = projection;
        Options = options;
        Layers = Array.AsReadOnly(layers);
    }

    public DrawingProjection Projection { get; }
    public DrawingOptions Options { get; }
    public IReadOnlyList<DrawingLayer> Layers { get; }

    public DrawingLayer GetLayer(DrawingEdgeCategory category, DrawingVisibility visibility)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return Layers.Single(layer => layer.Category == category && layer.Visibility == visibility);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var layer in Layers) layer?.Dispose();
    }
}
