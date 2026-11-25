using System.Collections.Immutable;
using System.Globalization;
using OCCT;

namespace Cadoryx.NativeOcct.Xde;

public enum XdePmiKind { Length, Angle, Radius, Diameter, GeometricTolerance, Datum, Other }

/// <summary>
/// One semantic dimension, geometric tolerance or datum. Values are millimetres, angles degrees. Upper and lower are signed deviations; Fit is an
/// ISO 286 class. Name is the tolerance characteristic or the datum letter; Datums are the referenced letters in order.
/// </summary>
public sealed record XdePmi(XdePmiKind Kind, double Value, double? Upper = null, double? Lower = null, string? Fit = null, string? Name = null,
    bool DiameterZone = false, string MaterialCondition = "None")
{
    public ImmutableArray<string> Datums { get; init; } = [];
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"{Kind} {Name}{(Kind == XdePmiKind.Datum ? "" : Math.Round(Value, 6).ToString("0.######", CultureInfo.InvariantCulture))}{(Upper is { } u ? $" {Math.Round(u, 6):+0.######;-0.######;0}" : "")}{(Lower is { } l ? $"/{Math.Round(l, 6):+0.######;-0.######;0}" : "")}{(Fit is null ? "" : " " + Fit)}{(DiameterZone ? " dia" : "")}{(MaterialCondition == "None" ? "" : " " + MaterialCondition)}{(Datums.IsEmpty ? "" : " |" + string.Join("|", Datums))}");
}

/// <summary>Semantic PMI (AP242 dimensions, tolerances and datums) on subshapes of definitions.</summary>
public sealed partial class XdeDocument
{
    private TDF_Label SubShapeLabel(string entry, TopoDS_Shape member)
    {
        using var label = Resolve(entry);
        using var main = document.Main();
        using var shapes = Handle_XCAFDoc_DocumentTool.ShapeTool(main);
        var found = new TDF_Label();
        if (shapes.FindSubShape(label, member, found)) return found;
        found.Dispose();
        var added = shapes.AddSubShape(label, member);
        if (added.IsNull()) { added.Dispose(); throw new InvalidOperationException("The PMI face is not a member of its definition."); }
        return added;
    }

    /// <summary>Adds a dimension on one face, or between two.</summary>
    public void AddDimension(string entry, TopoDS_Shape first, TopoDS_Shape? second, XdePmi pmi)
    {
        RequireCommand();
        using var main = document.Main();
        using var tool = Handle_XCAFDoc_DocumentTool.DimTolTool(main);
        using var a = SubShapeLabel(entry, first);
        using var b = second is null ? null : SubShapeLabel(entry, second);
        using var label = tool.AddDimension();
        if (b is null) tool.SetDimension(a, label); else tool.SetDimension(a, b, label);
        using var attribute = Handle_XCAFDoc_Dimension.Set(label);
        using var value = Handle_XCAFDimTolObjects_DimensionObject.Create();
        value.SetType(pmi.Kind switch
        {
            XdePmiKind.Length => XCAFDimTolObjects_DimensionType.XCAFDimTolObjects_DimensionType_Location_LinearDistance,
            XdePmiKind.Angle => XCAFDimTolObjects_DimensionType.XCAFDimTolObjects_DimensionType_Location_Angular,
            XdePmiKind.Radius => XCAFDimTolObjects_DimensionType.XCAFDimTolObjects_DimensionType_Size_Radius,
            XdePmiKind.Diameter => XCAFDimTolObjects_DimensionType.XCAFDimTolObjects_DimensionType_Size_Diameter,
            _ => throw new ArgumentOutOfRangeException(nameof(pmi))
        });
        // The file has radians, which the writer takes as given; the reader turns them back into degrees.
        double unit = pmi.Kind == XdePmiKind.Angle ? Math.PI / 180 : 1;
        value.SetValue(pmi.Value * unit);
        // OCCT keeps the lower deviation as a magnitude and writes it negative.
        if (pmi.Upper is { } upper) { value.SetUpperTolValue(upper * unit); value.SetLowerTolValue(-(pmi.Lower ?? 0) * unit); }
        else if (pmi.Fit is { } fit)
        {
            int digits = fit.IndexOfAny([.. "0123456789"]);
            value.SetClassOfTolerance(char.IsUpper(fit[0]),
                Enum.Parse<XCAFDimTolObjects_DimensionFormVariance>("XCAFDimTolObjects_DimensionFormVariance_" + fit[..digits].ToUpperInvariant()),
                // The STEP writer of OCCT 8.0.1 writes the grade two too high; the read-back of every export checks the result.
                Enum.Parse<XCAFDimTolObjects_DimensionGrade>("XCAFDimTolObjects_DimensionGrade_IT" + (int.Parse(fit[digits..], CultureInfo.InvariantCulture) - 2).ToString(CultureInfo.InvariantCulture)));
        }
        attribute.SetObject(value);
    }

    /// <summary>Adds a datum feature.</summary>
    public void AddDatum(string entry, TopoDS_Shape member, string name)
    {
        RequireCommand();
        using var main = document.Main();
        using var tool = Handle_XCAFDoc_DocumentTool.DimTolTool(main);
        using var a = SubShapeLabel(entry, member);
        using var label = tool.AddDatum();
        using var sequence = new NCollection_Sequence_TDF_Label();
        sequence.Append(a);
        tool.SetDatum(sequence, label);
        using var attribute = Handle_XCAFDoc_Datum.Set(label);
        using var value = Handle_XCAFDimTolObjects_DatumObject.Create();
        using var text = Handle_TCollection_HAsciiString.Create(name);
        value.SetName(text);
        attribute.SetObject(value);
    }

    /// <summary>Adds a geometric tolerance referring to datums already added, in order.</summary>
    public void AddGeometricTolerance(string entry, TopoDS_Shape member, XdePmi pmi, IReadOnlyList<(string Name, TopoDS_Shape Member, string Entry)> datums)
    {
        RequireCommand();
        using var main = document.Main();
        using var tool = Handle_XCAFDoc_DocumentTool.DimTolTool(main);
        using var a = SubShapeLabel(entry, member);
        using var label = tool.AddGeomTolerance();
        tool.SetGeomTolerance(a, label);
        using var attribute = Handle_XCAFDoc_GeomTolerance.Set(label);
        using var value = Handle_XCAFDimTolObjects_GeomToleranceObject.Create();
        value.SetType(Enum.Parse<XCAFDimTolObjects_GeomToleranceType>("XCAFDimTolObjects_GeomToleranceType_" + pmi.Name));
        value.SetValue(pmi.Value);
        if (pmi.DiameterZone) value.SetTypeOfValue(XCAFDimTolObjects_GeomToleranceTypeValue.XCAFDimTolObjects_GeomToleranceTypeValue_Diameter);
        if (pmi.MaterialCondition != "None")
            value.SetMaterialRequirementModifier(Enum.Parse<XCAFDimTolObjects_GeomToleranceMatReqModif>("XCAFDimTolObjects_GeomToleranceMatReqModif_" + pmi.MaterialCondition));
        attribute.SetObject(value);
        for (int i = 0; i < datums.Count; i++)
        {
            // Each reference is its own datum label carrying its place in the frame.
            using var reference = tool.AddDatum();
            using var sequence = new NCollection_Sequence_TDF_Label();
            using var owner = SubShapeLabel(datums[i].Entry, datums[i].Member);
            sequence.Append(owner);
            tool.SetDatum(sequence, reference);
            using var datum = Handle_XCAFDoc_Datum.Set(reference);
            using var datumValue = Handle_XCAFDimTolObjects_DatumObject.Create();
            using var text = Handle_TCollection_HAsciiString.Create(datums[i].Name);
            datumValue.SetName(text);
            datumValue.SetPosition(i + 1);
            datum.SetObject(datumValue);
            tool.SetDatumToGeomTol(reference, label);
        }
    }

    /// <summary>Every semantic dimension, tolerance and datum of the document, sorted so that two documents can be compared.</summary>
    public ImmutableArray<XdePmi> GetPmi()
    {
        using var main = document.Main();
        using var tool = Handle_XCAFDoc_DocumentTool.DimTolTool(main);
        var result = new List<XdePmi>();
        IEnumerable<TDF_Label> Each(Action<NCollection_Sequence_TDF_Label> fill)
        {
            using var sequence = new NCollection_Sequence_TDF_Label();
            fill(sequence);
            for (int i = 1; i <= sequence.Length(); i++) yield return sequence.Value(i);
        }
        foreach (var label in Each(tool.GetDimensionLabels))
            using (label)
            {
                using var attribute = Handle_XCAFDoc_Dimension.Set(label);
                using var value = attribute.GetObject();
                if (value.IsNull()) continue;
                var kind = value.GetType() switch
                {
                    XCAFDimTolObjects_DimensionType.XCAFDimTolObjects_DimensionType_Location_LinearDistance => XdePmiKind.Length,
                    XCAFDimTolObjects_DimensionType.XCAFDimTolObjects_DimensionType_Location_Angular => XdePmiKind.Angle,
                    XCAFDimTolObjects_DimensionType.XCAFDimTolObjects_DimensionType_Size_Radius => XdePmiKind.Radius,
                    XCAFDimTolObjects_DimensionType.XCAFDimTolObjects_DimensionType_Size_Diameter => XdePmiKind.Diameter,
                    _ => XdePmiKind.Other
                };
                // The reader converts the angle to degrees but leaves its tolerances in radians.
                double back = kind == XdePmiKind.Angle ? 180 / Math.PI : 1;
                var pmi = new XdePmi(kind, value.GetValue());
                if (value.IsDimWithPlusMinusTolerance()) pmi = pmi with { Upper = value.GetUpperTolValue() * back, Lower = -value.GetLowerTolValue() * back };
                else if (value.IsDimWithClassOfTolerance())
                {
                    bool hole = false;
                    XCAFDimTolObjects_DimensionFormVariance variance = default;
                    XCAFDimTolObjects_DimensionGrade grade = default;
                    if (value.GetClassOfTolerance(ref hole, ref variance, ref grade))
                    {
                        string letter = variance.ToString().Split('_')[^1], number = grade.ToString().Split("_IT")[^1];
                        pmi = pmi with { Fit = (hole ? letter : letter.ToLowerInvariant()) + number };
                    }
                }
                result.Add(pmi);
            }
        foreach (var label in Each(tool.GetGeomToleranceLabels))
            using (label)
            {
                using var attribute = Handle_XCAFDoc_GeomTolerance.Set(label);
                using var value = attribute.GetObject();
                if (value.IsNull()) continue;
                var datums = new List<(int Position, string Name)>();
                foreach (var reference in Each(s => Handle_XCAFDoc_DimTolTool.GetDatumOfTolerLabels(label, s)))
                    using (reference)
                    {
                        using var datum = Handle_XCAFDoc_Datum.Set(reference);
                        using var datumValue = datum.GetObject();
                        if (datumValue.IsNull()) continue;
                        using var name = datumValue.GetName();
                        datums.Add((datumValue.GetPosition(), Text(name)));
                    }
                result.Add(new(XdePmiKind.GeometricTolerance, value.GetValue(), Name: value.GetType().ToString().Split("_GeomToleranceType_")[^1],
                    DiameterZone: value.GetTypeOfValue() == XCAFDimTolObjects_GeomToleranceTypeValue.XCAFDimTolObjects_GeomToleranceTypeValue_Diameter,
                    MaterialCondition: value.GetMaterialRequirementModifier().ToString().Split('_')[^1])
                { Datums = [.. datums.OrderBy(d => d.Position).Select(d => d.Name)] });
            }
        var letters = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var label in Each(tool.GetDatumLabels))
            using (label)
            {
                using var attribute = Handle_XCAFDoc_Datum.Set(label);
                using var value = attribute.GetObject();
                if (value.IsNull()) continue;
                using var name = value.GetName();
                letters.Add(Text(name));
            }
        result.AddRange(letters.Select(l => new XdePmi(XdePmiKind.Datum, 0, Name: l)));
        return [.. result.OrderBy(p => p.ToString(), StringComparer.Ordinal)];
    }
}
