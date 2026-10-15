param([ValidateRange(1,20)][int]$Attempt=1)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. (Join-Path $taskRoot 'tools/CurrentCadCandidate/require-current-return.ps1')
Assert-CurrentSdkNativeReturn -TaskRoot $taskRoot
$taskStage=Join-Path $taskRoot ('artifacts/d8-context-material91-'+$Attempt)
$taskPreparation=Get-Content -LiteralPath (Join-Path $taskStage 'preparation.json') -Raw|ConvertFrom-Json
if($taskPreparation.state -cne 'CONTEXT91_ORIGINAL26_FROMUNTIL16_EVALUATOR21_PREPARED_NOT_COMPILED' -or
 $taskPreparation.expectedCases -ne 63 -or $taskPreparation.expectedNativeCases -ne 46 -or
 $taskPreparation.originalCaseNames.Count -ne 26){throw 'Exact contextual63 preparation required'}
foreach($taskInput in @($taskPreparation.reception,$taskPreparation.baseline)+@($taskPreparation.addedSources)+@($taskPreparation.files)){
 if((Get-FileHash -LiteralPath $taskInput.path).Hash -cne $taskInput.sha256){throw 'Prepared source, package reception or baseline evidence changed'}
}
if(Test-Path -LiteralPath (Join-Path $taskStage 'started.json')){throw 'Preserve prior qualification attempt'}
. (Join-Path $taskRoot 'tools/FinalCadAcceptance/resolve-stable-dotnet.ps1')
$taskCompiler=Resolve-FinalStableDotnet -TaskRoot $taskRoot
$env:MSBUILDDISABLENODEREUSE='1'
@{startedUtc=[DateTimeOffset]::UtcNow.ToString('o');compiler=$taskCompiler;AFComplete=$false}|ConvertTo-Json -Depth 5|Set-Content (Join-Path $taskStage 'started.json')
function Invoke-ContextStage([string]$Name,[string[]]$Arguments){
 $taskLog=Join-Path $taskStage ($Name+'.log')
 & $taskCompiler.path @Arguments *> $taskLog
 $taskCode=$LASTEXITCODE
 @{exitCode=$taskCode;arguments=$Arguments;logSha256=(Get-FileHash -LiteralPath $taskLog).Hash}|ConvertTo-Json -Depth 5|Set-Content (Join-Path $taskStage ($Name+'-exit.json'))
 Get-Content -LiteralPath $taskLog -Tail 4
 if($taskCode -ne 0){throw ('Context91 '+$Name+' failed; preserve original evidence')}
}
$taskPreviousObservation=$env:CADORYX_READER90_OBSERVATIONS
Push-Location $taskPreparation.workspace
try{
 $taskCache='-p:RestorePackagesPath='+(Join-Path $taskStage 'packages')
 Invoke-ContextStage 'restore' @('restore','Reader.Tests.csproj','--configfile','NuGet.Config',$taskCache,'-v:minimal')
 Invoke-ContextStage 'restore-locked' @('restore','Reader.Tests.csproj','--locked-mode','--configfile','NuGet.Config',$taskCache,'-v:minimal')
 foreach($taskConfig in @('Release','Debug')){
  $taskLabel=$taskConfig.ToLowerInvariant()
  Invoke-ContextStage ('build-'+$taskLabel) @('build','Reader.Tests.csproj','-c',$taskConfig,'--no-restore','--disable-build-servers','-p:UseSharedCompilation=false',$taskCache,'-v:minimal')
  $env:CADORYX_READER90_OBSERVATIONS=Join-Path $taskStage ('actual-native-'+$taskLabel+'.jsonl')
  Invoke-ContextStage ('runtime-'+$taskLabel) @('vstest',(Join-Path $taskPreparation.workspace ('bin/'+$taskConfig+'/net10.0/win-x64/Reader.Tests.dll')),'/Logger:trx;LogFileName=runtime.trx',('/ResultsDirectory:'+(Join-Path $taskStage $taskLabel)))
  [xml]$taskTrx=Get-Content -LiteralPath (Join-Path $taskStage ($taskLabel+'/runtime.trx')) -Raw
  $taskCounters=$taskTrx.TestRun.ResultSummary.Counters
  if([int]$taskCounters.total -ne 63 -or [int]$taskCounters.executed -ne 63 -or
   [int]$taskCounters.passed -ne 63 -or [int]$taskCounters.failed -ne 0 -or [int]$taskCounters.notExecuted -ne 0){throw 'Expected all contextual63 cases, zero skipped'}
  $taskResults=@($taskTrx.SelectNodes("//*[local-name()='UnitTestResult']"))
  foreach($taskOldCase in $taskPreparation.originalCaseNames){
   if(@($taskResults|Where-Object {$_.testName -ceq $taskOldCase -and $_.outcome -ceq 'Passed'}).Count -ne 1){throw 'Original26 case name or multiplicity changed'}
  }
  if(@($taskResults|Where-Object {$_.testName -clike 'Cadoryx.Tests.FiniteFromUntilNativeCandidate91Tests.*'}).Count -ne 4 -or
   @($taskResults|Where-Object {$_.testName -clike 'Cadoryx.Tests.FiniteFromUntilCut91NativeTests.*'}).Count -ne 4){throw 'Missing independent add/cut FromUntil cases'}
  if(@($taskResults|Where-Object {$_.testName -clike 'Cadoryx.Tests.SurfaceEvaluatorBranchProofTests.*'}).Count -ne 17 -or
   @($taskResults|Where-Object {$_.testName -clike 'Cadoryx.Tests.NativeSurfaceEvaluatorProof91Tests.*'}).Count -ne 4){throw 'Missing mathematical/native evaluator trace cases'}
  if(@($taskResults|Where-Object {$_.testName -clike 'Cadoryx.Tests.FiniteFromUntilOverlap91NativeTests.*'}).Count -ne 8){throw 'Missing partial-overlap add/cut cases'}
  $taskObservations=@(Get-Content -LiteralPath $env:CADORYX_READER90_OBSERVATIONS|ForEach-Object {$_|ConvertFrom-Json})
  if($taskObservations.Count -ne 46 -or @($taskObservations|Where-Object {$_.observed -ne 62}).Count -ne 0){throw 'Every native case must observe all exact62 modules'}
 }
}finally{
 $env:CADORYX_READER90_OBSERVATIONS=$taskPreviousObservation
 Pop-Location
}
