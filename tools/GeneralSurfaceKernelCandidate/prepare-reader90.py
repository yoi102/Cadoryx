"""Freeze a public-package test of the application reader after SDK90 reception."""
from pathlib import Path
import argparse
import hashlib
import json
import shutil

ROOT=Path(__file__).resolve().parents[2]
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref=lambda p:dict(path=str(p),sha256=sha(p))
parser=argparse.ArgumentParser()
parser.add_argument('--attempt',type=int,default=1)
args=parser.parse_args()
assert 1<=args.attempt<=20
reception=ROOT/'artifacts/d8-sdk90-reception1/sdk-reception.json'
sdk=json.loads(reception.read_text(encoding='utf-8-sig'))
assert sdk['state']=='FINAL90_EXACT_LOCAL_PACKAGES_INDEPENDENTLY_RECEIVED_APPLICATION_NOT_RUN'
assert sdk['version']=='8.0.1-preview.90' and len(sdk['packages'])==14
for row in sdk['packages']:assert sha(Path(sdk['feed'])/row['name'])==row['sha256']
stage=ROOT/f'artifacts/d8-reader90-qualification{args.attempt}'
assert not stage.exists()
stage.mkdir();work=stage/'workspace';work.mkdir()
sources=[ROOT/'tools/GeneralSurfaceKernelCandidate/drafts'/name for name in (
    'ProjectedBoundaryCoefficientProof.cs','OriginalBoundaryCoefficientReader90.cs','OriginalBoundaryReader90NativeTests.cs',
    'DirectionalBoundaryCoefficientCertificate90.cs','BoundaryEvaluationBasisProof.cs')]
sources.append(ROOT/'Cadoryx.Kernel.Occt/OcctGeneralSurfaceProjectionProof.cs')
rows=[]
for p in sources:
    copied=work/p.name;shutil.copyfile(p,copied)
    rows.append(dict(source=ref(p),copy=ref(copied)))
fixtures=work/'fixtures';fixtures.mkdir()
for name,expected in [('d8-bezier-plane-line-boundary.brep','A84C63013177A7414EFD8D7A448048B1C9CCF8C072F3099A62811236612A11CB'),
                      ('d8-bspline-plane-line-boundary.brep','80C14A9AE1A13407480853B78AD67C7FD1EF7E535A7168FBFE982D57B7DD4115')]:
    original=ROOT/'Cadoryx.Tests/Fixtures/Exchange'/name
    assert sha(original)==expected
    shutil.copyfile(original,fixtures/name)
    rows.append(dict(source=ref(original),copy=ref(fixtures/name)))
(work/'expected-native.json').write_text(json.dumps(sdk['native62'],indent=2)+'\n')
(work/'ReaderNativeObservation.cs').write_text('''using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;
namespace Cadoryx.Tests;
internal static class ReaderNativeObservation
{
    private static readonly object Gate=new();
    public static void Record()
    {
        using var expected=JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"expected-native.json")));
        var hashes=expected.RootElement.EnumerateArray().ToDictionary(r=>r.GetProperty("name").GetString()!,r=>r.GetProperty("sha256").GetString()!,StringComparer.OrdinalIgnoreCase);
        Assert.Equal(62,hashes.Count);
        using var process=Process.GetCurrentProcess();
        var modules=process.Modules.Cast<ProcessModule>().Where(m=>hashes.ContainsKey(m.ModuleName)).Select(m=>new{name=m.ModuleName,path=m.FileName,sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(m.FileName)))}).ToArray();
        Assert.Equal(62,modules.Length);
        foreach(var m in modules)
        {
            Assert.Equal(hashes[m.name],m.sha256);
            Assert.Equal(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"occt",m.name)),Path.GetFullPath(m.path));
        }
        string output=Environment.GetEnvironmentVariable("CADORYX_READER90_OBSERVATIONS")??throw new InvalidOperationException("Observation output required.");
        lock(Gate)File.AppendAllText(output,JsonSerializer.Serialize(new{pid=process.Id,observed=modules.Length,modules})+Environment.NewLine);
    }
}
''',encoding='utf-8')
(work/'Reader.Tests.csproj').write_text('''<Project Sdk="Microsoft.NET.Sdk">
 <PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><IsTestProject>true</IsTestProject><IsPackable>false</IsPackable><PlatformTarget>x64</PlatformTarget><RuntimeIdentifier>win-x64</RuntimeIdentifier><RestorePackagesWithLockFile>true</RestorePackagesWithLockFile></PropertyGroup>
 <ItemGroup><PackageReference Include="OcctSharp" Version="[8.0.1-preview.90]"/><PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.0.1"/><PackageReference Include="xunit" Version="2.9.3"/><PackageReference Include="xunit.runner.visualstudio" Version="3.1.5"/></ItemGroup>
 <ItemGroup><None Update="expected-native.json" CopyToOutputDirectory="PreserveNewest"/><None Update="fixtures/*.brep" CopyToOutputDirectory="PreserveNewest"/></ItemGroup>
</Project>
''',encoding='utf-8')
shutil.copyfile(ROOT/'global.json',work/'global.json')
from xml.sax.saxutils import escape
(work/'NuGet.Config').write_text(f'''<configuration><packageSources><clear/><add key="exact90" value="{escape(sdk['feed'],{'"':'&quot;'})}"/><add key="nuget.org" value="https://api.nuget.org/v3/index.json"/></packageSources><packageSourceMapping><packageSource key="exact90"><package pattern="OcctSharp*"/></packageSource><packageSource key="nuget.org"><package pattern="*"/></packageSource></packageSourceMapping></configuration>''',encoding='utf-8')
(stage/'preparation.json').write_text(json.dumps(dict(state='READER90_PUBLIC_PACKAGE_NATIVE10_PREPARED_NOT_COMPILED',reception=ref(reception),workspace=str(work),inputs=rows,files=[ref(p) for p in sorted(work.rglob('*')) if p.is_file()],expectedCases=10,compiled=False,productApplied=False,AFComplete=False),indent=2)+'\n')
print('Reader90 native10 frozen against independently received exact14 packages; not compiled.')
