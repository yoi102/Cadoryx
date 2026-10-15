param([ValidateRange(1,20)][int]$Attempt=1)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. (Join-Path $taskRoot 'tools/CurrentCadCandidate/require-current-return.ps1')
Assert-CurrentSdkNativeReturn -TaskRoot $taskRoot
$taskStage=Join-Path $taskRoot ('artifacts/d8-span-contract'+$Attempt)
$taskWork=Join-Path $taskStage 'workspace'
if(Test-Path (Join-Path $taskStage 'started.json')){throw 'Preserve original pure data-contract attempt'}
. (Join-Path $taskRoot 'tools/FinalCadAcceptance/resolve-stable-dotnet.ps1')
$taskCompiler=Resolve-FinalStableDotnet -TaskRoot $taskRoot
$env:MSBUILDDISABLENODEREUSE='1'
@{startedUtc=[DateTimeOffset]::UtcNow.ToString('o');pid=$PID;scope='Pure data contract only; per-case actual OCCT module count must remain zero';AFComplete=$false}|ConvertTo-Json|Set-Content (Join-Path $taskStage 'started.json')
function Invoke-SpanStep([string]$Name,[string[]]$Arguments){
 $taskLog=Join-Path $taskStage ($Name+'.log')
 & $taskCompiler.path @Arguments *> $taskLog
 $taskCode=$LASTEXITCODE
 @{exitCode=$taskCode;arguments=$Arguments;logSHA256=(Get-FileHash $taskLog).Hash}|ConvertTo-Json -Depth 5|Set-Content (Join-Path $taskStage ($Name+'-exit.json'))
 Get-Content $taskLog -Tail 4
 if($taskCode -ne 0){throw ('Span contract '+$Name+' failed; preserve evidence')}
}
Push-Location $taskWork
try{
 $taskCache='-p:RestorePackagesPath='+(Join-Path $taskStage 'packages')
 Invoke-SpanStep 'restore' @('restore','Span.Tests.csproj','--configfile','NuGet.Config',$taskCache,'-v:minimal')
 Invoke-SpanStep 'restore-locked' @('restore','Span.Tests.csproj','--locked-mode','--configfile','NuGet.Config',$taskCache,'-v:minimal')
 foreach($taskConfig in @('Release','Debug')){
  $taskLabel=$taskConfig.ToLower()
  Invoke-SpanStep ('build-'+$taskLabel) @('build','Span.Tests.csproj','-c',$taskConfig,'--no-restore','--disable-build-servers','-p:UseSharedCompilation=false',$taskCache,'-v:minimal')
  $env:CADORYX_SPAN_CONTRACT_OBSERVATION=Join-Path $taskStage ('native-observation-'+$taskLabel+'.jsonl')
  Invoke-SpanStep ('runtime-'+$taskLabel) @('vstest',(Join-Path $taskWork ('bin/'+$taskConfig+'/net10.0/Span.Tests.dll')),'/Logger:trx;LogFileName=runtime.trx',('/ResultsDirectory:'+(Join-Path $taskStage $taskLabel)))
 }
}finally{Pop-Location}
