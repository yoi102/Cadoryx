namespace Cadoryx.Db.Features;

/// <summary>Placement access for the directly placed primitive solids (box, cylinder, sphere, cone, torus, wedge).</summary>
public static class PrimitiveRecipes
{
    public static bool IsPrimitive(GeometryRecipe recipe)=>recipe is BoxRecipe or CylinderRecipe or SphereRecipe or ConeRecipe or TorusRecipe or WedgeRecipe;

    public static RigidTransform3d Placement(GeometryRecipe recipe)=>recipe switch
    {
        BoxRecipe r=>r.Placement,CylinderRecipe r=>r.Placement,SphereRecipe r=>r.Placement,
        ConeRecipe r=>r.Placement,TorusRecipe r=>r.Placement,WedgeRecipe r=>r.Placement,
        _=>throw CadMessage.Failure("Db.UnsupportedBodyPlacement","Unsupported body placement.")
    };

    public static GeometryRecipe WithPlacement(GeometryRecipe recipe,RigidTransform3d placement)=>recipe switch
    {
        BoxRecipe r=>r with{Placement=placement},CylinderRecipe r=>r with{Placement=placement},SphereRecipe r=>r with{Placement=placement},
        ConeRecipe r=>r with{Placement=placement},TorusRecipe r=>r with{Placement=placement},WedgeRecipe r=>r with{Placement=placement},
        _=>throw CadMessage.Failure("Db.UnsupportedBodyPlacement","Unsupported body placement.")
    };
}
