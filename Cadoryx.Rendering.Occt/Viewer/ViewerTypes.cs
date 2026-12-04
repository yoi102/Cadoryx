namespace Cadoryx.Rendering.Occt;

// Application-owned viewer value contracts; every native operation is performed on OCCT.CSharp.Wrapper types.

public readonly record struct ViewerXyz(double X, double Y, double Z)
{
    internal bool IsFinite => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Z);
}

/// <summary>A linear RGB colour, as OCCT takes it; a colour picked on screen (sRGB) goes through <see cref="FromSrgb"/>.</summary>
public readonly record struct ViewerColor(double Red, double Green, double Blue)
{
    /// <summary>
    /// The linear colour that shows as the given screen (sRGB) colour. Colours written straight into a ViewerColor were
    /// drawn lighter than written, the gizmo's red, green and blue as pink, pale green and pale blue (2026-12-03).
    /// </summary>
    public static ViewerColor FromSrgb(double red, double green, double blue)
    {
        static double Linear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        return new(Linear(red), Linear(green), Linear(blue));
    }
    internal void Validate()
    {
        if (!double.IsFinite(Red) || !double.IsFinite(Green) || !double.IsFinite(Blue)
            || Red is < 0 or > 1 || Green is < 0 or > 1 || Blue is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(ViewerColor), "RGB components must be finite values from 0 to 1.");
    }
    internal global::OCCT.Quantity_Color ToNative()
    {
        Validate();
        return new(Red, Green, Blue, global::OCCT.Quantity_TypeOfColor.Quantity_TOC_RGB);
    }
}

/// <summary>The lines a shaded presentation draws along the boundaries of its faces (the shape's edges).</summary>
public sealed record ViewerEdgeStyle(ViewerColor Color, double Width)
{
    internal void Validate()
    {
        Color.Validate();
        if (!double.IsFinite(Width) || Width is < 0.5 or > 10)
            throw new ArgumentOutOfRangeException(nameof(Width), "Edge width must be a finite value from 0.5 to 10 pixels.");
    }
}

public sealed record ViewerCubeAppearance(
    string Front, string Back, string Left, string Right, string Top, string Bottom,
    string FontFamily = "Segoe UI", double FontHeight = 18, double IdleTransparency = 0.55);

public readonly record struct ViewerCameraState(ViewerXyz Eye, ViewerXyz Target, ViewerXyz Up, ViewerXyz Projection);
public readonly record struct ViewerPickRay(ViewerXyz Origin, ViewerXyz Direction);
public readonly record struct ViewerPixelPoint(int X, int Y);

public readonly record struct ViewerPlaneEquation(double A, double B, double C, double D)
{
    internal void Validate()
    {
        if (!double.IsFinite(A) || !double.IsFinite(B) || !double.IsFinite(C) || !double.IsFinite(D)
            || A * A + B * B + C * C <= 1e-24)
            throw new ArgumentOutOfRangeException(nameof(ViewerPlaneEquation),
                "Plane coefficients must be finite and the normal must be non-zero.");
    }
}

public enum ViewerTrihedronPosition { Center = 0, Top = 1, Bottom = 2, Left = 4, LeftUpper = 5, LeftLower = 6, Right = 8, RightUpper = 9, RightLower = 10 }
public enum ViewerDisplayMode { Wireframe = 0, Shaded = 1 }
public enum ViewerProjection { Front = 0, Back = 1, Top = 2, Bottom = 3, Left = 4, Right = 5, Axonometric = 6 }

/// <summary>Numeric values equal the original V3d_TypeOfOrientation axis values 0..25.</summary>
public enum ViewerCubeOrientation
{
    XPositive = 0, YPositive = 1, ZPositive = 2, XNegative = 3, YNegative = 4, ZNegative = 5,
    XPositiveYPositive = 6, XPositiveZPositive = 7, YPositiveZPositive = 8, XNegativeYNegative = 9,
    XNegativeYPositive = 10, XNegativeZNegative = 11, XNegativeZPositive = 12, YNegativeZNegative = 13,
    YNegativeZPositive = 14, XPositiveYNegative = 15, XPositiveZNegative = 16, YPositiveZNegative = 17,
    XPositiveYPositiveZPositive = 18, XPositiveYNegativeZPositive = 19, XPositiveYPositiveZNegative = 20,
    XNegativeYPositiveZPositive = 21, XPositiveYNegativeZNegative = 22, XNegativeYPositiveZNegative = 23,
    XNegativeYNegativeZPositive = 24, XNegativeYNegativeZNegative = 25
}
public enum ViewerCubeTurn { None = 0, Left = 1, Right = 2 }
public readonly record struct ViewerCubeHit(ViewerCubeOrientation? Orientation, ViewerCubeTurn Turn);
public enum ViewerSelectionMode { Replace = 0, Add = 1, Remove = 2, Toggle = 3 }
public enum ViewerPointerButton { Left = 0, Middle = 1, Right = 2 }
[Flags] public enum ViewerPointerButtons { None = 0, Left = 1, Middle = 2, Right = 4 }
[Flags] public enum ViewerModifierKeys { None = 0, Shift = 1, Control = 2, Alt = 4 }

[Flags]
public enum ViewerRenderingHealth { Healthy = 0, PresentationDataLost = 1, ContextUnavailable = 2, ContextInvalid = 4 }

public enum ViewerLightKind { Ambient, Directional, Positional, Spot }
public enum ViewerRenderMode { Raster, PathTracing }
public enum ViewerTransparencyMethod { Blend, WeightedOit }
public enum ViewerToneMapping { Disabled, Filmic }
public enum ViewerShading { Unlit = 0, Phong = 3, Pbr = 4 }
public enum ViewerFaceCulling { Automatic, DoubleSided, Back, Front }
public enum ViewerAlphaMode { Opaque, Mask, Blend, MaskBlend }
public enum ViewerTextureFilter { Nearest, Bilinear, Trilinear }
public enum ViewerTextureAnisotropy { Off, Fast, Middle, Quality }
public enum ViewerPixelFormat { Rgba8, Bgra8 }

public sealed record ViewerRenderCapabilities(int MaximumLights, int MaximumTextureSize, int MaximumDumpWidth,
    int MaximumDumpHeight, int MaximumTextureUnits, int MaximumMsaaSamples, bool SupportsPbr, bool SupportsPathTracing,
    bool SupportsSrgb, bool SupportsWeightedOit, bool SupportsWeightedOitMsaa, double MaximumAnisotropy);

public sealed record ViewerRenderProfile
{
    public ViewerShading Shading { get; init; } = ViewerShading.Phong;
    public ViewerRenderMode Mode { get; init; }
    public int MsaaSamples { get; init; }
    public double ResolutionScale { get; init; } = 1;
    public ViewerTransparencyMethod Transparency { get; init; }
    public double OitDepthFactor { get; init; }
    public ViewerToneMapping ToneMapping { get; init; }
    public double Exposure { get; init; }
    public double WhitePoint { get; init; } = 1;
    public int EnvironmentPower { get; init; } = 5;
    public int EnvironmentLevels { get; init; } = 4;
    public int DiffuseSamples { get; init; } = 64;
    public int SpecularSamples { get; init; } = 32;
    public double BakeProbability { get; init; } = .99;
}

public sealed record ViewerLightDefinition(ViewerLightKind Kind, ViewerColor Color)
{
    public double Intensity { get; init; } = 1;
    public bool Active { get; init; } = true;
    public bool Headlight { get; init; }
    /// <summary>The light casts shadows. Only a directional light that is not a headlight can.</summary>
    public bool CastShadows { get; init; }
    public ViewerXyz Position { get; init; }
    public ViewerXyz Direction { get; init; } = new(0, 0, -1);
    public double ConstantAttenuation { get; init; } = 1;
    public double LinearAttenuation { get; init; }
    public double Range { get; init; }
    public double SpotAngle { get; init; } = Math.PI / 6;
    public double Concentration { get; init; } = .5;
}

public sealed record ViewerReviewMaterial(ViewerColor Color)
{
    public double Alpha { get; init; } = 1;
    public double Metallic { get; init; }
    public double Roughness { get; init; } = .5;
    public double IndexOfRefraction { get; init; } = 1.5;
    public double Emission { get; init; }
}

public sealed record ViewerTextureMapping
{
    public bool Planar { get; init; }
    public ViewerPlaneEquation PlaneS { get; init; } = new(1, 0, 0, 0);
    public ViewerPlaneEquation PlaneT { get; init; } = new(0, 1, 0, 0);
    public double ScaleS { get; init; } = 1;
    public double ScaleT { get; init; } = 1;
    public double TranslationS { get; init; }
    public double TranslationT { get; init; }
    public double RotationDegrees { get; init; }
    public bool Repeat { get; init; }
    public ViewerTextureFilter Filter { get; init; } = ViewerTextureFilter.Bilinear;
    public ViewerTextureAnisotropy Anisotropy { get; init; }
}

public sealed record ViewerAppearanceProfile
{
    public ViewerReviewMaterial Front { get; init; } = new(new(1, 1, 1));
    public ViewerReviewMaterial Back { get; init; } = new(new(1, 1, 1));
    public bool DistinguishSides { get; init; }
    public ViewerShading Shading { get; init; } = ViewerShading.Phong;
    public ViewerFaceCulling Culling { get; init; } = ViewerFaceCulling.DoubleSided;
    public ViewerAlphaMode AlphaMode { get; init; } = ViewerAlphaMode.Opaque;
    public double AlphaCutoff { get; init; } = .5;
    public ViewerTextureMapping Mapping { get; init; } = new();
    /// <summary>
    /// Every drawer keeps the colour it showed before the override (the body's, a face's source style); the materials give only
    /// alpha and finish. Without a texture and without distinct sides.
    /// </summary>
    public bool KeepColors { get; init; }
}

public sealed record ViewerAppearanceSnapshot(ViewerAppearanceProfile Profile, ViewerTexture? Texture);

public sealed record ViewerReviewCamera(ViewerXyz Eye, ViewerXyz Target, ViewerXyz Up, double Aspect,
    double Scale, double FieldOfViewY, double NearPlane, double FarPlane, bool Perspective, bool AutoFitDepth);

public sealed class ViewerPixelImage
{
    private readonly byte[] pixels;
    public ViewerPixelImage(int width, int height, ReadOnlySpan<byte> pixels, int stride = 0,
        ViewerPixelFormat format = ViewerPixelFormat.Rgba8, bool bottomUp = false)
    {
        if (width <= 0 || height <= 0 || width > 16384 || height > 16384 || (long)width * height > 16777216)
            throw new ArgumentOutOfRangeException(nameof(width));
        if (stride == 0) stride = checked(width * 4);
        if (stride < width * 4 || (long)stride * height != pixels.Length || pixels.Length > 67108864 || !Enum.IsDefined(format))
            throw new ArgumentException("Invalid pixel buffer/stride/format.");
        Width = width; Height = height; Stride = stride; Format = format; BottomUp = bottomUp; this.pixels = pixels.ToArray();
    }
    public int Width { get; }
    public int Height { get; }
    public int Stride { get; }
    public ViewerPixelFormat Format { get; }
    public bool BottomUp { get; }
    public byte[] CopyPixels() => (byte[])pixels.Clone();
    internal ReadOnlySpan<byte> Pixels => pixels;
}

/// <summary>Display/model unit text for native PrsDim dimensions.</summary>
public sealed record ViewerDimensionUnits
{
    public ViewerDimensionUnits(string modelLengthUnit = "mm", string displayLengthUnit = "mm",
        string modelAngleUnit = "rad", string displayAngleUnit = "deg", int decimalPlaces = 3)
    {
        ModelLengthUnit = NormalizeLength(modelLengthUnit); DisplayLengthUnit = NormalizeLength(displayLengthUnit);
        ModelAngleUnit = NormalizeAngle(modelAngleUnit); DisplayAngleUnit = NormalizeAngle(displayAngleUnit);
        if (decimalPlaces is < 0 or > 15) throw new ArgumentOutOfRangeException(nameof(decimalPlaces));
        DecimalPlaces = decimalPlaces;
    }
    public string ModelLengthUnit { get; }
    public string DisplayLengthUnit { get; }
    public string ModelAngleUnit { get; }
    public string DisplayAngleUnit { get; }
    public int DecimalPlaces { get; }
    private static string NormalizeLength(string unit) => unit.Trim().ToLowerInvariant() switch
    {
        "mm" or "millimeter" or "millimetre" => "mm", "cm" or "centimeter" or "centimetre" => "cm",
        "m" or "meter" or "metre" => "m", "in" or "inch" => "in", "ft" or "foot" => "ft",
        _ => throw new ArgumentException($"Unsupported length unit '{unit}'.", nameof(unit))
    };
    private static string NormalizeAngle(string unit) => unit.Trim().ToLowerInvariant() switch
    {
        "rad" or "radian" => "rad", "deg" or "degree" => "deg",
        _ => throw new ArgumentException($"Unsupported angle unit '{unit}'.", nameof(unit))
    };
}

public enum ViewerDimensionKind { Length = 0, Angle = 1, Radius = 2, Diameter = 3 }

public sealed record ViewerDimensionStyle
{
    public ViewerDimensionUnits Units { get; init; } = new();
    public ViewerColor Color { get; init; } = new(1, 0.85, 0.1);
    public double Flyout { get; init; } = 10;
    public double LineWidth { get; init; } = 1.5;
    public double? CustomValue { get; init; }
    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(Units);
        Color.Validate();
        if (!double.IsFinite(Flyout)) throw new ArgumentOutOfRangeException(nameof(Flyout));
        if (!double.IsFinite(LineWidth) || LineWidth <= 0) throw new ArgumentOutOfRangeException(nameof(LineWidth));
        if (CustomValue is double value && !double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(CustomValue));
    }
}

public enum ViewerManipulatorMode { None = 0, Translation = 1, Rotation = 2, Scaling = 3, TranslationPlane = 4 }
public enum ViewerManipulatorAxis { X = 0, Y = 1, Z = 2 }
public enum ViewerManipulatorSkin { Shaded = 0, Flat = 1 }
[Flags]
public enum ViewerManipulatorModes
{
    None = 0, Translation = 1, Rotation = 2, Scaling = 4, TranslationPlane = 8,
    Rigid = Translation | Rotation | TranslationPlane, All = Translation | Rotation | Scaling | TranslationPlane
}

/// <summary>Placement of a manipulator: origin, main (Z) direction and X direction.</summary>
public readonly record struct ViewerAxis2(ViewerXyz Origin, ViewerXyz Direction, ViewerXyz XDirection)
{
    internal global::OCCT.gp_Ax2 ToNative()
    {
        if (!Origin.IsFinite || !Direction.IsFinite || !XDirection.IsFinite)
            throw new ArgumentOutOfRangeException(nameof(ViewerAxis2), "Axis values must be finite.");
        using var origin = new global::OCCT.gp_Pnt(Origin.X, Origin.Y, Origin.Z);
        using var main = new global::OCCT.gp_Dir(Direction.X, Direction.Y, Direction.Z);
        using var x = new global::OCCT.gp_Dir(XDirection.X, XDirection.Y, XDirection.Z);
        return new global::OCCT.gp_Ax2(origin, main, x);
    }
    internal static ViewerAxis2 FromNative(global::OCCT.gp_Ax2 value)
    {
        using var origin = value.Location(); using var main = value.Direction(); using var x = value.XDirection();
        return new(new(origin.X(), origin.Y(), origin.Z()), new(main.X(), main.Y(), main.Z()), new(x.X(), x.Y(), x.Z()));
    }
}

public sealed record ViewerManipulatorOptions
{
    public bool AdjustPosition { get; init; } = true;
    public bool AdjustSize { get; init; }
    public bool EnableModesOnAttach { get; init; } = true;
    public bool ActivationOnDetection { get; init; }
    public bool ZoomPersistence { get; init; }
    public ViewerManipulatorSkin Skin { get; init; } = ViewerManipulatorSkin.Shaded;
    public ViewerManipulatorModes EnabledModes { get; init; } = ViewerManipulatorModes.All;
    public double Size { get; init; } = 150.0;
    public double Gap { get; init; } = 20.0;
    public ViewerAxis2? Position { get; init; }
    internal void Validate()
    {
        if (!Enum.IsDefined(Skin)) throw new ArgumentOutOfRangeException(nameof(Skin));
        if ((EnabledModes & ~ViewerManipulatorModes.All) != 0) throw new ArgumentOutOfRangeException(nameof(EnabledModes));
        if (!double.IsFinite(Size) || Size is <= 0 or > 1_000_000) throw new ArgumentOutOfRangeException(nameof(Size));
        if (!double.IsFinite(Gap) || Gap < 0 || Gap > Size) throw new ArgumentOutOfRangeException(nameof(Gap));
    }
}

public sealed record ViewerManipulatorState(bool IsAttached, ViewerManipulatorMode ActiveMode, int ActiveAxis,
    bool HasActiveTransformation, bool ActivationOnDetection, bool ZoomPersistence, ViewerManipulatorSkin Skin,
    double Size, double Gap, ViewerAxis2 Position);
