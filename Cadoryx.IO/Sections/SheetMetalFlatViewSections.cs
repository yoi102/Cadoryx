using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using MessagePack;

namespace Cadoryx.IO.Sections;

/// <summary>
/// 2026-12-10, step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (drawings and data): flat-pattern views of sheet-metal bodies in the drawing
/// section: a view's turn and flip (<see cref="PackDrawingView"/> key 17) and its developed blank (key 18), and a sheet's bend tables
/// and flat sizes (<see cref="PackDrawingSheet"/> key 20). A file that carries any of them declares <see cref="SheetMetalFlatViewCapability.Name"/>
/// and is written as <see cref="ExtendedModelingCapability.DrawingDataVersion"/>, so an older reader refuses it instead of losing it.
/// </summary>
[MessagePackObject] public sealed record PackFlatOrientation([property:Key(0)] int Turns,[property:Key(1)] bool Flipped);
[MessagePackObject] public sealed record PackFlatPattern([property:Key(0)] double Thickness,[property:Key(1)] double KFactor,
    [property:Key(2)] PackFlatLoop[] Loops,[property:Key(3)] PackFlatBend[] Bends,
    // 2026-12-10 (step 4): the forming tools' instances on the blank (see SheetMetalFormSections.cs).
    [property:Key(4)] PackFlatForm[]? Forms=null);
[MessagePackObject] public sealed record PackFlatLoop([property:Key(0)] bool Outer,[property:Key(1)] PackFlatCurve[] Curves);
/// <summary>A curve: <c>Ends</c> are start and end; an arc or circle adds its centre, radius, start angle and sweep; a spline its degree, knots, poles and weights.</summary>
[MessagePackObject] public sealed record PackFlatCurve([property:Key(0)] int Kind,[property:Key(1)] double[] Ends,
    [property:Key(2)] double[]? Center=null,[property:Key(3)] double Radius=0,[property:Key(4)] double StartAngle=0,[property:Key(5)] double Sweep=0,
    [property:Key(6)] int Degree=0,[property:Key(7)] double[]? Knots=null,[property:Key(8)] double[]? Poles=null,[property:Key(9)] double[]? Weights=null);
[MessagePackObject] public sealed record PackFlatBend([property:Key(0)] double[] Line,[property:Key(1)] int Direction,[property:Key(2)] double Angle,
    [property:Key(3)] double InnerRadius,[property:Key(4)] double EndInnerRadius,[property:Key(5)] double Allowance,[property:Key(6)] double KFactor);
[MessagePackObject] public sealed record PackSheetFlatData([property:Key(0)] PackBendTable[] BendTables,[property:Key(1)] PackFlatSize[] Sizes);
[MessagePackObject] public sealed record PackBendTable([property:Key(0)] Guid Id,[property:Key(1)] Guid View,[property:Key(2)] string Name,[property:Key(3)] double[] Position);
[MessagePackObject] public sealed record PackFlatSize([property:Key(0)] Guid Id,[property:Key(1)] Guid View,[property:Key(2)] int Kind,
    [property:Key(3)] int[]? First,[property:Key(4)] int[]? Second,[property:Key(5)] double[] Text,[property:Key(6)] double Value,[property:Key(7)] string? Stale=null);

/// <summary>Reader capability for flat-pattern views, bend tables and flat sizes (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5).</summary>
public static class SheetMetalFlatViewCapability
{
    public const string Name="cadoryx.sheet-metal-flat-views.1";
    public static bool Uses(DocumentSnapshot snapshot)=>snapshot.DrawingSheets.Values.Any(s=>!s.BendTables.IsDefaultOrEmpty||!s.FlatSizes.IsDefaultOrEmpty||
        s.Views.Any(v=>v.Kind==DrawingViewKind.FlatPattern||v.FlatPattern is not null||v.FlatOrientation!=default));
}

internal static partial class MessagePackSections
{
    private static InvalidDataException MalformedFlat()=>new CadMessage("IO.MalformedFlatPattern","Malformed flat pattern.").Corrupt();
    private static double[] FlatPoints(params Point2d[] points)=>[..points.SelectMany(p=>new[]{p.X,p.Y})];
    private static ImmutableArray<Point2d> FlatPoints(double[]? values,int? count=null)
    {
        if(values is null||values.Length%2!=0||count is {} n&&values.Length!=2*n||values.Length>2*FlatPatternCurve.MaximumPoles)throw MalformedFlat();
        return [..Enumerable.Range(0,values.Length/2).Select(i=>new Point2d(values[2*i],values[2*i+1]))];
    }

    private static PackFlatOrientation? PackFlat(FlatPatternOrientation orientation)=>orientation==default?null:new(orientation.QuarterTurns,orientation.Flipped);
    private static FlatPatternOrientation Flat(PackFlatOrientation? orientation)=>orientation is null?default:new(orientation.Turns,orientation.Flipped);

    private static PackFlatPattern? PackFlat(SheetMetalFlatPattern? blank)=>blank is null?null:new(blank.ThicknessMm,blank.KFactor,
        [..blank.Loops.Select(l=>new PackFlatLoop(l.Outer,[..l.Curves.Select(PackFlat)]))],
        [..blank.Bends.Select(b=>new PackFlatBend(FlatPoints(b.Start,b.End),(int)b.Direction,b.AngleDegrees,b.InnerRadius,b.EndInnerRadius,b.Allowance,b.KFactor))],
        PackFlatForms(blank));
    private static PackFlatCurve PackFlat(FlatPatternCurve c)=>c.Kind switch
    {
        FlatPatternCurveKind.Line=>new((int)c.Kind,FlatPoints(c.Start,c.End)),
        FlatPatternCurveKind.Arc or FlatPatternCurveKind.Circle=>new((int)c.Kind,FlatPoints(c.Start,c.End),FlatPoints(c.Center),c.Radius,c.StartAngle,c.Sweep),
        _=>new((int)c.Kind,FlatPoints(c.Start,c.End),Degree:c.Degree,Knots:[..c.Knots],Poles:FlatPoints(c.Poles.ToArray()),Weights:[..c.Weights])
    };

    private static SheetMetalFlatPattern? Flat(PackFlatPattern? blank)
    {
        if(blank is null)return null;
        if(blank.Loops is null||blank.Bends is null||blank.Loops.Length>SheetMetalFlatPattern.MaximumCurves||blank.Bends.Length>SheetMetalFlatPattern.MaximumBends)throw MalformedFlat();
        var loops=blank.Loops.Select(l=>l?.Curves is null?throw MalformedFlat():new FlatPatternLoop(l.Outer,[..l.Curves.Select(Flat)])).ToImmutableArray();
        var bends=blank.Bends.Select(b=>
        {
            if(b?.Line is not {Length:4})throw MalformedFlat();
            var line=FlatPoints(b.Line,2);
            return new FlatPatternBend(line[0],line[1],(SheetMetalBendDirection)b.Direction,b.Angle,b.InnerRadius,b.EndInnerRadius,b.Allowance,b.KFactor);
        }).ToImmutableArray();
        var result=new SheetMetalFlatPattern(blank.Thickness,blank.KFactor,loops,bends){Forms=FlatForms(blank.Forms)};
        try{result.Validate();}catch(CadValidationException error){throw new CadMessage("IO.MalformedFlatPattern","Malformed flat pattern.").Corrupt(error);}
        return result;
    }
    private static FlatPatternCurve Flat(PackFlatCurve? c)
    {
        if(c?.Ends is not {Length:4}||!Enum.IsDefined((FlatPatternCurveKind)c.Kind))throw MalformedFlat();
        var ends=FlatPoints(c.Ends,2);
        return (FlatPatternCurveKind)c.Kind switch
        {
            FlatPatternCurveKind.Line=>FlatPatternCurve.Line(ends[0],ends[1]),
            FlatPatternCurveKind.Arc or FlatPatternCurveKind.Circle=>c.Center is {Length:2}?
                new FlatPatternCurve((FlatPatternCurveKind)c.Kind,ends[0],ends[1]){Center=new(c.Center[0],c.Center[1]),Radius=c.Radius,StartAngle=c.StartAngle,Sweep=c.Sweep}:throw MalformedFlat(),
            _=>c.Knots is null||c.Weights is null||c.Poles is null?throw MalformedFlat():
                new FlatPatternCurve(FlatPatternCurveKind.Spline,ends[0],ends[1]){Degree=c.Degree,Knots=[..c.Knots],Poles=FlatPoints(c.Poles),Weights=[..c.Weights]}
        };
    }

    private static PackSheetFlatData? PackFlat(TechnicalDrawingSheet sheet)=>sheet.BendTables.IsDefaultOrEmpty&&sheet.FlatSizes.IsDefaultOrEmpty?null:new(
        [..sheet.BendTables.Select(t=>new PackBendTable(t.Id,t.ViewId,t.Name,FlatPoints(t.PositionMm)))],
        [..sheet.FlatSizes.Select(s=>new PackFlatSize(s.Id,s.ViewId,(int)s.Kind,s.First is {} a?[a.Loop,a.Index]:null,s.Second is {} b?[b.Loop,b.Index]:null,
            FlatPoints(s.TextPositionMm),s.Value,s.StaleReason))]);
    private static (ImmutableArray<DrawingBendTable> Tables,ImmutableArray<DrawingFlatSize> Sizes) Flat(PackSheetFlatData? data)
    {
        if(data is null)return([],[]);
        if(data.BendTables is null||data.Sizes is null||data.BendTables.Length>SheetMetalFlatViews.MaximumBendTables||data.Sizes.Length>SheetMetalFlatViews.MaximumSizes)throw MalformedFlat();
        static DrawingFlatPick? Pick(int[]? pick)=>pick switch{null=>null,{Length:2}=>new DrawingFlatPick(pick[0],pick[1]),_=>throw MalformedFlat()};
        return([..data.BendTables.Select(t=>t?.Name is null||t.Position is not {Length:2}?throw MalformedFlat():new DrawingBendTable(t.Id,t.View,t.Name,new(t.Position[0],t.Position[1])))],
            [..data.Sizes.Select(s=>s?.Text is not {Length:2}?throw MalformedFlat():
                new DrawingFlatSize(s.Id,s.View,(DrawingFlatSizeKind)s.Kind,Pick(s.First),Pick(s.Second),new(s.Text[0],s.Text[1]),s.Value,s.Stale))]);
    }
}
