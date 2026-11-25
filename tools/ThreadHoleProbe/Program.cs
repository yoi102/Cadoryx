using Cadoryx.NativeFixtures;
using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct.Features;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;

if(args.Length!=1)throw new ArgumentException("Usage: ThreadHoleProbe output.json");
var results=new List<object>();
void Near(double a,double b,string label)
{if(!double.IsFinite(a)||Math.Abs(a-b)>1e-6)throw new InvalidOperationException($"{label}: {a:R} != {b:R}");}
// Independent explicit table; no Cadoryx.Db or application DLL is referenced.
foreach(var size in new[]{(3,.5,2.5),(4,.7,3.3),(5,.8,4.2),(6,1d,5d),(8,1.25,6.8),(10,1.5,8.5),(12,1.75,10.2),(16,2d,14d)})
foreach(bool through in new[]{false,true})
{
    var(nominal,pitch,pilot)=size;using var block=NativePrimitiveFixtures.CreateBox(40,40,20);
    double bottom=through?-1:12,depth=through?22:9;
    using var cylinder=NativePrimitiveFixtures.CreateCylinder(pilot/2,depth);using var placement=global::Cadoryx.NativeOcct.NativePlacement.TranslationAndRotation(10,10,bottom);
    using var cutter=cylinder.Transformed(placement);using var cut=NativeFeatureModeling.Boolean(FeatureBooleanOperation.Cut,[block],[cutter],new(){NonDestructive=true,RunParallel=false});
    var shape=cut.RequireShape();if(!shape.IsValid)throw new InvalidOperationException("Invalid pilot-hole solid.");
    double volume=shape.InspectAdaptiveVolumeProperties(1e-10).Properties.Mass;
    Near(volume,32000-Math.PI*pilot*pilot/4*(through?20:8),"Independent analytic removed cylinder volume");
    using var map=TopologySnapshot.Create(shape);var wall=map.Topology.Single(t=>
    {if(t.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)return false;using var face=map.CopySubshape(t.Selection);return face.GetFaceSurfaceSnapshot().SurfaceType==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder;});
    var proof=NativeHoleInspector.Inspect(shape,wall.Selection.Index,default);
    Near(proof.Diameter,pilot,"Native pilot diameter");Near(proof.Depth,through?20:8,"Native drilled depth");
    Near(proof.Entry.X,10,"Entry X");Near(proof.Entry.Y,10,"Entry Y");Near(proof.Entry.Z,20,"Entry Z");
    if(proof.Through!=through||proof.Head!=0)throw new InvalidOperationException("Native pilot mode differs.");
    results.Add(new{nominal,pitch,pilot,through,volume,nativeDiameter=proof.Diameter,nativeDepth=proof.Depth,faces=proof.Faces});
}
var assemblies=Cadoryx.Probes.ProbePayload.Managed().Select(p=>Assembly.LoadFrom(p.Path)).Distinct().ToArray();
var types=assemblies.SelectMany(a=>a.GetExportedTypes()).Distinct().ToArray();
var shapeAuthors=types.SelectMany(t=>t.GetMethods(BindingFlags.Public|BindingFlags.Instance|BindingFlags.Static|BindingFlags.DeclaredOnly))
    .Where(m=>m.ReturnType==typeof(Shape)).ToArray();
// The generated wrapper authors an edge from a 2D curve on a surface with a maker constructor rather than with a method returning a shape.
var surfacePcurveAuthors=types.SelectMany(t=>t.GetConstructors().Cast<MethodBase>().Concat(shapeAuthors.Where(m=>m.DeclaringType==t)))
    .Where(m=>m.GetParameters().Any(p=>p.ParameterType.Name=="Handle_Geom2d_Curve")&&m.GetParameters().Any(p=>p.ParameterType.Name=="Handle_Geom_Surface"))
    .Select(m=>m.DeclaringType!.FullName+" "+m).Order().ToArray();
var bridgeConstructors=typeof(Shape).GetConstructors().Select(c=>c.ToString()).ToArray();
var prerequisite=new{status=surfacePcurveAuthors.Length==0?"TYPED_PCURVE_EDGE_API_MISSING":"CANDIDATE_REQUIRES_RUNTIME_PROOF",
    ownedShapeAuthorSignatures=shapeAuthors.Select(m=>m.DeclaringType!.FullName+"."+m).Order().ToArray(),surfacePcurveAuthors,publicShapeConstructors=bridgeConstructors,
    cylinderSurfaceType=types.SingleOrDefault(t=>t.Name=="Handle_Geom_CylindricalSurface")?.FullName,
    scope="Inventory of locked public Shape-returning author methods and constructors. An author that takes a 2D curve and a surface is only a candidate; this does not validate a helical tooth solid."};
var native=Cadoryx.Probes.ProbePayload.Native();
Cadoryx.Probes.ProbePayload.RequireNoApplication();
File.WriteAllText(Path.GetFullPath(args[0]),JsonSerializer.Serialize(new{passed=true,total=results.Count,runtime=NativeRuntime.Info,results,helicalPrerequisite=prerequisite,
    nativeModules=native},new JsonSerializerOptions{WriteIndented=true}));
Console.WriteLine($"Independent pilot holes PASS: {results.Count}; helical prerequisite {prerequisite.status}.");
