"""Run the same new cases against the preceding Agent source without touching root."""
from pathlib import Path
import subprocess,shutil,json,hashlib
ROOT=Path(__file__).resolve().parents[2]
STAGE=ROOT/'artifacts/f5-latest-feedback-1/old-agent-1'
assert not STAGE.exists();STAGE.mkdir()
agent=STAGE/'Agent';agent.mkdir()
for path in (ROOT/'Cadoryx.Agent').rglob('*.cs'):
    if any(part in ('bin','obj') for part in path.parts):continue
    target=agent/path.relative_to(ROOT/'Cadoryx.Agent');target.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(path,target)
before=subprocess.check_output(['git','show','HEAD:Cadoryx.Agent/AgentRequestContextBuilder.cs'],cwd=ROOT)
(agent/'AgentRequestContextBuilder.cs').write_bytes(before)
(agent/'Agent.csproj').write_text(f'''<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><AssemblyName>Cadoryx.Agent</AssemblyName></PropertyGroup><ItemGroup><ProjectReference Include="{ROOT.as_posix()}/Cadoryx.AI.Contracts/Cadoryx.AI.Contracts.csproj"/><InternalsVisibleTo Include="Cadoryx.Agent.Tests"/></ItemGroup></Project>''',encoding='utf-8')
tests=STAGE/'Tests';tests.mkdir()
shutil.copyfile(ROOT/'Cadoryx.Tests/AgentLatestToolFeedbackRetentionTests.cs',tests/'AgentLatestToolFeedbackRetentionTests.cs')
shutil.copytree(ROOT/'Cadoryx.Tests/Fixtures/AgentContext/LatestToolFeedback',tests/'Fixtures/AgentContext/LatestToolFeedback')
(tests/'Tests.csproj').write_text('''<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><IsTestProject>true</IsTestProject><AssemblyName>Cadoryx.Agent.Tests</AssemblyName></PropertyGroup><ItemGroup><ProjectReference Include="../Agent/Agent.csproj"/><PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1"/><PackageReference Include="xunit" Version="2.9.3"/><PackageReference Include="xunit.runner.visualstudio" Version="3.1.5" PrivateAssets="all"/><None Update="Fixtures/**/*" CopyToOutputDirectory="PreserveNewest"/></ItemGroup></Project>''',encoding='utf-8')
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
assert sha(tests/'AgentLatestToolFeedbackRetentionTests.cs')==sha(ROOT/'Cadoryx.Tests/AgentLatestToolFeedbackRetentionTests.cs')
(STAGE/'preparation.json').write_text(json.dumps(dict(oldHead=subprocess.check_output(['git','rev-parse','HEAD'],cwd=ROOT,text=True).strip(),oldBuilderSha256=sha(agent/'AgentRequestContextBuilder.cs'),sameNewTestSha256=sha(tests/'AgentLatestToolFeedbackRetentionTests.cs'),onlyAgentBuilderChanged=True,modelRerun=False,AFComplete=False),indent=2)+'\n',encoding='utf-8')
print('Isolated old builder prepared; same exact4 new tests and original fixtures; root unchanged.')
