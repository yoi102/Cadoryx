"""Keep the failed full-test assemblies exact; substitute only a freshly compiled Agent."""
from pathlib import Path
import hashlib
import json
import shutil

ROOT = Path(__file__).resolve().parents[2]
stage = ROOT / 'artifacts/f5-feedback-omission-1'
assert not stage.exists()
stage.mkdir()
read = lambda path: json.loads(path.read_text(encoding='utf-8-sig'))
sha = lambda path: hashlib.sha256(path.read_bytes()).hexdigest().upper()
ref = lambda path: dict(path=str(path.resolve()), sha256=sha(path))
freeze_path = ROOT / 'artifacts/af-final87-10/freeze.json'
freeze = read(freeze_path)
sources = []
agent = stage / 'Agent'
agent.mkdir()
for source in sorted((ROOT / 'Cadoryx.Agent').rglob('*.cs')):
    if any(part in ('bin', 'obj') for part in source.parts):
        continue
    target = agent / source.relative_to(ROOT / 'Cadoryx.Agent')
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(source, target)
    sources.append(dict(original=ref(source), copied=ref(target)))
tests = []
for configuration in freeze['configurations']:
    frozen = Path(configuration['testDirectory'])
    output = stage / configuration['configuration'].lower()
    shutil.copytree(frozen, output, ignore=shutil.ignore_patterns('occt'))
    payload = [dict(path=p.relative_to(output).as_posix(), sha256=sha(p)) for p in sorted(output.rglob('*')) if p.is_file()]
    assert sha(output / 'Cadoryx.Tests.dll') == sha(frozen / 'Cadoryx.Tests.dll')
    project = stage / f"Agent-{configuration['configuration']}.csproj"
    project.write_text(f'''<Project Sdk="Microsoft.NET.Sdk">
 <PropertyGroup><TargetFramework>net10.0</TargetFramework><AssemblyName>Cadoryx.Agent</AssemblyName><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup>
 <ItemGroup><Compile Include="Agent/**/*.cs"/><Reference Include="Cadoryx.AI.Contracts"><HintPath>{(frozen/'Cadoryx.AI.Contracts.dll').as_posix()}</HintPath><Private>false</Private></Reference>
 <InternalsVisibleTo Include="Cadoryx.Tests"/><InternalsVisibleTo Include="Cadoryx.Agent.Tests"/><InternalsVisibleTo Include="Cadoryx.ViewModels.Tests"/></ItemGroup>
</Project>''', encoding='utf-8')
    tests.append(dict(configuration=configuration['configuration'], frozenTestDirectory=str(frozen), output=str(output),
                      originalTestAssembly=ref(frozen/'Cadoryx.Tests.dll'), project=ref(project), originalPayload=payload))
original_tests = []
for name in ('AgentSuccessfulActionReceiptTests.cs', 'AgentLatestToolFeedbackRetentionTests.cs'):
    before = Path(freeze['workspace']) / 'Cadoryx.Tests' / name
    after = ROOT / 'Cadoryx.Tests' / name
    assert sha(before) == sha(after)
    original_tests.append(ref(before))
record = dict(state='EXACT_ORIGINAL_FULL_TEST_ASSEMBLIES_AND_CURRENT_AGENT_SOURCE_PREPARED_PURE_MANAGED_RUNTIME_PENDING',
              freeze=ref(freeze_path), sources=sources, configurations=tests, originalTestSources=original_tests,
              originalAssertionsOrBudgetsChanged=False, nativePayloadIntentionallyExcluded=True,
              nativeOrDesktopAcceptance=False, AFComplete=False)
(stage/'preparation.json').write_text(json.dumps(record, indent=2)+'\n', encoding='utf-8')
print('Prepared exact candidate10 test assemblies for original omission2 + feedback6; only Agent will be recompiled.')
