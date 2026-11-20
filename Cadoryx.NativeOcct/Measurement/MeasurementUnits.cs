using System.Globalization;

namespace Cadoryx.NativeOcct.Measurement;

/// <summary>Application model/display units; independent of the geometry binding.</summary>
public sealed record MeasurementUnits
{
    public MeasurementUnits(string modelLengthUnit = "mm", string displayLengthUnit = "mm",
        string modelAngleUnit = "rad", string displayAngleUnit = "deg", int decimalPlaces = 3)
    {
        ModelLengthUnit = NormalizeLength(modelLengthUnit);
        DisplayLengthUnit = NormalizeLength(displayLengthUnit);
        ModelAngleUnit = NormalizeAngle(modelAngleUnit);
        DisplayAngleUnit = NormalizeAngle(displayAngleUnit);
        if (decimalPlaces is < 0 or > 15) throw new ArgumentOutOfRangeException(nameof(decimalPlaces));
        DecimalPlaces = decimalPlaces;
    }

    public string ModelLengthUnit { get; }
    public string DisplayLengthUnit { get; }
    public string ModelAngleUnit { get; }
    public string DisplayAngleUnit { get; }
    public int DecimalPlaces { get; }

    public double ConvertLength(double value) => value * LengthMetres(ModelLengthUnit) / LengthMetres(DisplayLengthUnit);
    public double ConvertArea(double value)
    {
        double scale = LengthMetres(ModelLengthUnit) / LengthMetres(DisplayLengthUnit);
        return value * scale * scale;
    }
    public double ConvertVolume(double value)
    {
        double scale = LengthMetres(ModelLengthUnit) / LengthMetres(DisplayLengthUnit);
        return value * scale * scale * scale;
    }
    public double ConvertAngle(double value)
    {
        double radians = ModelAngleUnit == "rad" ? value : value * Math.PI / 180;
        return DisplayAngleUnit == "rad" ? radians : radians * 180 / Math.PI;
    }
    public string FormatLength(double value) => $"{ConvertLength(value).ToString($"F{DecimalPlaces}", CultureInfo.InvariantCulture)} {DisplayLengthUnit}";
    public string FormatAngle(double value) => $"{ConvertAngle(value).ToString($"F{DecimalPlaces}", CultureInfo.InvariantCulture)} {DisplayAngleUnit}";

    private static string NormalizeLength(string unit) => unit.Trim().ToLowerInvariant() switch
    {
        "mm" or "millimeter" or "millimetre" => "mm",
        "cm" or "centimeter" or "centimetre" => "cm",
        "m" or "meter" or "metre" => "m",
        "in" or "inch" => "in",
        "ft" or "foot" => "ft",
        _ => throw new ArgumentException($"Unsupported length unit '{unit}'.", nameof(unit))
    };
    private static string NormalizeAngle(string unit) => unit.Trim().ToLowerInvariant() switch
    {
        "rad" or "radian" => "rad",
        "deg" or "degree" => "deg",
        _ => throw new ArgumentException($"Unsupported angle unit '{unit}'.", nameof(unit))
    };
    private static double LengthMetres(string unit) => unit switch
    {
        "mm" => .001, "cm" => .01, "m" => 1, "in" => .0254, "ft" => .3048,
        _ => throw new InvalidOperationException($"Unsupported normalized length unit '{unit}'.")
    };
}
