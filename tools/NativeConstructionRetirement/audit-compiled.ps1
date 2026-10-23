[CmdletBinding()]
param([Parameter(Mandatory)][string]$Manifest,[Parameter(Mandatory)][string]$Output,[switch]$IncludeTorusWedge,[switch]$IncludeTopologyFactories,[switch]$IncludeCurveFactories,[switch]$IncludeConstructionFactories)
$ErrorActionPreference='Stop'
if(Test-Path -LiteralPath $Output){throw 'Preserve compiled audit output'}
if(![IO.Path]::GetFullPath($Output).StartsWith('G:\proCache\Cadoryx\persistent\',[StringComparison]::OrdinalIgnoreCase)){throw 'Owned persistent G output required'}
$taskToolTemp=Join-Path ([IO.Path]::GetDirectoryName($Output)) 'metadata-temp'
$null=New-Item -ItemType Directory -Path $taskToolTemp -Force
$env:TEMP=$taskToolTemp;$env:TMP=$taskToolTemp
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
public static class PrimitiveConsumerAudit
{
    public static string Inspect(string[] files,bool includeTorusWedge,bool includeTopology,bool includeCurves,bool includeConstruction)
    {
        var rows=new List<object>();
        var old=new List<object>();
        var imports=new List<object>();
        var leakedFixtures=new List<string>();
        var retired=new HashSet<string>(StringComparer.Ordinal){"CreateBox","CreateSphere","CreateCylinder","CreateCone"};
        if(includeTorusWedge||includeTopology||includeCurves||includeConstruction)retired.UnionWith(new[]{"CreateTorus","CreateWedge"});
        if(includeTopology||includeCurves||includeConstruction)retired.UnionWith(new[]{"CreateEdge","CreateWire","CreatePolygonWire","CreatePlanarFace","CreateCircleEdge","CreateEllipseEdge"});
        if(includeCurves||includeConstruction)retired.UnionWith(new[]{"CreateArcEdge","CreateBezierEdge","CreateInterpolatedEdge"});
        if(includeConstruction)retired.UnionWith(new[]{"CreateCompound","CreateLoft","CreatePipe","Sew"});
        foreach(var file in files)
        {
            using var stream=File.OpenRead(file);
            using var pe=new PEReader(stream);
            var reader=pe.GetMetadataReader();
            var assembly=reader.GetString(reader.GetAssemblyDefinition().Name);
            foreach(var handle in reader.MemberReferences)
            {
                var member=reader.GetMemberReference(handle);
                var name=reader.GetString(member.Name);
                if(!retired.Contains(name)&&!(includeConstruction&&name=="CreateShape"))continue;
                if(member.Parent.Kind!=HandleKind.TypeReference)continue;
                var type=reader.GetTypeReference((TypeReferenceHandle)member.Parent);
                if(reader.GetString(type.Namespace)!="OcctSharp")continue;
                string owner=reader.GetString(type.Name);
                if(!((owner=="ShapeFactory"&&retired.Contains(name))||(includeConstruction&&owner=="SketchExpressionRegion2d"&&name=="CreateShape")))continue;
                old.Add(new {assembly,declaringType=owner,member=name,file});
            }
            foreach(var handle in reader.MethodDefinitions)
            {
                var method=reader.GetMethodDefinition(handle);
                if((method.Attributes&MethodAttributes.PinvokeImpl)==0)continue;
                var import=method.GetImport();
                var module=reader.GetString(reader.GetModuleReference(import.Module).Name);
                if(module.Contains("occt",StringComparison.OrdinalIgnoreCase))imports.Add(new {assembly,module,file});
            }
            if(assembly.StartsWith("Cadoryx.",StringComparison.Ordinal)&&assembly!="Cadoryx.Tests")
                foreach(var handle in reader.TypeDefinitions)
                {
                    var type=reader.GetTypeDefinition(handle);
                    var name=reader.GetString(type.Name);
                    if(name=="NativePrimitiveFixtures"||name=="NativeTopologyFixtures"||name=="NativeConstructionFixtures")leakedFixtures.Add(file);
                }
            rows.Add(new {assembly,file,sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))});
        }
        return JsonSerializer.Serialize(new {state="METADATA_ONLY_NOT_RUNTIME",assemblies=rows,
            retiredFactoryReferences=old,directOcctImports=imports,productFixtureLeaks=leakedFixtures,
            sdkOrNativeLoaded=false},new JsonSerializerOptions{WriteIndented=true});
    }
}
'@
$files=[string[]]@(Get-Content -LiteralPath $Manifest -Raw|ConvertFrom-Json)
if($files.Count -ne 55){throw 'Exact55 primary assembly paths required'}
$text=[PrimitiveConsumerAudit]::Inspect($files,[bool]$IncludeTorusWedge,[bool]$IncludeTopologyFactories,[bool]$IncludeCurveFactories,[bool]$IncludeConstructionFactories)
[IO.File]::WriteAllText($Output,$text)
$result=$text|ConvertFrom-Json
if($result.retiredFactoryReferences.Count -or $result.directOcctImports.Count -or $result.productFixtureLeaks.Count){throw 'Compiled consumer still references retired factories/imports or leaks test fixture'}
if($IncludeConstructionFactories){'PASS55 primary assemblies: zero targeted19 factory and1 generated-region references, zero OCCT imports, zero product fixture leaks; no SDK/native load'}
elseif($IncludeCurveFactories){'PASS55 primary assemblies: zero retired15 references, zero OCCT imports, zero product fixture leaks; no SDK/native load'}
elseif($IncludeTopologyFactories){'PASS55 primary assemblies: zero retired12 references, zero OCCT imports, zero product fixture leaks; no SDK/native load'}
elseif($IncludeTorusWedge){'PASS55 primary assemblies: zero retired6 references, zero OCCT imports, zero product fixture leaks; no SDK/native load'}
else{'PASS55 primary assemblies: zero retired4 references, zero OCCT imports, zero product fixture leaks; no SDK/native load'}
