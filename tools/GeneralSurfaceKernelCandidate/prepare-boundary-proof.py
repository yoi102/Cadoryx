"""Freeze a small, OCCT-free coefficient-proof qualification without changing candidate13."""
from pathlib import Path
import json,hashlib,argparse
parser=argparse.ArgumentParser();parser.add_argument('--iteration',type=int,choices=(1,2,3,4),default=1);iteration=parser.parse_args().iteration
root=Path(__file__).resolve().parents[2]
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
stage=root/f'artifacts/d8-boundary-coefficient-draft1/qualification{iteration}'
assert not stage.exists();stage.mkdir()
work=stage/'workspace';work.mkdir()
source=root/'artifacts/d8-boundary-coefficient-draft1'
names=['ProjectedBoundaryCoefficientProof.cs','ProjectedBoundaryCoefficientProofTests.cs','OcctGeneralSurfaceProjectionProof.cs']
if iteration>=3:names.append('StoredBoundaryTransformProofTests.cs')
rows=[]
for name in names:
    p=source/name if iteration==1 else (root/'Cadoryx.Kernel.Occt'/name if name=='OcctGeneralSurfaceProjectionProof.cs' else root/'tools/GeneralSurfaceKernelCandidate/drafts'/name)
    frozen=stage/'source'/name;frozen.parent.mkdir(exist_ok=True);frozen.write_bytes(p.read_bytes())
    content=frozen.read_text(encoding='utf-8-sig')
    if name.endswith('Tests.cs'):
        class_name=Path(name).stem
        anchor=f'public sealed class {class_name}\n{{'
        assert content.count(anchor)==1
        content=content.replace(anchor,f'public sealed class {class_name} : IDisposable\n{{\n    public {class_name}()=>NativeObservation.Record("before");\n    public void Dispose()=>NativeObservation.Record("after");')
    target=work/name;target.write_text(content,encoding='utf-8')
    rows.append(dict(source=str(frozen),originalSourcePath=str(p),sourceSha256=sha(frozen),copy=str(target),sha256=sha(target),instrumentationOnly=name.endswith('Tests.cs')))
sdk=json.loads((root/'artifacts/d8-sdk89-reception1/sdk-reception.json').read_text())
(work/'expected-native.json').write_text(json.dumps([r['name'] for r in sdk['native62']]),encoding='utf-8')
(work/'NativeObservation.cs').write_text('''using System.Diagnostics;
using System.Text.Json;
using Xunit;
namespace Cadoryx.Tests;
internal static class NativeObservation
{
    private static readonly object ObservationGate=new();
    public static void Record(string phase)
    {
        var names=JsonSerializer.Deserialize<string[]>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"expected-native.json")))!;
        Assert.Equal(62,names.Length);
        var expected=new HashSet<string>(names,StringComparer.OrdinalIgnoreCase);
        using var process=Process.GetCurrentProcess();
        var actual=process.Modules.Cast<ProcessModule>().Where(m=>expected.Contains(m.ModuleName)).Select(m=>new{name=m.ModuleName,path=m.FileName}).ToArray();
        string output=Environment.GetEnvironmentVariable("CADORYX_BOUNDARY_PROOF_OBSERVATION")??throw new InvalidOperationException("Observation destination missing.");
        lock(ObservationGate)File.AppendAllText(output,JsonSerializer.Serialize(new{phase,pid=process.Id,observed=actual.Length,modules=actual})+Environment.NewLine);
        Assert.Empty(actual);
    }
}
''',encoding='utf-8')
(work/'Proof.Tests.csproj').write_text('''<Project Sdk="Microsoft.NET.Sdk">
 <PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><IsTestProject>true</IsTestProject><IsPackable>false</IsPackable></PropertyGroup>
 <ItemGroup><PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.0.1"/><PackageReference Include="xunit" Version="2.9.3"/><PackageReference Include="xunit.runner.visualstudio" Version="3.1.5"/></ItemGroup>
 <ItemGroup><None Update="expected-native.json" CopyToOutputDirectory="PreserveNewest"/></ItemGroup>
</Project>
''',encoding='utf-8')
(stage/'preparation.json').write_text(json.dumps(dict(state='SMALL_MANAGED_COEFFICIENT_PROOF_PREPARED_NOT_COMPILED',iteration=iteration,sourceInputs=rows,files=[dict(path=p.name,sha256=sha(p)) for p in sorted(work.iterdir())],testsExpected={1:6,2:10,3:22,4:22}[iteration],productionApplied=False,nativeBindingVerified=False,materialVerified=False,AFComplete=False),indent=2)+'\n')
print(f'Prepared isolated{ {1:6,2:10,3:22,4:22}[iteration]} coefficient cases with per-case actual62-name module observation; no application/SDK references.')
