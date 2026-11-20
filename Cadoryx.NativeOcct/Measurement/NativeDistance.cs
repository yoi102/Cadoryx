using OCCT;
using Cadoryx.NativeOcct.Surfaces;

namespace Cadoryx.NativeOcct.Measurement;

public readonly record struct ModelDistance(double Distance, ModelPoint PointOnFirst,
    ModelPoint PointOnSecond, int SolutionCount);

/// <summary>An independent owning support pair, with original native parameters.</summary>
public sealed class ModelDistanceSolution : IDisposable
{
    internal ModelDistanceSolution(double distance, DistanceWitness witness, bool inner)
    {
        Distance = distance; PointOnFirst = witness.FirstPoint; PointOnSecond = witness.SecondPoint;
        FirstSupportKind = witness.FirstType; SecondSupportKind = witness.SecondType;
        FirstSupport = witness.FirstSupport; SecondSupport = witness.SecondSupport;
        FirstEdgeParameter = witness.FirstType == BRepExtrema_SupportType.BRepExtrema_IsOnEdge ? witness.First.U : null;
        SecondEdgeParameter = witness.SecondType == BRepExtrema_SupportType.BRepExtrema_IsOnEdge ? witness.Second.U : null;
        FirstFaceParameters = witness.FirstType == BRepExtrema_SupportType.BRepExtrema_IsInFace ? (witness.First.U, witness.First.V) : null;
        SecondFaceParameters = witness.SecondType == BRepExtrema_SupportType.BRepExtrema_IsInFace ? (witness.Second.U, witness.Second.V) : null;
        IsInnerSolution = inner;
    }
    public double Distance { get; }
    public ModelPoint PointOnFirst { get; }
    public ModelPoint PointOnSecond { get; }
    public BRepExtrema_SupportType FirstSupportKind { get; }
    public BRepExtrema_SupportType SecondSupportKind { get; }
    public TopoDS_Shape FirstSupport { get; }
    public TopoDS_Shape SecondSupport { get; }
    public double? FirstEdgeParameter { get; }
    public double? SecondEdgeParameter { get; }
    public (double U, double V)? FirstFaceParameters { get; }
    public (double U, double V)? SecondFaceParameters { get; }
    public bool IsInnerSolution { get; }
    public void Dispose() { FirstSupport.Dispose(); SecondSupport.Dispose(); }
}

public sealed class ModelDistanceInspection : IDisposable
{
    internal ModelDistanceInspection(IReadOnlyList<ModelDistanceSolution> solutions, MeasurementUnits units)
    { Solutions = solutions; Units = units; }
    public IReadOnlyList<ModelDistanceSolution> Solutions { get; }
    public MeasurementUnits Units { get; }
    public double Distance => Solutions.Count == 0 ? double.NaN : Solutions[0].Distance;
    public double DisplayValue => Units.ConvertLength(Distance);
    public string DisplayText => Units.FormatLength(Distance);
    public void Dispose() { foreach (var solution in Solutions) solution?.Dispose(); }
}

public static class NativeDistance
{
    public static ModelDistance DistanceTo(this TopoDS_Shape first, TopoDS_Shape second)
    {
        using var query = CreateQuery(first, second);
        return new(query.Distance, query.PointOnFirst(1), query.PointOnSecond(1), query.Count);
    }

    public static ModelDistanceInspection InspectDistanceTo(this TopoDS_Shape first, TopoDS_Shape second,
        MeasurementUnits? units = null)
    {
        using var query = CreateQuery(first, second);
        var solutions = new List<ModelDistanceSolution>(query.Count);
        try
        {
            for (int index = 1; index <= query.Count; ++index)
            {
                var witness = query.CopySolution(index);
                try
                {
                    solutions.Add(new ModelDistanceSolution(query.Distance, witness, query.IsInnerSolution));
                }
                catch { witness?.Dispose(); throw; }
            }
            return new(solutions.AsReadOnly(), units ?? new());
        }
        catch { foreach (var solution in solutions) solution?.Dispose(); throw; }
    }

    internal static PeriodicDistanceQuery CreateQuery(TopoDS_Shape first, TopoDS_Shape second)
    {
        RequireUsable(first); RequireUsable(second);
        var query = new PeriodicDistanceQuery(first, second);
        try
        {
            if (!query.IsDone || query.Count <= 0) throw new InvalidOperationException("OCCT exact distance did not produce a solution.");
            return query;
        }
        catch { query?.Dispose(); throw; }
    }

    private static void RequireUsable(TopoDS_Shape shape)
    {
        ArgumentNullException.ThrowIfNull(shape);
        if (shape.IsNull()) throw new ArgumentException("Distance inspection requires a non-null shape.", nameof(shape));
    }
}

internal struct DistanceParameters(double u, double v)
{
    internal double U = u, V = v;
    internal double this[int index]
    {
        readonly get => index == 0 ? U : V;
        set { if (index == 0) U = value; else V = value; }
    }
}

internal sealed class DistanceWitness(ModelPoint firstPoint, ModelPoint secondPoint,
    TopoDS_Shape firstSupport, TopoDS_Shape secondSupport,
    BRepExtrema_SupportType firstType, BRepExtrema_SupportType secondType,
    DistanceParameters first, DistanceParameters second) : IDisposable
{
    internal ModelPoint FirstPoint = firstPoint, SecondPoint = secondPoint;
    internal readonly TopoDS_Shape FirstSupport = firstSupport, SecondSupport = secondSupport;
    internal readonly BRepExtrema_SupportType FirstType = firstType, SecondType = secondType;
    internal DistanceParameters First = first, Second = second;
    internal double EdgeParameter => FirstType == BRepExtrema_SupportType.BRepExtrema_IsOnEdge ? First.U : Second.U;
    internal DistanceWitness Copy()
    {
        var a = new TopoDS_Shape(FirstSupport);
        TopoDS_Shape? b = null;
        try { b = new(SecondSupport); return new(FirstPoint, SecondPoint, a, b, FirstType, SecondType, First, Second); }
        catch { a?.Dispose(); b?.Dispose(); throw; }
    }
    public void Dispose() { FirstSupport.Dispose(); SecondSupport.Dispose(); }
}
