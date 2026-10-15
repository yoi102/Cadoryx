param([Parameter(Mandatory)][int]$ProviderCoordinatorPid,[ValidateRange(1,100)][int]$CandidateIteration=13)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$taskStage=Join-Path $taskRoot ('artifacts/af-final87-'+$CandidateIteration)
$taskOriginal=Get-CimInstance Win32_Process -Filter ('ProcessId='+$ProviderCoordinatorPid)
if(!$taskOriginal -or $taskOriginal.CommandLine -notmatch 'FinalCadAcceptance.after-full.ps1' -or
 $taskOriginal.CommandLine -notmatch ('-CandidateIteration\s+'+$CandidateIteration+'(?:\s|$)')){throw 'Require exact existing provider coordinator'}
$taskStart=Join-Path $taskStage 'after-model-material-build-start.json'
$taskEnd=Join-Path $taskStage 'after-model-material-build-exit.json'
if((Test-Path $taskStart)-or(Test-Path $taskEnd)){throw 'Preserve original material build continuation'}
$taskEntry=@{startedUtc=[DateTimeOffset]::UtcNow.ToString('o');pid=$PID;providerCoordinatorPid=$ProviderCoordinatorPid;
 providerCreationDate=$taskOriginal.CreationDate;state='WAITING_EXISTING_MODELS';nativeRuntimeStarted=$false;desktopInputStarted=$false;AFComplete=$false}
$taskEntry|ConvertTo-Json -Depth 5|Set-Content $taskStart
$taskPython='C:/Users/yoiri/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe'
try{
 while($true){
  $taskObserved=Get-CimInstance Win32_Process -Filter ('ProcessId='+$ProviderCoordinatorPid)
  if(!$taskObserved -or $taskObserved.CreationDate -ne $taskOriginal.CreationDate){break}
  Start-Sleep -Milliseconds 1000
 }
 foreach($taskAudit in @('audit-full.py','audit-hosts.py','audit-provider.py')){
  & $taskPython (Join-Path $PSScriptRoot $taskAudit) $CandidateIteration
  if($LASTEXITCODE -ne 0){throw ('Original terminal audit required: '+$taskAudit)}
 }
 $taskProvider=Get-Content (Join-Path $taskRoot ('capability-evidence/diagnostics/af-final87/candidate'+$CandidateIteration+'-provider-verification.json')) -Raw|ConvertFrom-Json
 $taskEntry.providerAllPassed=$taskProvider.allPassed
 & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'build-material.ps1') -CandidateIteration $CandidateIteration
 if($LASTEXITCODE -ne 0){throw 'Material build failed; preserve source and logs'}
 & $taskPython (Join-Path $PSScriptRoot 'audit-material-build.py') $CandidateIteration
 if($LASTEXITCODE -ne 0){throw 'Material payload/source audit failed'}
 & $taskPython (Join-Path $PSScriptRoot 'prepare-recovery-auditors.py') $CandidateIteration
 if($LASTEXITCODE -ne 0){throw 'Original recovery source/assertion preparation failed'}
 $taskEntry.state='MATERIAL_BUILD_AND_RECOVERY_SOURCE_PREPARED_RUNTIME_NOT_STARTED'
}catch{$taskEntry.state='FAIL';$taskEntry.error=$_.Exception.Message;throw}
finally{$taskEntry.completedUtc=[DateTimeOffset]::UtcNow.ToString('o');$taskEntry|ConvertTo-Json -Depth 6|Set-Content $taskEnd}
