using System.Collections.Immutable;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;

namespace Cadoryx.Db;

public enum ParameterTargetKind { Feature=0, SketchConstraint=1, Datum=2, AssemblyPattern=3, ExactSketchCurve=4, SketchRegion=5 }
public sealed record ParameterTarget(ParameterTargetKind Kind,Guid Owner,Guid? Constraint,string Property,Guid? Curve=null,int? Index=null)
{
    public static ParameterTarget Feature(FeatureId id,string property)=>new(ParameterTargetKind.Feature,id.Value,null,property);
    public static ParameterTarget Sketch(SketchId id,SketchConstraintId constraint,string property="Value")=>new(ParameterTargetKind.SketchConstraint,id.Value,constraint.Value,property);
    public static ParameterTarget Datum(Guid id,string property)=>new(ParameterTargetKind.Datum,id,null,property);
    public static ParameterTarget AssemblyPattern(Guid id,string property)=>new(ParameterTargetKind.AssemblyPattern,id,null,property);
    public static ParameterTarget SketchRegion(SketchId sketch,Guid group)=>new(ParameterTargetKind.SketchRegion,sketch.Value,null,"Distance",group);
    public static ParameterTarget SketchCurve(SketchId id,SketchEntityId curve,string property,int? index=null)=>new(ParameterTargetKind.ExactSketchCurve,id.Value,null,property,curve.Value,index);
}
public sealed record CadParameter(Guid Id,string Name,ParameterDimension Dimension,string Expression,ParameterTarget? Reference=null);
public sealed record ParameterBinding(Guid Id,Guid Parameter,ParameterTarget Target);
public sealed record ParameterBook(ImmutableArray<CadParameter> Parameters,ImmutableArray<ParameterBinding> Bindings)
{
    public static ParameterBook Empty {get;}=new([],[]);
}

/// <summary>Explicit numeric fields only. References read authored dimensions, not approximate scene measurements.</summary>
public static class ParameterTargets
{
    public static ParameterQuantity Read(DocumentSnapshot doc,ParameterTarget target)
    {
        if(target is null||!Enum.IsDefined(target.Kind)||target.Owner==Guid.Empty)throw CadMessage.Failure("Db.InvalidParameterTargetIdentity","Invalid parameter target identity.");
        if(target.Kind==ParameterTargetKind.SketchRegion)return SketchRegionParameterTargets.Read(doc,target);
        if(target.Kind==ParameterTargetKind.ExactSketchCurve)return SketchCurveParameterTargets.Read(doc,target);
        if(target.Curve is not null||target.Index is not null)throw CadMessage.Failure("Db.UnexpectedCurveIdentityParameterTarget","Unexpected curve identity on a parameter target.");
        double value;var dimension=ParameterDimension.Length;
        if(target.Kind==ParameterTargetKind.AssemblyPattern)
        {
            if(target.Constraint is not null||!doc.AssemblyPatterns.TryGetValue(target.Owner,out var pattern))throw CadMessage.Failure("Db.AssemblyArrayParameterIdentityMissing","Assembly array parameter identity is missing.");
            value=target.Property switch
            {"Count" when pattern.Kind!=RepetitionKind.Mirror=>pattern.Count,"Spacing" when pattern.Kind==RepetitionKind.Linear=>pattern.Step,
                "Angle" when pattern.Kind==RepetitionKind.Circular&&!pattern.FullCircle=>pattern.Step,_=>throw CadMessage.Failure("Db.UnsupportedAssemblyArrayField","Unsupported assembly array field.")};
            dimension=target.Property=="Count"?ParameterDimension.Scalar:target.Property=="Angle"?ParameterDimension.Angle:ParameterDimension.Length;
        }
        else if(target.Kind==ParameterTargetKind.Datum)
        {
            if(target.Constraint is not null)throw CadMessage.Failure("Db.ParameterDatumHiddenConstraint","Parameter datum has a hidden constraint.");
            if(doc.Datums.Planes.TryGetValue(target.Owner,out var plane)&&target.Property==(plane.Kind==DatumPlaneKind.Offset?"Offset":plane.Kind==DatumPlaneKind.Angle?"Angle":""))
            {value=plane.Value;if(plane.Kind==DatumPlaneKind.Angle)dimension=ParameterDimension.Angle;}
            else if(doc.Datums.Axes.TryGetValue(target.Owner,out var axis)&&AxisFields(axis).Contains(target.Property))
                value=target.Property=="Offset"?axis.Offset:Component(axis.Origin,target.Property);
            else if(doc.Datums.Points.TryGetValue(target.Owner,out var point)&&point.Kind is DatumPointKind.Independent or DatumPointKind.Offset&&target.Property is "X" or "Y" or "Z")
                value=Component(point.Value,target.Property);
            else throw CadMessage.Failure("Db.ParameterDatumIdentityNumericField","Parameter datum identity or numeric field is invalid.");
        }
        else if(target.Kind==ParameterTargetKind.Feature)
        {
            // These are authored numeric fields, not measurements of a potentially frozen BRep.
            // Existing drivers remain readable while a feature is suppressed or awaits reselection.
            if(target.Constraint is not null||!doc.Features.TryGetValue(new(target.Owner),out var feature))
                throw CadMessage.Failure("Db.ParameterFeatureIdentityMissing","Parameter feature identity is missing.");
            value=(feature.Recipe,target.Property) switch
            {
                (BoxRecipe r,"X")=>r.X,(BoxRecipe r,"Y")=>r.Y,(BoxRecipe r,"Z")=>r.Z,
                (CylinderRecipe r,"Radius")=>r.Radius,(CylinderRecipe r,"Height")=>r.Height,
                (SphereRecipe r,"Radius")=>r.Radius,
                (ConeRecipe r,"BottomRadius")=>r.BottomRadius,(ConeRecipe r,"TopRadius")=>r.TopRadius,(ConeRecipe r,"Height")=>r.Height,
                (TorusRecipe r,"MajorRadius")=>r.MajorRadius,(TorusRecipe r,"MinorRadius")=>r.MinorRadius,
                (WedgeRecipe r,"X")=>r.X,(WedgeRecipe r,"Y")=>r.Y,(WedgeRecipe r,"Z")=>r.Z,(WedgeRecipe r,"TopX")=>r.TopX,
                (SheetMetalRecipe r,var property) when SheetMetalParameters.Has(r,property)=>SheetMetalParameters.Read(r,property),
                (SheetMetalConversionRecipe r,var property) when SheetMetalConversionParameters.Has(property)=>SheetMetalConversionParameters.Read(r,property),
                (SheetMetalSketchedBendRecipe r,var property) when SheetMetalSketchedBends.Has(property)=>SheetMetalSketchedBends.Read(r,property),
                (SheetMetalEdgeFlangeRecipe r,var property) when SheetMetalEdgeFlangeParameters.Has(property)=>SheetMetalEdgeFlangeParameters.Read(r,property),
                (SheetMetalFormRecipe r,var property) when SheetMetalFormParameters.Has(r,property)=>SheetMetalFormParameters.Read(r,property),
                (var r,var property) when RoutingParameters.Has(r,property)=>RoutingParameters.Read(r,property),
                (ExtrudeRecipe r,"Distance") when r.Options is null or {Termination:ExtrusionTermination.Distance}=>r.Distance,
                (ExtrudeRecipe {Options:{Side:ExtrusionSide.TwoSides,BackwardTermination:ExtrusionTermination.Distance}} r,"Backward")=>r.Options.Backward,
                (RevolveRecipe r,"Angle")=>r.AngleRadians,
                (RepetitionRecipe r,"Count") when r.Kind!=RepetitionKind.Mirror=>r.Count,
                (RepetitionRecipe r,"Spacing") when r.Kind==RepetitionKind.Linear=>r.Step,
                (RepetitionRecipe r,"Angle") when r.Kind==RepetitionKind.Circular&&!r.FullCircle=>r.Step,
                (HolePatternRecipe r,"Count") when r.Layout.Kind!=RepetitionKind.Mirror=>r.Layout.Count,
                (HolePatternRecipe r,"Spacing") when r.Layout.Kind==RepetitionKind.Linear=>r.Layout.Step,
                (HolePatternRecipe r,"Angle") when r.Layout.Kind==RepetitionKind.Circular&&!r.Layout.FullCircle=>r.Layout.Step,
                (ExtrusionPatternRecipe r,"Count") when r.Layout.Kind!=RepetitionKind.Mirror=>r.Layout.Count,
                (ExtrusionPatternRecipe r,"Spacing") when r.Layout.Kind==RepetitionKind.Linear=>r.Layout.Step,
                (ExtrusionPatternRecipe r,"Angle") when r.Layout.Kind==RepetitionKind.Circular&&!r.Layout.FullCircle=>r.Layout.Step,
                (FeaturePatternRecipe {Layout:{} l},"Count") when l.Kind!=RepetitionKind.Mirror=>l.Count,
                (FeaturePatternRecipe {Layout:{} l},"Spacing") when l.Kind==RepetitionKind.Linear=>l.Step,
                (FeaturePatternRecipe {Layout:{} l},"Angle") when l.Kind==RepetitionKind.Circular&&!l.FullCircle=>l.Step,
                (FeaturePatternRecipe {Second:{} s},"SecondCount")=>s.Count,
                (FeaturePatternRecipe {Second:{} s},"SecondSpacing")=>s.Spacing,
                (FeaturePatternRecipe {Fill:{} f},"FillSpacing")=>f.Spacing,
                (FeaturePatternRecipe {Fill:{} f},"FillMargin")=>f.Margin,
                (FeaturePatternRecipe {Fill:{} f},"FillAngle")=>f.AngleRadians,
                (FeaturePatternRecipe {Fill:{} f},"FillSize") when f.Shape!=PatternFillShape.Seeds=>f.Size,
                (HoleRecipe r,"Diameter")=>r.Diameter,(HoleRecipe r,"Depth") when !r.Through=>r.Depth,
                (HoleRecipe {Thread:{Through:false} t},"ThreadDepth")=>t.DepthMm,
                (HoleRecipe r,"U")=>r.Position.X,(HoleRecipe r,"V")=>r.Position.Y,
                (HoleRecipe r,"HeadDiameter") when r.Head!=HoleHead.Plain=>r.HeadDiameter,
                (HoleRecipe r,"HeadDepth") when r.Head==HoleHead.Counterbore=>r.HeadDepth,
                (HoleRecipe r,"HeadAngle") when r.Head==HoleHead.Countersink=>r.HeadAngle,
                (HoleRecipe r,"SlotLength") when r.IsSlot=>r.SlotLength,(ThreadFeatureRecipe r,"Length")=>r.Thread.DepthMm,
                (ShellRecipe r,"Thickness")=>r.Thickness,
                (SweepRecipe {Options:{TwistAngle:not 0} o},"Twist")=>o.TwistAngle,(SweepRecipe {Options:{EndScale:not 1} o},"EndScale")=>o.EndScale,
                (SolidOffsetRecipe r,"Distance")=>r.Distance,
                (PlanarPushPullRecipe r,"Distance")=>r.Distance,
                (FaceOffsetRecipe {Move:null} r,"Distance")=>r.Distance,(FaceOffsetRecipe {Move:{Kind:FaceMoveKind.Radius} m},"Radius")=>m.Radius,(FaceOffsetRecipe {Move:{Kind:FaceMoveKind.Rotate} m},"Angle")=>m.Angle,
                (ContourLocalRecipe r,var property)=>ContourParameterTargets.Read(r,property),
                (DraftRecipe r,var property) when r.Programs.Any(p=>p.AngleProperty==property)=>r.Programs.Single(p=>p.AngleProperty==property).Angle,
                (LocalFeatureRecipe r,"Size")=>r.Size,(LocalFeatureRecipe r,"SecondDistance") when r.SecondDistance.HasValue=>r.SecondDistance.Value,
                (LocalFeatureRecipe r,"EndRadius") when r.EndRadius.HasValue=>r.EndRadius.Value,
                (HistoryFilletRecipe r,"Radius")=>r.Radius,(HistoryFilletRecipe r,"EndRadius") when r.EndRadius.HasValue=>r.EndRadius.Value,
                (HistoryChamferRecipe r,"Distance")=>r.Distance,(HistoryChamferRecipe r,"SecondDistance") when r.SecondDistance.HasValue=>r.SecondDistance.Value,
                _=>throw CadMessage.Failure("Db.UnsupportedParameterFeatureField","Unsupported parameter feature field.")
            };
            if(target.Property is "Angle" or "HeadAngle" or "Twist" or "FillAngle")dimension=ParameterDimension.Angle;
            if(feature.Recipe is DraftRecipe)dimension=ParameterDimension.Angle;
            if(RoutingParameters.IsAngle(feature.Recipe,target.Property))dimension=ParameterDimension.Angle;
            if(target.Property is "Count" or "SecondCount" or "EndScale"||feature.Recipe is SheetMetalRecipe or SheetMetalSketchedBendRecipe or SheetMetalEdgeFlangeRecipe&&target.Property=="KFactor")dimension=ParameterDimension.Scalar;
            if(feature.Recipe is SheetMetalConversionRecipe&&SheetMetalConversionParameters.IsScalar(target.Property))dimension=ParameterDimension.Scalar;
            // 2026-12-10: a forming tool's K-factor is a ratio, its draft and turn are angles.
            if(feature.Recipe is SheetMetalFormRecipe)
                dimension=target.Property=="KFactor"?ParameterDimension.Scalar:SheetMetalFormParameters.IsAngle(target.Property)?ParameterDimension.Angle:ParameterDimension.Length;
        }
        else
        {
            var constraint=Constraint(doc,target);
            value=(constraint,target.Property) switch
            {
                (DistanceConstraint r,"Value")=>r.Distance,(OffsetXConstraint r,"Value")=>r.Offset,(OffsetYConstraint r,"Value")=>r.Offset,
                (LengthConstraint r,"Value")=>r.Length,(RadiusConstraint r,"Value")=>r.Radius,(AngleConstraint r,"Value")=>r.AngleRadians,
                (PointLineDistanceConstraint r,"Value")=>r.Distance,(EllipseAxisConstraint r,"Value")=>r.Radius,
                (FixPointConstraint r,"X")=>r.Position.X,(FixPointConstraint r,"Y")=>r.Position.Y,
                (FiniteParametricContactConstraint r,"ParameterA")=>r.ParameterA,(FiniteParametricContactConstraint r,"ParameterB")=>r.ParameterB,
                (FiniteParametricContactConstraint {SlidingA:{} r},"SeedA")=>r.Seed,
                (FiniteParametricContactConstraint {SlidingA:{} r},"LowerA")=>r.Lower,
                (FiniteParametricContactConstraint {SlidingA:{} r},"UpperA")=>r.Upper,
                (FiniteParametricContactConstraint {SlidingB:{} r},"SeedB")=>r.Seed,
                (FiniteParametricContactConstraint {SlidingB:{} r},"LowerB")=>r.Lower,
                (FiniteParametricContactConstraint {SlidingB:{} r},"UpperB")=>r.Upper,
                _=>throw CadMessage.Failure("Db.UnsupportedParameterSketchDimension","Unsupported parameter sketch dimension.")
            };
            if(constraint is AngleConstraint)dimension=ParameterDimension.Angle;
            if(constraint is FiniteParametricContactConstraint)dimension=ParameterDimension.Scalar;
        }
        CadGuard.Finite(value);return ParameterQuantity.Of(value,dimension);
    }
    public static IEnumerable<ParameterTarget> All(DocumentSnapshot doc)
    {
        foreach(var target in SketchCurveParameterTargets.All(doc))yield return target;
        foreach(var pattern in doc.AssemblyPatterns.Values.OrderBy(p=>p.Id))
        {
            if(pattern.Kind==RepetitionKind.Mirror)continue;
            yield return ParameterTarget.AssemblyPattern(pattern.Id,"Count");
            if(pattern.Kind==RepetitionKind.Linear)yield return ParameterTarget.AssemblyPattern(pattern.Id,"Spacing");
            else if(!pattern.FullCircle)yield return ParameterTarget.AssemblyPattern(pattern.Id,"Angle");
        }
        foreach(var plane in doc.Datums.Planes.Values.OrderBy(p=>p.Id))
            if(plane.Kind!=DatumPlaneKind.Midplane)yield return ParameterTarget.Datum(plane.Id,plane.Kind==DatumPlaneKind.Offset?"Offset":"Angle");
        foreach(var axis in doc.Datums.Axes.Values.OrderBy(a=>a.Id))foreach(var key in AxisFields(axis))yield return ParameterTarget.Datum(axis.Id,key);
        foreach(var point in doc.Datums.Points.Values.Where(p=>p.Kind is DatumPointKind.Independent or DatumPointKind.Offset).OrderBy(p=>p.Id))
            foreach(var key in new[]{"X","Y","Z"})yield return ParameterTarget.Datum(point.Id,key);
        foreach(var f in doc.Features.Values.Where(f=>!f.IsStale&&!f.IsSuppressed).OrderBy(f=>f.Id.Value))
        {
            string[] keys=f.Recipe switch
            {BoxRecipe=>["X","Y","Z"],CylinderRecipe=>["Radius","Height"],SphereRecipe=>["Radius"],
                ConeRecipe=>["BottomRadius","TopRadius","Height"],TorusRecipe=>["MajorRadius","MinorRadius"],WedgeRecipe=>["X","Y","Z","TopX"],
                SheetMetalRecipe r=>SheetMetalParameters.Keys(r).ToArray(),
                SheetMetalConversionRecipe=>SheetMetalConversionParameters.Keys,
                SheetMetalSketchedBendRecipe=>SheetMetalSketchedBends.Keys.ToArray(),
                SheetMetalEdgeFlangeRecipe=>[..SheetMetalEdgeFlangeParameters.Keys],
                SheetMetalFormRecipe r=>SheetMetalFormParameters.Keys(r).ToArray(),
                StructuralMemberRecipe or PipeRecipe or FilletWeldRecipe or Sketch3DRecipe=>RoutingParameters.Keys(f.Recipe).ToArray(),
                ExtrudeRecipe {Options:{Termination:not ExtrusionTermination.Distance}}=>[],
                ExtrudeRecipe {Options:{Side:ExtrusionSide.TwoSides,BackwardTermination:not ExtrusionTermination.Distance}}=>["Distance"],
                ExtrudeRecipe {Options:{Side:ExtrusionSide.TwoSides}}=>["Distance","Backward"],ExtrudeRecipe=>["Distance"],RevolveRecipe=>["Angle"],
                LocalFeatureRecipe r=>new[]{"Size",r.SecondDistance is null?null:"SecondDistance",r.EndRadius is null?null:"EndRadius"}.OfType<string>().ToArray(),
                HistoryFilletRecipe r=>r.EndRadius is null?["Radius"]:["Radius","EndRadius"],
                HistoryChamferRecipe r=>r.SecondDistance is null?["Distance"]:["Distance","SecondDistance"],
                FaceOffsetRecipe {Move:{Kind:FaceMoveKind.Radius}}=>["Radius"],FaceOffsetRecipe {Move:{Kind:FaceMoveKind.Rotate}}=>["Angle"],FaceOffsetRecipe {Move:not null}=>[],
                SolidOffsetRecipe or PlanarPushPullRecipe or FaceOffsetRecipe=>["Distance"],ContourLocalRecipe r=>ContourParameterTargets.Properties(r).ToArray(),ShellRecipe=>["Thickness"],SweepRecipe {Options:{TwistAngle:not 0}}=>["Twist"],SweepRecipe {Options:{EndScale:not 1}}=>["EndScale"],DraftRecipe r=>r.Programs.Select(p=>p.AngleProperty).ToArray(),
                RepetitionRecipe r when r.Kind==RepetitionKind.Linear=>["Count","Spacing"],
                HolePatternRecipe {Layout:{Kind:RepetitionKind.Linear}}=>["Count","Spacing"],
                HolePatternRecipe {Layout:{Kind:RepetitionKind.Circular} r}=>r.FullCircle?["Count"]:["Count","Angle"],
                ExtrusionPatternRecipe {Layout:{Kind:RepetitionKind.Linear}}=>["Count","Spacing"],
                ExtrusionPatternRecipe {Layout:{Kind:RepetitionKind.Circular} r}=>r.FullCircle?["Count"]:["Count","Angle"],
                FeaturePatternRecipe r=>FeaturePatternKeys(r),
                HoleRecipe r=>new[]{"Diameter","U","V",r.Through?null:"Depth",r.Head==HoleHead.Plain?null:"HeadDiameter",
                    r.Head==HoleHead.Counterbore?"HeadDepth":r.Head==HoleHead.Countersink?"HeadAngle":null,
                    r.Thread is {Through:false}?"ThreadDepth":null,r.IsSlot?"SlotLength":null}.OfType<string>().ToArray(),
                    ThreadFeatureRecipe=>["Length"],
                RepetitionRecipe r when r.Kind==RepetitionKind.Circular=>r.FullCircle?["Count"]:["Count","Angle"],_=>[]};
            foreach(string key in keys)yield return ParameterTarget.Feature(f.Id,key);
        }
        foreach(var target in SketchRegionParameterTargets.All(doc))yield return target;
        foreach(var sketch in doc.Sketches.Values.OrderBy(s=>s.Id.Value))foreach(var c in sketch.Constraints.Where(c=>c.IsEnabled&&!IsSourceDriven(sketch,c.Id)))
        {
            if(c is FixPointConstraint){yield return ParameterTarget.Sketch(sketch.Id,c.Id,"X");yield return ParameterTarget.Sketch(sketch.Id,c.Id,"Y");}
            if(c is FiniteParametricContactConstraint contact)
                foreach(string field in (contact.SolvesA?new[]{"SeedA","LowerA","UpperA"}:new[]{"ParameterA"})
                    .Concat(contact.SolvesB?new[]{"SeedB","LowerB","UpperB"}:new[]{"ParameterB"}))
                    yield return ParameterTarget.Sketch(sketch.Id,c.Id,field);
            else if(c is DistanceConstraint or OffsetXConstraint or OffsetYConstraint or LengthConstraint or RadiusConstraint or AngleConstraint or PointLineDistanceConstraint or EllipseAxisConstraint)
                yield return ParameterTarget.Sketch(sketch.Id,c.Id);
        }
    }
    public static DocumentSnapshot WriteAssemblyPattern(DocumentSnapshot doc,ParameterTarget target,double value)
    {
        _=Read(doc,target);if(target.Kind!=ParameterTargetKind.AssemblyPattern)throw CadMessage.Failure("Db.ExpectedAssemblyArrayParameter","Expected assembly array parameter.");
        var pattern=doc.AssemblyPatterns[target.Owner];
        if(target.Property=="Count"&&(value!=Math.Truncate(value)||value<2||value>256))throw CadMessage.Failure("Db.ArrayCountIntegerBetween2","Array count must be an integer between 2 and 256.");
        pattern=target.Property=="Count"?pattern.Resize((int)value):pattern with{Step=value};
        var owner=(AssemblyDefinition)doc.Definitions[pattern.Owner];var removed=doc.AssemblyPatterns[target.Owner].CopySlots.Except(pattern.CopySlots).ToArray();
        return doc with{AssemblyPatterns=doc.AssemblyPatterns.SetItem(pattern.Id,pattern),
            Definitions=doc.Definitions.SetItem(owner.Id,owner with{Children=owner.Children.Where(s=>!removed.Contains(s.Id)).ToImmutableArray()})};
    }
    private static string[] FeaturePatternKeys(FeaturePatternRecipe r)
    {
        if(r.Layout is {Kind:RepetitionKind.Linear})return r.Second is not null?["Count","Spacing","SecondCount","SecondSpacing"]:["Count","Spacing"];
        if(r.Layout is {Kind:RepetitionKind.Circular} c)return c.FullCircle?["Count"]:["Count","Angle"];
        if(r.Fill is {} f)return f.Shape==PatternFillShape.Seeds?["FillSpacing","FillMargin","FillAngle"]:["FillSpacing","FillMargin","FillAngle","FillSize"];
        return [];
    }
    private static string[] AxisFields(CadDatumAxis axis)=>axis.Kind==DatumAxisKind.TwoPoints?["Offset"]:["Offset","X","Y","Z"];
    private static double Component(Vector3d p,string key)=>key switch{"X"=>p.X,"Y"=>p.Y,"Z"=>p.Z,_=>throw CadMessage.Failure("Db.UnknownCoordinateField","Unknown coordinate field.")};
    private static Vector3d Component(Vector3d p,string key,double value)=>key switch{"X"=>p with{X=value},"Y"=>p with{Y=value},"Z"=>p with{Z=value},_=>throw CadMessage.Failure("Db.UnknownCoordinateField","Unknown coordinate field.")};
    public static DocumentSnapshot WriteDatum(DocumentSnapshot doc,ParameterTarget target,double value)
    {
        _=Read(doc,target);if(target.Kind!=ParameterTargetKind.Datum)throw CadMessage.Failure("Db.ExpectedDatumParameter","Expected datum parameter.");
        if(doc.Datums.Planes.TryGetValue(target.Owner,out var plane))
        {plane=plane with{Value=value};plane.Validate();return doc with{Datums=doc.Datums with{Planes=doc.Datums.Planes.SetItem(plane.Id,plane)}};}
        if(doc.Datums.Axes.TryGetValue(target.Owner,out var axis))
        {axis=target.Property=="Offset"?axis with{Offset=value}:axis with{Origin=Component(axis.Origin,target.Property,value)};axis.Validate();return doc with{Datums=doc.Datums with{Axes=doc.Datums.Axes.SetItem(axis.Id,axis)}};}
        var point=doc.Datums.Points[target.Owner] with{Value=Component(doc.Datums.Points[target.Owner].Value,target.Property,value)};point.Validate();return doc with{Datums=doc.Datums with{Points=doc.Datums.Points.SetItem(point.Id,point)}};
    }
    public static GeometryRecipe WriteRecipe(DocumentSnapshot doc,ParameterTarget target,double value,bool validate=true)
    {
        _=Read(doc,target);
        var recipe=doc.Features[new(target.Owner)].Recipe;
        GeometryRecipe result=(recipe,target.Property) switch
        {
            (BoxRecipe r,"X")=>r with{X=value},(BoxRecipe r,"Y")=>r with{Y=value},(BoxRecipe r,"Z")=>r with{Z=value},
            (CylinderRecipe r,"Radius")=>r with{Radius=value},(CylinderRecipe r,"Height")=>r with{Height=value},
            (SphereRecipe r,"Radius")=>r with{Radius=value},
            (ConeRecipe r,"BottomRadius")=>r with{BottomRadius=value},(ConeRecipe r,"TopRadius")=>r with{TopRadius=value},(ConeRecipe r,"Height")=>r with{Height=value},
            (TorusRecipe r,"MajorRadius")=>r with{MajorRadius=value},(TorusRecipe r,"MinorRadius")=>r with{MinorRadius=value},
            (SheetMetalRecipe r,var property) when SheetMetalParameters.Has(r,property)=>SheetMetalParameters.Write(r,property,value),
            (SheetMetalConversionRecipe r,var property) when SheetMetalConversionParameters.Has(property)=>SheetMetalConversionParameters.Write(r,property,value),
            (SheetMetalSketchedBendRecipe r,var property) when SheetMetalSketchedBends.Has(property)=>SheetMetalSketchedBends.Write(r,property,value),
            (SheetMetalEdgeFlangeRecipe r,var property) when SheetMetalEdgeFlangeParameters.Has(property)=>SheetMetalEdgeFlangeParameters.Write(r,property,value),
            (SheetMetalFormRecipe r,var property) when SheetMetalFormParameters.Has(r,property)=>SheetMetalFormParameters.Write(r,property,value),
            (var r,var property) when RoutingParameters.Has(r,property)=>RoutingParameters.Write(r,property,value),
            (WedgeRecipe r,"X")=>r with{X=value},(WedgeRecipe r,"Y")=>r with{Y=value},(WedgeRecipe r,"Z")=>r with{Z=value},(WedgeRecipe r,"TopX")=>r with{TopX=value},
            (ExtrudeRecipe r,"Distance")=>r with{Distance=value},(RevolveRecipe r,"Angle")=>r with{AngleRadians=value},
            (ExtrudeRecipe {Options:{} options} r,"Backward")=>r with{Options=options with{Backward=value}},
            (RepetitionRecipe r,"Spacing" or "Angle")=>r with{Step=value},
            (RepetitionRecipe r,"Count") when value==Math.Truncate(value)&&value>=2&&value<=256=>r.Resize((int)value),
            (HolePatternRecipe r,"Spacing" or "Angle")=>r with{Layout=r.Layout with{Step=value}},
            (HolePatternRecipe r,"Count") when value==Math.Truncate(value)&&value>=2&&value<=256=>r with{Layout=r.Layout.Resize((int)value)},
            (ExtrusionPatternRecipe r,"Spacing" or "Angle")=>r with{Layout=r.Layout with{Step=value}},
            (ExtrusionPatternRecipe r,"Count") when value==Math.Truncate(value)&&value>=2&&value<=256=>r with{Layout=r.Layout.Resize((int)value)},
            (FeaturePatternRecipe {Layout:{} l} r,"Spacing" or "Angle")=>r with{Layout=l with{Step=value}},
            (FeaturePatternRecipe {Layout:{} l} r,"Count") when value==Math.Truncate(value)&&value>=2&&value<=256=>r with{Layout=l.Resize((int)value)},
            (FeaturePatternRecipe {Second:{} s} r,"SecondSpacing")=>r with{Second=s with{Spacing=value}},
            (FeaturePatternRecipe {Second:{} s} r,"SecondCount") when value==Math.Truncate(value)&&value>=2&&value<=256=>r with{Second=s.Resize((int)value)},
            (FeaturePatternRecipe {Fill:{} f} r,"FillSpacing")=>r with{Fill=f with{Spacing=value}},
            (FeaturePatternRecipe {Fill:{} f} r,"FillMargin")=>r with{Fill=f with{Margin=value}},
            (FeaturePatternRecipe {Fill:{} f} r,"FillAngle")=>r with{Fill=f with{AngleRadians=value}},
            (FeaturePatternRecipe {Fill:{} f} r,"FillSize") when f.Shape!=PatternFillShape.Seeds=>r with{Fill=f with{Size=value}},
            (HoleRecipe r,"Diameter")=>r with{Diameter=value},(HoleRecipe r,"Depth")=>r with{Depth=value},
            (HoleRecipe {Thread:{Through:false} t} r,"ThreadDepth")=>r with{Thread=t with{DepthMm=value}},
            (HoleRecipe r,"U")=>r with{Position=r.Position with{X=value}},(HoleRecipe r,"V")=>r with{Position=r.Position with{Y=value}},
            (HoleRecipe r,"HeadDiameter")=>r with{HeadDiameter=value},(HoleRecipe r,"HeadDepth")=>r with{HeadDepth=value},
            (HoleRecipe r,"HeadAngle")=>r with{HeadAngle=value},
            (HoleRecipe r,"SlotLength")=>r with{SlotLength=value},(ThreadFeatureRecipe r,"Length")=>r with{Thread=r.Thread with{DepthMm=value}},
            (ShellRecipe r,"Thickness")=>r with{Thickness=value},
            (SweepRecipe {Options:{} o} r,"Twist")=>r with{Options=o with{TwistAngle=value}},(SweepRecipe {Options:{} o} r,"EndScale")=>r with{Options=o with{EndScale=value}},
            (SolidOffsetRecipe r,"Distance")=>r with{Distance=value},
            (PlanarPushPullRecipe r,"Distance")=>r with{Distance=value},
            (FaceOffsetRecipe {Move:null} r,"Distance")=>r with{Distance=value},(FaceOffsetRecipe {Move:{Kind:FaceMoveKind.Radius} m} r,"Radius")=>r with{Move=m with{Radius=value}},
            (FaceOffsetRecipe {Move:{Kind:FaceMoveKind.Rotate} m} r,"Angle")=>r with{Move=m with{Angle=value}},
            (ContourLocalRecipe r,var property)=>ContourParameterTargets.Write(r,property,value),
            (DraftRecipe r,var property) when r.Programs.Any(p=>p.AngleProperty==property)=>r with{Programs=r.Programs.Select(p=>p.AngleProperty==property?p with{Angle=value}:p).ToImmutableArray()},
            (LocalFeatureRecipe r,"Size")=>r with{Size=value},(LocalFeatureRecipe r,"SecondDistance")=>r with{SecondDistance=value},
            (LocalFeatureRecipe r,"EndRadius")=>r with{EndRadius=value},(HistoryFilletRecipe r,"Radius")=>r with{Radius=value},
            (HistoryFilletRecipe r,"EndRadius")=>r with{EndRadius=value},(HistoryChamferRecipe r,"Distance")=>r with{Distance=value},
            (HistoryChamferRecipe r,"SecondDistance")=>r with{SecondDistance=value},_=>throw CadMessage.Failure("Db.UnsupportedParameterField","Unsupported parameter field.")
        };
        if(validate)result.Validate();return result;
    }
    public static SketchConstraint WriteConstraint(DocumentSnapshot doc,ParameterTarget target,double value)
    {
        RequireWritable(doc,target);_=Read(doc,target);var constraint=Constraint(doc,target);
        SketchConstraint result=(constraint,target.Property) switch
        {
            (DistanceConstraint r,"Value")=>r with{Distance=value},(OffsetXConstraint r,"Value")=>r with{Offset=value},(OffsetYConstraint r,"Value")=>r with{Offset=value},
            (LengthConstraint r,"Value")=>r with{Length=value},(RadiusConstraint r,"Value")=>r with{Radius=value},(AngleConstraint r,"Value")=>r with{AngleRadians=value},
            (PointLineDistanceConstraint r,"Value")=>r with{Distance=value},(EllipseAxisConstraint r,"Value")=>r with{Radius=value},
            (FixPointConstraint r,"X")=>r with{Position=r.Position with{X=value}},(FixPointConstraint r,"Y")=>r with{Position=r.Position with{Y=value}},
            (FiniteParametricContactConstraint r,"ParameterA")=>r with{ParameterA=value},(FiniteParametricContactConstraint r,"ParameterB")=>r with{ParameterB=value},
            (FiniteParametricContactConstraint {SlidingA:{} s} r,"SeedA")=>r with{SlidingA=s with{Seed=value}},
            (FiniteParametricContactConstraint {SlidingA:{} s} r,"LowerA")=>r with{SlidingA=s with{Lower=value}},
            (FiniteParametricContactConstraint {SlidingA:{} s} r,"UpperA")=>r with{SlidingA=s with{Upper=value}},
            (FiniteParametricContactConstraint {SlidingB:{} s} r,"SeedB")=>r with{SlidingB=s with{Seed=value}},
            (FiniteParametricContactConstraint {SlidingB:{} s} r,"LowerB")=>r with{SlidingB=s with{Lower=value}},
            (FiniteParametricContactConstraint {SlidingB:{} s} r,"UpperB")=>r with{SlidingB=s with{Upper=value}},
            _=>throw CadMessage.Failure("Db.UnsupportedParameterField","Unsupported parameter field.")
        };
        return result is FiniteParametricContactConstraint contact?
            contact with{ParameterA=contact.SlidingA?.Seed??contact.ParameterA,ParameterB=contact.SlidingB?.Seed??contact.ParameterB}:result;
    }
    public static void RequireWritable(DocumentSnapshot doc,ParameterTarget target)
    {
        if(target.Kind==ParameterTargetKind.SketchRegion)SketchRegionParameterTargets.RequireWritable(doc,target);
        if(target.Kind==ParameterTargetKind.SketchConstraint&&Constraint(doc,target) is FiniteParametricContactConstraint c&&
           (target.Property=="ParameterA"&&c.SolvesA||target.Property=="ParameterB"&&c.SolvesB))
        {
            var error=CadMessage.Failure("Db.AutomaticallySolvedContactParameterRead","An automatically solved contact parameter is read-only; bind its explicit seed or interval instead.");
            error.Data["SketchContact.Message"]="SlidingContactDriverConflict";throw error;
        }
    }
    private static SketchConstraint Constraint(DocumentSnapshot doc,ParameterTarget target)
    {
        if(target.Kind!=ParameterTargetKind.SketchConstraint||target.Constraint is not {} id||!doc.Sketches.TryGetValue(new(target.Owner),out var sketch))
            throw CadMessage.Failure("Db.ParameterSketchIdentityMissing","Parameter sketch identity is missing.");
        if(IsSourceDriven(sketch,new(id)))throw CadMessage.Failure("Db.AnchorFollowsProjectionExactNumeric","This anchor follows a projection or an exact numeric curve; select an authored dimension.");
        return sketch.Constraints.FirstOrDefault(c=>c.Id.Value==id&&c.IsEnabled)??throw CadMessage.Failure("Db.ParameterConstraintMissingDisabled","Parameter constraint is missing or disabled.");
    }
    private static bool IsSourceDriven(CadSketch sketch,SketchConstraintId id)=>
        sketch.Projections.Any(p=>p.Anchors.Contains(id))||sketch.NativeProjections.Any(p=>p.Anchors.Contains(id))||
        SketchFixedCurveEndpoints.All(sketch).Any(e=>e.Ends.StartAnchor==id||e.Ends.EndAnchor==id);
}

public static class ParameterGraph
{
    public static ImmutableDictionary<Guid,ParameterQuantity> Evaluate(DocumentSnapshot doc,CancellationToken token=default)
    {
        var book=doc.Parameters;
        if(book is null||book.Parameters.IsDefault||book.Bindings.IsDefault||book.Parameters.Length>256||book.Bindings.Length>1024)
            throw CadMessage.Failure("Db.UninitializedOversizedParameterTable","Uninitialized or oversized parameter table.");
        if(book.Parameters.IsEmpty&&book.Bindings.IsEmpty)return ImmutableDictionary<Guid,ParameterQuantity>.Empty;
        var byName=new Dictionary<string,CadParameter>(StringComparer.OrdinalIgnoreCase);var byId=new Dictionary<Guid,CadParameter>();
        foreach(var p in book.Parameters)
        {
            if(p is null||p.Id==Guid.Empty||!ParameterExpressions.IsName(p.Name)||!Enum.IsDefined(p.Dimension)||!byName.TryAdd(p.Name,p)||!byId.TryAdd(p.Id,p))
                throw CadMessage.Failure("Db.InvalidDuplicateParameterNameIdentity","Invalid or duplicate parameter name/identity.");
            if(p.Reference is not null&&p.Expression!="")throw CadMessage.Failure("Db.ReferenceParameterCannotExpression",$"Reference parameter {p.Name} cannot have an expression.",p.Name);
        }
        var drivers=new Dictionary<ParameterTarget,CadParameter>();var bindingIds=new HashSet<Guid>();
        foreach(var b in book.Bindings)
        {
            if(b is null||b.Target is null||b.Id==Guid.Empty||!bindingIds.Add(b.Id)||!byId.TryGetValue(b.Parameter,out var p)||p.Reference is not null||!drivers.TryAdd(b.Target,p))
                throw CadMessage.Failure("Db.InvalidDuplicateDrivingBindingReference","Invalid/duplicate driving binding or reference parameter used as a driver.");
            ParameterTargets.RequireWritable(doc,b.Target);
            if(!ParameterTargets.Read(doc,b.Target).HasDimension(p.Dimension))throw CadMessage.Failure("Db.BindingDimensionMismatch",$"Binding dimension mismatch: {p.Name}.",p.Name);
            if(b.Target.Kind==ParameterTargetKind.SketchConstraint&&doc.Sketches[new(b.Target.Owner)].Projections.Any(projection=>projection.Anchors.Any(id=>id.Value==b.Target.Constraint)))
                throw CadMessage.Failure("Db.ProjectedDimensionsCannotDrivenParameters","Projected dimensions cannot be driven by parameters; detach the projection first.");
        }
        var values=ImmutableDictionary.CreateBuilder<Guid,ParameterQuantity>();var path=new List<CadParameter>();
        ParameterQuantity Resolve(CadParameter p)
        {
            token.ThrowIfCancellationRequested();if(values.TryGetValue(p.Id,out var existing))return existing;
            int cycle=path.FindIndex(item=>item.Id==p.Id);
            if(cycle>=0){string names=string.Join(" -> ",path.Skip(cycle).Select(item=>item.Name).Append(p.Name));throw CadMessage.Failure("Db.ParameterCycle","Parameter cycle: "+names,names);}
            if(path.Count>=64)throw CadMessage.Failure("Db.ParameterDependencyDepthExceeds64","Parameter dependency depth exceeds 64.");
            path.Add(p);
            try
            {
                ParameterQuantity value;
                if(p.Reference is {} target)
                {
                    var actual=ParameterTargets.Read(doc,target);
                    value=drivers.TryGetValue(target,out var driver)?Resolve(driver):actual;
                }
                else
                {
                    // Resolve graph nodes before entering the parser so graph depth and expression nesting do not multiply on the call stack.
                    foreach(string name in ParameterExpressions.Dependencies(p.Expression))
                        Resolve(byName.GetValueOrDefault(name)??throw CadMessage.Failure("Db.ParameterUnknownDependency",$"Parameter {p.Name}: unknown dependency {name}.",p.Name,name));
                    value=ParameterExpressions.Evaluate(p.Expression,name=>values[byName[name].Id]);
                }
                if(!value.HasDimension(p.Dimension)||!double.IsFinite(value.Value)||Math.Abs(value.Value)>1e12)throw CadMessage.Failure("Db.ParameterDimensionValueMismatch",$"Parameter dimension or value mismatch: {p.Name}.",p.Name);
                values.Add(p.Id,value);return value;
            }
            finally{path.RemoveAt(path.Count-1);}
        }
        foreach(var p in book.Parameters.OrderBy(p=>p.Name,StringComparer.OrdinalIgnoreCase))Resolve(p);
        return values.ToImmutable();
    }
    public static void ValidateApplied(DocumentSnapshot doc)
    {
        var values=Evaluate(doc);
        foreach(var binding in doc.Parameters.Bindings)
        {
            double expected=values[binding.Parameter].Value,actual=ParameterTargets.Read(doc,binding.Target).Value;
            if(Math.Abs(actual-expected)>1e-10*Math.Max(1,Math.Abs(expected)))throw CadMessage.Failure("Db.DrivenDimensionDiffersParameterEdit","A driven dimension differs from its parameter; edit the parameter or detach the binding.");
        }
    }
}
