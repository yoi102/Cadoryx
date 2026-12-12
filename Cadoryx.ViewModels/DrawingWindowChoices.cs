using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Lang.Strings;

namespace Cadoryx.ViewModels.Drawings;

/// <summary>A choice of a drawing window list: a value and the display name shown by both WPF and Avalonia lists.</summary>
public abstract record DrawingChoice(string Name)
{
    public sealed override string ToString() => Name;
}

/// <summary>A kind of view to add; a section is straight, stepped or aligned (<see cref="Path"/>).</summary>
public sealed record ViewChoice(DrawingViewKind Kind, string Name, DrawingSectionPathKind? Path = null) : DrawingChoice(Name);

/// <summary>A kind of size to add; the chamfer choice is an angle that gives the chamfer's legs too.</summary>
public sealed record MeasureChoiceItem(DrawingMeasureKind Kind, string Name, bool Chamfer = false) : DrawingChoice(Name);

public sealed record DatumChoice(TopologyKind Kind, string Name) : DrawingChoice(Name);
public sealed record UnitChoiceItem(LengthUnit Unit, string Name) : DrawingChoice(Name);
public sealed record HatchRuleChoice(MaterialId? Material, string Name) : DrawingChoice(Name);
public sealed record PaperChoiceItem(DrawingPaperFormat? Paper, string Name) : DrawingChoice(Name);
public sealed record ProjectionChoiceItem(DrawingProjectionMethod Method, string Name) : DrawingChoice(Name);
public sealed record CaptionChoiceItem(DrawingCaptionLanguage Language, string Name) : DrawingChoice(Name);
public sealed record AnnotationChoice(int Kind, string Name) : DrawingChoice(Name);
public sealed record CharacteristicChoice(DrawingGeometricCharacteristic Kind, string Name) : DrawingChoice(Name);
public sealed record TargetChoice(DrawingToleranceTarget Kind, string Name) : DrawingChoice(Name);
public sealed record ConditionChoice(DrawingMaterialCondition Kind, string Name) : DrawingChoice(Name);
public sealed record ManufacturingDatumChoice(DrawingDatumFeatureType Kind, string Name) : DrawingChoice(Name);

/// <summary>An annotation of the sheet: its kind (0 datum, 1 control frame, 2 balloon, 3 weld, 4 surface finish, 5 centre line) and record.</summary>
public sealed record AnnotationRow(Guid Id, int Kind, object Value, string Name) : DrawingChoice(Name);

public sealed record HoleCoordinateChoice(Guid? Id, string Name) : DrawingChoice(Name);
public sealed record WeldChoice<T>(T Kind, string Name) : DrawingChoice(Name);
public sealed record PrintScaleItem(double? Percent, string Name) : DrawingChoice(Name);
public sealed record ContentChoice(Guid Id, string Name, bool Note) : DrawingChoice(Name);
public sealed record ContentKindChoice(bool Note, string Name) : DrawingChoice(Name);

/// <summary>Shared localized option builders for the WPF and Avalonia technical drawing windows.</summary>
public static class DrawingWindowChoiceLists
{
    public static ViewChoice[] ViewChoices()
    {
        var strings = Strings.ResourceManager;
        var culture = System.Globalization.CultureInfo.CurrentUICulture;
        return Enum.GetValues<DrawingViewKind>()
            .Select(kind => new ViewChoice(kind, strings.GetString("DrawingView" + kind, culture) ?? kind.ToString()))
            .ToArray();
    }

    public static MeasureChoiceItem[] MeasureChoices()
    {
        var strings = Strings.ResourceManager;
        var culture = System.Globalization.CultureInfo.CurrentUICulture;
        return Enum.GetValues<DrawingMeasureKind>()
            .Select(kind => new MeasureChoiceItem(kind, strings.GetString("DrawingMeasure" + kind, culture) ?? kind.ToString()))
            .Append(new MeasureChoiceItem(DrawingMeasureKind.Angle, strings.GetString("DrawingMeasureChamfer", culture) ?? "Chamfer", true))
            .ToArray();
    }

    public static UnitChoiceItem[] UnitChoices() =>
    [
        new(LengthUnit.Millimeter, "mm"),
        new(LengthUnit.Centimeter, "cm"),
        new(LengthUnit.Meter, "m"),
        new(LengthUnit.Inch, "in")
    ];

    public static PaperChoiceItem[] PaperChoices() =>
        new[] { new PaperChoiceItem(null, Strings.DrawingLegacyTemplate) }
            .Concat(Enum.GetValues<DrawingPaperFormat>().Select(p =>
                new PaperChoiceItem(p, p == DrawingPaperFormat.Custom ? Strings.DrawingCustomPaper : p.ToString())))
            .ToArray();

    public static ProjectionChoiceItem[] ProjectionChoices() =>
    [
        new(DrawingProjectionMethod.FirstAngle, Strings.DrawingFirstAngle),
        new(DrawingProjectionMethod.ThirdAngle, Strings.DrawingThirdAngle)
    ];

    public static CaptionChoiceItem[] CaptionLanguageChoices() =>
    [
        new(DrawingCaptionLanguage.English, "English"),
        new(DrawingCaptionLanguage.Chinese, "中文"),
        new(DrawingCaptionLanguage.Japanese, "日本語")
    ];

    public static HatchRuleChoice[] HatchRuleChoices(DocumentSnapshot snapshot) =>
        new[] { new HatchRuleChoice(null, Strings.DrawingHatchDefault) }
            .Concat(snapshot.Materials.Values.OrderBy(m => m.Name).Select(m => new HatchRuleChoice(m.Id, m.Name)))
            .ToArray();

    public static string FirstStaleReason(TechnicalDrawingSheet sheet) =>
        sheet.Views.FirstOrDefault(v => v.StaleReason is not null)?.StaleReason
        ?? sheet.Dimensions.FirstOrDefault(d => d.StaleReason is not null)?.StaleReason
        ?? sheet.DatumSymbols.FirstOrDefault(d => d.StaleReason is not null)?.StaleReason
        ?? sheet.ControlFrames.FirstOrDefault(f => f.StaleReason is not null)?.StaleReason
        ?? sheet.Balloons.FirstOrDefault(b => b.StaleReason is not null)?.StaleReason
        ?? sheet.HoleTables.FirstOrDefault(t => t.StaleReason is not null)?.StaleReason
        ?? sheet.HoleTables.SelectMany(t => t.Rows).FirstOrDefault(r => r.StaleReason is not null)?.StaleReason
        ?? sheet.FlatSizes.FirstOrDefault(s => s.StaleReason is not null)?.StaleReason
        ?? string.Empty;
}
