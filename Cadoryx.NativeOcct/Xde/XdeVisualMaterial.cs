namespace Cadoryx.NativeOcct.Xde;

/// <summary>Defines the alpha behavior of an XDE visualization material.</summary>
public enum XdeAlphaMode
{
    /// <summary>Lets the provider infer blending from the base color alpha.</summary>
    BlendAuto = -1,
    /// <summary>Renders the material as fully opaque.</summary>
    Opaque = 0,
    /// <summary>Rejects fragments below the alpha cutoff.</summary>
    Mask = 1,
    /// <summary>Uses alpha blending.</summary>
    Blend = 2,
    /// <summary>Combines alpha masking and blending.</summary>
    MaskBlend = 3
}

/// <summary>Copied metallic-roughness XDE visualization material.</summary>
public sealed record XdeVisualMaterial(
    string Name,
    XdeColor BaseColor,
    double Metallic,
    double Roughness,
    ModelPoint EmissiveFactor,
    double RefractionIndex = 1.5,
    XdeAlphaMode AlphaMode = XdeAlphaMode.BlendAuto,
    double AlphaCutoff = 0.5)
{
    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(Name);
        BaseColor.Validate();
        Unit(Metallic, nameof(Metallic));
        Unit(Roughness, nameof(Roughness));
        Unit(EmissiveFactor.X, nameof(EmissiveFactor));
        Unit(EmissiveFactor.Y, nameof(EmissiveFactor));
        Unit(EmissiveFactor.Z, nameof(EmissiveFactor));
        Unit(AlphaCutoff, nameof(AlphaCutoff));
        if (!double.IsFinite(RefractionIndex) || RefractionIndex is < 1 or > 3)
            throw new ArgumentOutOfRangeException(nameof(RefractionIndex));
        if (!Enum.IsDefined(AlphaMode)) throw new ArgumentOutOfRangeException(nameof(AlphaMode));
    }

    private static void Unit(double value, string name)
    {
        if (!double.IsFinite(value) || value is < 0 or > 1)
            throw new ArgumentOutOfRangeException(name, "The value must be in [0,1].");
    }
}
