using Cadoryx.Db;
using Cadoryx.Db.Features;

namespace Cadoryx.Rendering.Occt;

public sealed record SolidDimensionHandle(SolidDimension Dimension, Vector3d WorldPoint,
    Vector3d WorldAxis, double Value);

/// <summary>Placement-aware positions and screen-space axis projection for direct feature editing.</summary>
public static class SolidDimensionHandles
{
    public static IReadOnlyList<SolidDimensionHandle> Describe(GeometryRecipe recipe,RigidTransform3d occurrence)
    {
        occurrence.Validate();
        var placement=recipe switch
        {
            BoxRecipe b=>b.Placement,CylinderRecipe c=>c.Placement,ExtrudeRecipe e=>e.Placement,
            SphereRecipe s=>s.Placement,ConeRecipe k=>k.Placement,TorusRecipe t=>t.Placement,WedgeRecipe w=>w.Placement,
            RevolveRecipe r=>r.Placement,
            _=>throw new CadMessage("Ui.FeatureNoDimensionHandles","This feature has no solid dimension handles.").On(new NotSupportedException("This feature has no solid dimension handles."))
        };
        var world=occurrence*placement;
        SolidDimensionHandle At(SolidDimension dimension,Vector3d local,Vector3d axis,double value)=>
            new(dimension,world.Apply(local),world.Rotation.Rotate(axis),value);
        return recipe switch
        {
            BoxRecipe b=>[
                At(SolidDimension.BoxX,new(b.X,b.Y/2,b.Z/2),new(1,0,0),b.X),
                At(SolidDimension.BoxY,new(b.X/2,b.Y,b.Z/2),new(0,1,0),b.Y),
                At(SolidDimension.BoxZ,new(b.X/2,b.Y/2,b.Z),new(0,0,1),b.Z)],
            CylinderRecipe c=>[
                At(SolidDimension.CylinderRadius,new(c.Radius,0,c.Height/2),new(1,0,0),c.Radius),
                At(SolidDimension.CylinderHeight,new(0,0,c.Height),new(0,0,1),c.Height)],
            ExtrudeRecipe e=>ExtrudeHandles(e,At),
            RevolveRecipe r=>RevolveHandles(r,At),
            SphereRecipe s=>[At(SolidDimension.SphereRadius,new(s.Radius,0,0),new(1,0,0),s.Radius)],
            ConeRecipe k=>ConeHandles(k,At),
            TorusRecipe t=>[
                At(SolidDimension.TorusMajorRadius,new(t.MajorRadius,0,0),new(1,0,0),t.MajorRadius),
                At(SolidDimension.TorusMinorRadius,new(t.MajorRadius,0,t.MinorRadius),new(0,0,1),t.MinorRadius)],
            WedgeRecipe w=>WedgeHandles(w,At),
            _=>[]
        };
    }

    private static IReadOnlyList<SolidDimensionHandle> ExtrudeHandles(ExtrudeRecipe e,
        Func<SolidDimension,Vector3d,Vector3d,double,SolidDimensionHandle> at)
    {
        if(e.Options is {Side:ExtrusionSide.Negative})
            return [at(SolidDimension.ExtrudeDistance,new(0,0,-e.Distance),new(0,0,-1),e.Distance)];
        // A symmetric extrusion's handle sits at half the distance: one millimetre of distance moves it half a millimetre,
        // so its axis is half a unit long and the handle keeps up with the cursor (2026-12-14 audit).
        if(e.Options is {Side:ExtrusionSide.Symmetric})
            return [at(SolidDimension.ExtrudeDistance,new(0,0,e.Distance/2),new(0,0,0.5),e.Distance)];
        if(e.Options is {Side:ExtrusionSide.TwoSides,Backward:>0} o)
            return [at(SolidDimension.ExtrudeDistance,new(0,0,e.Distance),new(0,0,1),e.Distance),
                at(SolidDimension.ExtrudeBackward,new(0,0,-o.Backward),new(0,0,-1),o.Backward)];
        return [at(SolidDimension.ExtrudeDistance,new(0,0,e.Distance),new(0,0,1),e.Distance)];
    }

    private static IReadOnlyList<SolidDimensionHandle> ConeHandles(ConeRecipe k,
        Func<SolidDimension,Vector3d,Vector3d,double,SolidDimensionHandle> at)
    {
        // A zero radius is a point; a drag cannot start from a zero value, so it gets no handle.
        var list=new List<SolidDimensionHandle>{at(SolidDimension.ConeHeight,new(0,0,k.Height),new(0,0,1),k.Height)};
        if(k.BottomRadius>0)list.Add(at(SolidDimension.ConeBottomRadius,new(k.BottomRadius,0,0),new(1,0,0),k.BottomRadius));
        if(k.TopRadius>0)list.Add(at(SolidDimension.ConeTopRadius,new(k.TopRadius,0,k.Height),new(1,0,0),k.TopRadius));
        return list;
    }

    private static IReadOnlyList<SolidDimensionHandle> WedgeHandles(WedgeRecipe w,
        Func<SolidDimension,Vector3d,Vector3d,double,SolidDimensionHandle> at)
    {
        // The base spans [0,X]×[0,Y] at z=0; the top face at z=Z spans x∈[0,TopX].
        var list=new List<SolidDimensionHandle>{
            at(SolidDimension.WedgeX,new(w.X,w.Y/2,0),new(1,0,0),w.X),
            at(SolidDimension.WedgeY,new(w.X/2,w.Y,0),new(0,1,0),w.Y),
            at(SolidDimension.WedgeZ,new(w.TopX/2,w.Y/2,w.Z),new(0,0,1),w.Z)};
        if(w.TopX>0)list.Add(at(SolidDimension.WedgeTopX,new(w.TopX,w.Y/2,w.Z),new(1,0,0),w.TopX));
        return list;
    }

    private static IReadOnlyList<SolidDimensionHandle> RevolveHandles(RevolveRecipe recipe,
        Func<SolidDimension,Vector3d,Vector3d,double,SolidDimensionHandle> at)
    {
        var profile=recipe.Profile;
        var candidates=profile.Circle is {} circle?new[]{new Point2d(circle.Center.X+circle.Radius,circle.Center.Y)}:
            profile.Arc is {} arc?new[]{arc.Start,arc.Middle,arc.End}:
            !profile.BoundaryCurves.IsEmpty?profile.BoundaryCurves.SelectMany(c=>c.Middle is {} m?new[]{c.Start,m,c.End}:new[]{c.Start,c.End}).ToArray():profile.Points.ToArray();
        var line=recipe.Axis?.InMeridian(recipe.Placement)??(Vector3d.Zero,Vector3d.UnitZ);
        Vector3d Radial(Point2d p){var delta=new Vector3d(p.X,0,p.Y)-line.Item1;return delta-line.Item2*delta.Dot(line.Item2);}
        var selected=candidates.OrderByDescending(p=>Radial(p).Length).FirstOrDefault();
        var radius=Radial(selected);if(radius.Length<0.001)return [];
        var original=new Vector3d(selected.X,0,selected.Y);var center=original-radius;
        var rotated=Quaterniond.FromAxisAngle(line.Item2,recipe.AngleRadians).Rotate(radius);
        var point=center+rotated;var tangent=line.Item2.Cross(rotated);
        double angle=recipe.AngleRadians;
        return [at(SolidDimension.RevolveAngle,point,tangent,angle)];
    }

    /// <param name="axisUnits">How many value units the stretch from the handle to <paramref name="axisPixel"/> spans: one per handle axis vector.</param>
    public static double DragValue(double initial,int startX,int startY,int x,int y,
        (int X,int Y) handlePixel,(int X,int Y) axisPixel,double? snapSpacing=null,double axisUnits=1)
    {
        double dx=axisPixel.X-handlePixel.X,dy=axisPixel.Y-handlePixel.Y;
        double length2=dx*dx+dy*dy;
        if(!double.IsFinite(initial)||initial<=0||length2<4||!double.IsFinite(length2))
            throw new ArgumentOutOfRangeException(nameof(axisPixel));
        if(!double.IsFinite(axisUnits)||axisUnits<=0)throw new ArgumentOutOfRangeException(nameof(axisUnits));
        double value=initial+axisUnits*((x-startX)*dx+(y-startY)*dy)/length2;
        if(snapSpacing is {} spacing)
        {
            if(!double.IsFinite(spacing)||spacing<=0)throw new ArgumentOutOfRangeException(nameof(snapSpacing));
            value=Math.Round(value/spacing)*spacing;
        }
        return Math.Clamp(value,0.001,1_000_000);
    }
}
