using Cadoryx.NativeOcct;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using OcctSharp;
using OcctSharp.Values;

if(args.Length!=1)throw new ArgumentException("One new immutable result path required.");
string output=Path.GetFullPath(args[0]);
if(File.Exists(output))throw new InvalidOperationException("Preserve previous native result.");
var rows=new List<object>();
foreach(bool spline in new[]{false,true})
foreach(bool rational in new[]{false,true})
foreach(bool trimmed in new[]{false,true})
foreach(bool oblique in new[]{false,true})
{
    ModelPoint[] poles=[new(1,2,3),new(2,4,5),new(5,3,7),new(8,6,9)];
    double[]? weights=rational?[1,1.2,.9,1.1]:null;
    ParameterRange? range=trimmed?new(.2,.8):null;
    var definition=spline?FreeformCurveDefinition.BSpline(poles,[0,1],[4,4],3,weights:weights,parameterRange:range):
        FreeformCurveDefinition.Bezier(poles,weights,range);
    using var source=FreeformAuthoring.CreateCurve(definition);
    using var before=TopologySnapshot.Create(source);
    var plane=new Axis3(new(0,0,0),new(0,0,1),new(1,0,0),new(0,1,0));
    var direction=oblique?new Direction3d(.2,.1,1):new Direction3d(0,0,1);
    var result=Existing88DirectionalSplineExample.ProjectSingleOriginalSplineEdge(source,plane,direction,0,0,false);
    using var projected=result.ProjectedEdge;
    if(!result.OriginalParametersRetained||result.EntireBoundaryOccurrenceSetProven)
        throw new InvalidOperationException("Single-edge evidence must retain parameters without claiming whole-face coverage.");
    using var after=TopologySnapshot.Create(source);
    if(before.Fingerprint!=after.Fingerprint)throw new InvalidOperationException("Original edge changed.");
    using var observed=TopologySnapshot.Create(projected);
    var projectedRange=projected.GetEdgeCurveSnapshot();
    if(BitConverter.DoubleToInt64Bits(projectedRange.FirstParameter)!=BitConverter.DoubleToInt64Bits(result.OriginalRange.FirstParameter)||
       BitConverter.DoubleToInt64Bits(projectedRange.LastParameter)!=BitConverter.DoubleToInt64Bits(result.OriginalRange.LastParameter))
        throw new InvalidOperationException("Owned projected edge lost original finite parameters.");
    bool tangentRejected=false;
    try{
        var rejected=Existing88DirectionalSplineExample.ProjectSingleOriginalSplineEdge(source,plane,new(1,0,0),0,0,false);
        rejected.ProjectedEdge.Dispose();
    }catch(ArgumentException){tangentRejected=true;}
    if(!tangentRejected)throw new InvalidOperationException("Parallel direction was accepted.");
    rows.Add(new{spline,rational,trimmed,oblique,result.OriginalRange,
        result.MeasuredMaximumPoleProjectionError,sourceUnchanged=true,
        projectedSurvivesLocalAdaptorDisposal=true,tangentRejected,
        completeBoundaryOccurrenceSetProved=false,projectedFingerprint=observed.Fingerprint});
}
using var process=Process.GetCurrentProcess();
string nativeRoot=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"occt"));
var nativeModules=process.Modules.Cast<ProcessModule>().Where(m=>
    string.Equals(Path.GetDirectoryName(Path.GetFullPath(m.FileName)),nativeRoot,StringComparison.OrdinalIgnoreCase))
    .Select(m=>new{name=m.ModuleName,path=m.FileName,sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(m.FileName)))})
    .OrderBy(m=>m.name,StringComparer.Ordinal).ToArray();
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
File.WriteAllText(output,JsonSerializer.Serialize(new{sdk="8.0.1-preview.88",rows,nativeModules,
    directedRoundingCertified=false,completeFiniteDomainProved=false,productFeatureAccepted=false,AFComplete=false},new JsonSerializerOptions{WriteIndented=true}));
Console.WriteLine("Sixteen original spline-edge coefficient/parameter checks completed; whole-domain and interval proof remain separate.");
