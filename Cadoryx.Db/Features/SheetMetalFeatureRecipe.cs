namespace Cadoryx.Db.Features;

/// <summary>
/// 2026-12-10 (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): a feature whose result is a sheet-metal body of one thickness, made of
/// planar faces joined by bends, which flat-pattern views and the flat DXF develop by unfolding the body itself (the general skin walk
/// of Unfold, from its largest planar face) with <see cref="KFactor"/>. The base flange (<see cref="SheetMetalRecipe"/>) is developed
/// from its own recipe instead. A feature made on a body of a sheet takes the bend radius and K-factor of that sheet when it is made
/// (<see cref="SheetMetalSource.Defaults"/>); they are its own values afterwards, which parameters can link to the sheet's.
/// </summary>
public interface ISheetMetalFeatureRecipe
{
    /// <summary>The K-factor the bends of the body are developed with.</summary>
    double KFactor {get;}
    /// <summary>The inner bend radius that sheet-metal features made on this body start from.</summary>
    double BendRadius {get;}
}

/// <summary>2026-12-10: the sheet a body belongs to, for features made on it.</summary>
public static class SheetMetalSource
{
    /// <summary>The inner bend radius and K-factor of the sheet-metal feature that made <paramref name="body"/>, or null when the body
    /// is not made by one (Unfold leaves a flat body without a bend radius).</summary>
    public static (double BendRadius,double KFactor)? Defaults(DocumentSnapshot document,BodyId body)=>
        document.Bodies.TryGetValue(body,out var value)&&value.Producer is {} producer&&document.Features.TryGetValue(producer,out var feature)?
            feature.Recipe switch{SheetMetalRecipe sheet=>(sheet.BendRadius,sheet.KFactor),ISheetMetalFeatureRecipe made=>(made.BendRadius,made.KFactor),_=>null}:null;
}
