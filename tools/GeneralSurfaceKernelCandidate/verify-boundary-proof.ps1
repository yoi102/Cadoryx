param([ValidateSet(1,2,3,4)][int]$Iteration=1)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. (Join-Path $taskRoot 'tools/CurrentCadCandidate/require-current-return.ps1')
Assert-CurrentSdkNativeReturn -TaskRoot $taskRoot
$taskStage=Join-Path $taskRoot ('artifacts/d8-boundary-coefficient-draft1/qualification'+$Iteration)
$taskWork=Join-Path $taskStage 'workspace'
if(Test-Path (Join-Path $taskStage 'started.json')){throw 'Preserve original proof qualification'}
@{startedUtc=[DateTimeOffset]::UtcNow.ToString('o');AFComplete=$false}|ConvertTo-Json|Set-Content (Join-Path $taskStage 'started.json')
. (Join-Path $taskRoot 'tools/FinalCadAcceptance/resolve-stable-dotnet.ps1')
$taskCompiler=Resolve-FinalStableDotnet -TaskRoot $taskRoot
$env:MSBUILDDISABLENODEREUSE='1'
function Invoke-CoefficientStage([string]$Name,[string[]]$Arguments){
 & $taskCompiler.path @Arguments *> (Join-Path $taskStage ($Name+'.log'))
 $taskCode=$LASTEXITCODE
 @{exitCode=$taskCode;arguments=$Arguments}|ConvertTo-Json -Depth 5|Set-Content (Join-Path $taskStage ($Name+'-exit.json'))
 if($taskCode -ne 0){throw ('Coefficient proof '+$Name+' failed; preserve evidence')}
}
Push-Location $taskWork
try{
 Invoke-CoefficientStage 'restore' @('restore','Proof.Tests.csproj','--configfile',(Join-Path $taskRoot 'NuGet.Config'),'-v:minimal')
 Invoke-CoefficientStage 'restore-locked' @('restore','Proof.Tests.csproj','--locked-mode','--configfile',(Join-Path $taskRoot 'NuGet.Config'),'-v:minimal')
 foreach($taskConfig in @('Release','Debug')){
  $taskLabel=$taskConfig.ToLower()
  Invoke-CoefficientStage ('build-'+$taskLabel) @('build','Proof.Tests.csproj','-c',$taskConfig,'--no-restore','--disable-build-servers','-p:UseSharedCompilation=false','-v:minimal')
  $env:CADORYX_BOUNDARY_PROOF_OBSERVATION=Join-Path $taskStage ('native-observation-'+$taskLabel+'.jsonl')
  Invoke-CoefficientStage ('runtime-'+$taskLabel) @('vstest',(Join-Path $taskWork ('bin/'+$taskConfig+'/net10.0/Proof.Tests.dll')),'/Logger:trx;LogFileName=runtime.trx',('/ResultsDirectory:'+(Join-Path $taskStage $taskLabel)))
 }
}finally{Pop-Location}
