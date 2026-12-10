namespace Cadoryx.Db.Features;

/// <summary>
/// 2026-12-10 (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): a feature whose result is a sheet-metal body of one thickness, made of
/// planar faces joined by bends, which flat-pattern views and the flat DXF develop by unfolding the body itself (the general skin walk
/// of Unfold, from its largest planar face) with <see cref="KFactor"/>. The base flange (<see cref="SheetMetalRecipe"/>) is developed
/// from its own recipe instead. A feature that leaves a body of its source sheet takes the K-factor of that sheet when it is made.
/// </summary>
public interface ISheetMetalFeatureRecipe
{
    /// <summary>The K-factor the bends of the body are developed with.</summary>
    double KFactor {get;}
}
