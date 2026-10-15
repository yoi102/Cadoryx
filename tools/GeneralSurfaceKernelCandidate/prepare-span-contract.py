"""Freeze pure business-state FromUntil reference tests; no native or recipe activation."""
from pathlib import Path
import hashlib
import json
import shutil
import argparse

ROOT=Path(__file__).resolve().parents[2]
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref=lambda p:dict(path=str(p),sha256=sha(p))
parser=argparse.ArgumentParser();parser.add_argument('--attempt',type=int,default=1);args=parser.parse_args()
assert 1<=args.attempt<=20
stage=ROOT/f'artifacts/d8-span-contract{args.attempt}';assert not stage.exists()
stage.mkdir();work=stage/'workspace';work.mkdir()
sources=[ROOT/'Cadoryx.Db/FiniteSurfaceSpanReference.cs',ROOT/'tools/GeneralSurfaceKernelCandidate/drafts/FiniteSurfaceSpanReferenceTests.cs']
rows=[]
for source in sources:
    target=work/source.name;text=source.read_text(encoding='utf-8-sig')
    if source.name.endswith('Tests.cs'):
        anchor='public sealed class FiniteSurfaceSpanReferenceTests\n{'
        assert text.count(anchor)==1
        text=text.replace(anchor,'public sealed class FiniteSurfaceSpanReferenceTests : IDisposable\n{\n    public FiniteSurfaceSpanReferenceTests()=>SpanNativeObservation.Record("before");\n    public void Dispose()=>SpanNativeObservation.Record("after");')
    target.write_text(text,encoding='utf-8')
    rows.append(dict(source=ref(source),copy=ref(target),observationInstrumentationOnly=source.name.endswith('Tests.cs')))
sdk=read(ROOT/'artifacts/d8-sdk90-reception1/sdk-reception.json')
(work/'expected-native.json').write_text(json.dumps([r['name'] for r in sdk['native62']]),encoding='utf-8')
(work/'SpanNativeObservation.cs').write_text('''using System.Diagnostics;
using System.Text.Json;
using Xunit;
namespace Cadoryx.Tests;
internal static class SpanNativeObservation
{
    private static readonly object Gate=new();
    public static void Record(string phase)
    {
        var names=JsonSerializer.Deserialize<string[]>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"expected-native.json")))!;
        Assert.Equal(62,names.Length);
        var expected=new HashSet<string>(names,StringComparer.OrdinalIgnoreCase);
        using var process=Process.GetCurrentProcess();
        var modules=process.Modules.Cast<ProcessModule>().Where(m=>expected.Contains(m.ModuleName)).Select(m=>new{name=m.ModuleName,path=m.FileName}).ToArray();
        Assert.Empty(modules);
        string output=Environment.GetEnvironmentVariable("CADORYX_SPAN_CONTRACT_OBSERVATION")??throw new InvalidOperationException("Observation destination required.");
        lock(Gate)File.AppendAllText(output,JsonSerializer.Serialize(new{phase,pid=process.Id,observed=modules.Length,modules})+Environment.NewLine);
    }
}
''',encoding='utf-8')
binary_root=ROOT/'artifacts/af-final87-16/workspace/Cadoryx.Db/bin'
libraries=[binary_root/config/'net10.0/Cadoryx.Db.dll' for config in ('Release','Debug')]
assert all(p.is_file() for p in libraries)
(work/'Span.Tests.csproj').write_text(f'''<Project Sdk="Microsoft.NET.Sdk">
 <PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><IsTestProject>true</IsTestProject><IsPackable>false</IsPackable><RestorePackagesWithLockFile>true</RestorePackagesWithLockFile></PropertyGroup>
 <ItemGroup><Reference Include="Cadoryx.Db"><HintPath>{binary_root.as_posix()}/$(Configuration)/net10.0/Cadoryx.Db.dll</HintPath></Reference></ItemGroup>
 <ItemGroup><PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.0.1"/><PackageReference Include="xunit" Version="2.9.3"/><PackageReference Include="xunit.runner.visualstudio" Version="3.1.5"/></ItemGroup>
 <ItemGroup><None Update="expected-native.json" CopyToOutputDirectory="PreserveNewest"/></ItemGroup>
</Project>''',encoding='utf-8')
shutil.copyfile(ROOT/'global.json',work/'global.json')
(work/'NuGet.Config').write_text('<configuration><packageSources><clear/><add key="nuget.org" value="https://api.nuget.org/v3/index.json"/></packageSources></configuration>',encoding='utf-8')
(stage/'preparation.json').write_text(json.dumps(dict(state='FROMUNTIL_REFERENCE_DATA_CONTRACT27_PREPARED_NOT_COMPILED',sourceInputs=rows,baseDbAssemblies=[ref(p) for p in libraries],files=[ref(p) for p in sorted(work.iterdir())],expectedCases=27,SDKPackageReference=False,geometryConstructed=False,recipeActivated=False,persistedFormatChanged=False,AFComplete=False),indent=2)+'\n')
print('Pure FromUntil data contract27 prepared against frozen actual Db assemblies; no SDK or native references.')
