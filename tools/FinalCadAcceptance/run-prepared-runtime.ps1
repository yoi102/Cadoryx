param([Parameter(Mandatory)][int]$PreparationPid,[ValidateRange(1,100)][int]$CandidateIteration=13)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$taskStage=Join-Path $taskRoot ('artifacts/af-final87-'+$CandidateIteration)
$taskOriginal=Get-CimInstance Win32_Process -Filter ('ProcessId='+$PreparationPid)
if(!$taskOriginal -or $taskOriginal.CommandLine -notmatch 'prepare-material-after-models.ps1' -or
 $taskOriginal.CommandLine -notmatch ('-CandidateIteration\s+'+$CandidateIteration+'(?:\s|$)')){throw 'Exact existing preparation required'}
$taskStart=Join-Path $taskStage 'prepared-runtime-start.json'
$taskEnd=Join-Path $taskStage 'prepared-runtime-exit.json'
if((Test-Path $taskStart)-or(Test-Path $taskEnd)){throw 'Preserve existing runtime continuation'}
$taskEntry=@{startedUtc=[DateTimeOffset]::UtcNow.ToString('o');pid=$PID;preparationPid=$PreparationPid;
 preparationCreationDate=$taskOriginal.CreationDate;state='WAITING_EXISTING_PREPARATION';desktopInputStarted=$false;AFComplete=$false;stages=@()}
$taskEntry|ConvertTo-Json -Depth 6|Set-Content $taskStart
$taskPython='C:/Users/yoiri/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe'
try{
 while($true){
  $taskObserved=Get-CimInstance Win32_Process -Filter ('ProcessId='+$PreparationPid)
  if(!$taskObserved -or $taskObserved.CreationDate -ne $taskOriginal.CreationDate){break}
  Start-Sleep -Milliseconds 1000
 }
 $taskPrepared=Get-Content (Join-Path $taskStage 'after-model-material-build-exit.json') -Raw|ConvertFrom-Json
 if($taskPrepared.state -cne 'MATERIAL_BUILD_AND_RECOVERY_SOURCE_PREPARED_RUNTIME_NOT_STARTED'){throw 'Preparation did not qualify; preserve failure'}
 foreach($taskAudit in @('audit-full.py','audit-hosts.py','audit-provider.py','audit-material-build.py')){
  & $taskPython (Join-Path $PSScriptRoot $taskAudit) $CandidateIteration
  if($LASTEXITCODE -ne 0){throw ('Terminal provenance audit failed: '+$taskAudit)}
 }
 foreach($taskLabel in @('recovery24','main-status36')){
  & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'run-recovery.ps1') -Label $taskLabel -CandidateIteration $CandidateIteration
  if($LASTEXITCODE -ne 0){throw ('Original recovery failed: '+$taskLabel)}
  & $taskPython (Join-Path $PSScriptRoot 'audit-recovery.py') $CandidateIteration $taskLabel
  if($LASTEXITCODE -ne 0){throw ('Recovery audit failed: '+$taskLabel)}
  $taskEntry.stages+=@{label=$taskLabel;runtimeAudited=$true;directImageReview='PENDING'}
 }
 & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'run-material82.ps1') -CandidateIteration $CandidateIteration
 if($LASTEXITCODE -ne 0){throw 'Original material82 runtime failed'}
 & $taskPython (Join-Path $PSScriptRoot 'audit-material82.py') $CandidateIteration
 if($LASTEXITCODE -ne 0){throw 'Original material82 audit failed'}
 $taskEntry.stages+=@{label='material82';runtimeAudited=$true;directImageReview='PENDING'}
 $taskEntry.state='RUNTIME_AUDITED_IMAGE_AND_PRODUCTION_UI_REVIEW_PENDING'
}catch{$taskEntry.state='FAIL';$taskEntry.error=$_.Exception.Message;throw}
finally{$taskEntry.completedUtc=[DateTimeOffset]::UtcNow.ToString('o');$taskEntry|ConvertTo-Json -Depth 7|Set-Content $taskEnd}
