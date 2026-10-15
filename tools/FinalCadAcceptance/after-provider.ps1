[CmdletBinding()]
param([Parameter(Mandatory)][int]$ProviderCoordinatorPid,
      [Parameter(Mandatory)][ValidateRange(1,100)][int]$CandidateIteration)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$taskStage=Join-Path $taskRoot ('artifacts/af-final87-'+$CandidateIteration)
$taskPython='C:/Users/yoiri/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe'
$taskProcess=Get-CimInstance Win32_Process -Filter ('ProcessId='+$ProviderCoordinatorPid)
if(!$taskProcess -or $taskProcess.CommandLine -notmatch 'FinalCadAcceptance.after-full.ps1' -or
   $taskProcess.CommandLine -notmatch ('-CandidateIteration\s+'+$CandidateIteration+'(?:\s|$)')){
    throw 'Exact existing provider coordinator required; do not restart prior jobs'
}
$taskStart=Join-Path $taskStage 'after-provider-start.json'
$taskEnd=Join-Path $taskStage 'after-provider-exit.json'
if((Test-Path $taskStart)-or(Test-Path $taskEnd)){throw 'Preserve original continuation'}
$taskEntry=@{startedUtc=[DateTimeOffset]::UtcNow.ToString('o');pid=$PID;
    providerCoordinatorPid=$ProviderCoordinatorPid;providerCreationDate=$taskProcess.CreationDate;
    candidateIteration=$CandidateIteration;state='WAITING_EXISTING_PROVIDER';
    desktopInputStarted=$false;AFComplete=$false;stages=@()}
$taskEntry|ConvertTo-Json -Depth 6|Set-Content $taskStart
try {
    while($true){
        $taskObserved=Get-CimInstance Win32_Process -Filter ('ProcessId='+$ProviderCoordinatorPid)
        if(!$taskObserved -or $taskObserved.CreationDate -ne $taskProcess.CreationDate){break}
        Start-Sleep -Milliseconds 1000
    }
    foreach($taskAudit in @('audit-full.py','audit-hosts.py','audit-provider.py')){
        & $taskPython (Join-Path $PSScriptRoot $taskAudit) $CandidateIteration
        if($LASTEXITCODE -ne 0){throw ('Current terminal audit failed: '+$taskAudit)}
    }
    # Provider success is reported separately from native recovery and material results.
    $taskProvider=Get-Content (Join-Path $taskRoot ('capability-evidence/diagnostics/af-final87/candidate'+$CandidateIteration+'-provider-verification.json')) -Raw|ConvertFrom-Json
    $taskEntry.providerAllPassed=$taskProvider.allPassed
    & $taskPython (Join-Path $PSScriptRoot 'prepare-recovery-auditors.py') $CandidateIteration
    if($LASTEXITCODE -ne 0){throw 'Original recovery assertion projection failed'}
    foreach($taskLabel in @('recovery24','main-status36')){
        & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'run-recovery.ps1') -Label $taskLabel -CandidateIteration $CandidateIteration
        if($LASTEXITCODE -ne 0){throw ('Current recovery runtime failed: '+$taskLabel)}
        & $taskPython (Join-Path $PSScriptRoot 'audit-recovery.py') $CandidateIteration $taskLabel
        if($LASTEXITCODE -ne 0){throw ('Current recovery audit failed: '+$taskLabel)}
        $taskEntry.stages+=@{label=$taskLabel;runtimeAudited=$true;directImageReview='PENDING'}
    }
    & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'run-material82.ps1') -CandidateIteration $CandidateIteration
    if($LASTEXITCODE -ne 0){throw 'Current original82 material runtime failed'}
    & $taskPython (Join-Path $PSScriptRoot 'audit-material82.py') $CandidateIteration
    if($LASTEXITCODE -ne 0){throw 'Current original82 material audit failed'}
    $taskEntry.stages+=@{label='material82';runtimeAudited=$true;directImageReview='PENDING'}
    & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'build-targetable-window.ps1') -CandidateIteration $CandidateIteration
    if($LASTEXITCODE -ne 0){throw 'Current D6 desktop host build failed'}
    $taskEntry.state='RUNTIME_AUDITED_DESKTOP_AND_IMAGE_REVIEW_PENDING'
} catch {
    $taskEntry.state='FAIL';$taskEntry.error=$_.Exception.Message
    throw
} finally {
    $taskEntry.completedUtc=[DateTimeOffset]::UtcNow.ToString('o')
    $taskEntry|ConvertTo-Json -Depth 6|Set-Content $taskEnd
}
