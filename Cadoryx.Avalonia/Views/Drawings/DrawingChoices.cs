using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db;

namespace Cadoryx.Ava.Views.Drawings;

// The choices of the technical drawing window's lists (Cadoryx.wpf/Views/TechnicalDrawing*.cs, where they are private records shown by
// DisplayMemberPath="Name"). A list here shows an item by its ToString, which is its name: Avalonia's default item template, without a
// binding found by name (NativeAOT).

/// <summary>A choice of a drawing window list: a value and the name the list shows.</summary>
public abstract record DrawingChoice(string Name)
{
    public sealed override string ToString()=>Name;
}
/// <summary>A kind of view to add; 2026-12-10: a section is straight, stepped or aligned (<see cref="Path"/>).</summary>
public sealed record ViewChoice(DrawingViewKind Kind,string Name,DrawingSectionPathKind? Path=null):DrawingChoice(Name);
/// <summary>A kind of size to add; 2026-12-09: the chamfer choice is an angle that gives the chamfer's legs too.</summary>
public sealed record MeasureChoiceItem(DrawingMeasureKind Kind,string Name,bool Chamfer=false):DrawingChoice(Name);
public sealed record DatumChoice(TopologyKind Kind,string Name):DrawingChoice(Name);
public sealed record UnitChoiceItem(LengthUnit Unit,string Name):DrawingChoice(Name);
public sealed record HatchRuleChoice(MaterialId? Material,string Name):DrawingChoice(Name);
public sealed record PaperChoiceItem(DrawingPaperFormat? Paper,string Name):DrawingChoice(Name);
public sealed record ProjectionChoiceItem(DrawingProjectionMethod Method,string Name):DrawingChoice(Name);
public sealed record CaptionChoiceItem(DrawingCaptionLanguage Language,string Name):DrawingChoice(Name);
public sealed record AnnotationChoice(int Kind,string Name):DrawingChoice(Name);
public sealed record CharacteristicChoice(DrawingGeometricCharacteristic Kind,string Name):DrawingChoice(Name);
public sealed record TargetChoice(DrawingToleranceTarget Kind,string Name):DrawingChoice(Name);
public sealed record ConditionChoice(DrawingMaterialCondition Kind,string Name):DrawingChoice(Name);
public sealed record ManufacturingDatumChoice(DrawingDatumFeatureType Kind,string Name):DrawingChoice(Name);
/// <summary>An annotation of the sheet: its kind (0 datum, 1 control frame, 2 balloon, 3 weld, 4 surface finish, 5 centre line) and record.</summary>
public sealed record AnnotationRow(Guid Id,int Kind,object Value,string Name):DrawingChoice(Name);
public sealed record HoleCoordinateChoice(Guid? Id,string Name):DrawingChoice(Name);
public sealed record WeldChoice<T>(T Kind,string Name):DrawingChoice(Name);
public sealed record PrintScaleItem(double? Percent,string Name):DrawingChoice(Name);
public sealed record ContentChoice(Guid Id,string Name,bool Note):DrawingChoice(Name);
public sealed record ContentKindChoice(bool Note,string Name):DrawingChoice(Name);
