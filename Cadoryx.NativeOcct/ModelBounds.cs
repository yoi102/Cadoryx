namespace Cadoryx.NativeOcct;

/// <summary>Coordinates retained by the application after native inspection ends.</summary>
public readonly record struct ModelPoint(double X, double Y, double Z);

public readonly record struct ModelBounds(ModelPoint Minimum, ModelPoint Maximum)
{
    public double SizeX => Maximum.X - Minimum.X;
    public double SizeY => Maximum.Y - Minimum.Y;
    public double SizeZ => Maximum.Z - Minimum.Z;
}
