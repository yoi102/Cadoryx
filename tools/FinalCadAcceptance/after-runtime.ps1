[CmdletBinding()]
param([Parameter(Mandatory)][int]$RuntimeCoordinatorPid,
      [Parameter(Mandatory)][ValidateRange(1,100)][int]$CandidateIteration,
      [Parameter(Mandatory)][string]$ExchangePreparation)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$taskStage=Join-Path $taskRoot ('artifacts/af-final87-'+$CandidateIteration)
$taskPython='C:/Users/yoiri/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe'
$taskProcess=Get-CimInstance Win32_Process -Filter ('ProcessId='+$RuntimeCoordinatorPid)
if(!$taskProcess -or $taskProcess.CommandLine -notmatch 'FinalCadAcceptance.after-provider.ps1' -or
   $taskProcess.CommandLine -notmatch ('-CandidateIteration\s+'+$CandidateIteration+'(?:\s|$)')){
    throw 'Exact existing runtime coordinator required'
}
$taskPreparation=[IO.Path]::GetFullPath($ExchangePreparation)
$taskPreparationHash=(Get-FileHash -LiteralPath $taskPreparation).Hash
$taskStart=Join-Path $taskStage 'after-runtime-start.json'
$taskEnd=Join-Path $taskStage 'after-runtime-exit.json'
if((Test-Path $taskStart)-or(Test-Path $taskEnd)){throw 'Preserve original continuation'}
$taskEntry=@{startedUtc=[DateTimeOffset]::UtcNow.ToString('o');pid=$PID;
    runtimeCoordinatorPid=$RuntimeCoordinatorPid;runtimeCreationDate=$taskProcess.CreationDate;
    candidateIteration=$CandidateIteration;state='WAITING_EXISTING_RUNTIME';
    exchangePreparation=$taskPreparation;exchangePreparationSHA256=$taskPreparationHash;
    desktopInputStarted=$false;AFComplete=$false;stages=@()}
$taskEntry|ConvertTo-Json -Depth 6|Set-Content $taskStart
try {
    while($true){
        $taskObserved=Get-CimInstance Win32_Process -Filter ('ProcessId='+$RuntimeCoordinatorPid)
        if(!$taskObserved -or $taskObserved.CreationDate -ne $taskProcess.CreationDate){break}
        Start-Sleep -Milliseconds 1000
    }
    $taskPrevious=Get-Content (Join-Path $taskStage 'after-provider-exit.json') -Raw|ConvertFrom-Json
    if($taskPrevious.state -cne 'RUNTIME_AUDITED_DESKTOP_AND_IMAGE_REVIEW_PENDING'){
        throw 'Prior native continuation failed; inspect immutable receipts before retrying'
    }
    & $taskPython (Join-Path $PSScriptRoot 'require-followup-runtime.py') $CandidateIteration
    if($LASTEXITCODE -ne 0){throw 'Current application qualification incomplete'}
    foreach($taskRunner in @('run-direct.ps1','run-production-open.ps1')){
        & pwsh -NoProfile -File (Join-Path $PSScriptRoot $taskRunner) -CandidateIteration $CandidateIteration
        if($LASTEXITCODE -ne 0){throw ('Original performance runtime failed: '+$taskRunner)}
    }
    & $taskPython (Join-Path $PSScriptRoot 'audit-performance.py') $CandidateIteration
    if($LASTEXITCODE -ne 0){throw 'Original performance assertions failed'}
    $taskEntry.stages+=@{label='performance';runtimeAudited=$true;physicalDisplayProved=$false;directImageReview='PENDING'}
    if((Get-FileHash -LiteralPath $taskPreparation).Hash -cne $taskPreparationHash){throw 'Exchange preparation drift'}
    $taskFull=Join-Path $taskRoot ('capability-evidence/diagnostics/af-final87/candidate'+$CandidateIteration+'-full-verification.json')
    $taskProvider=Join-Path $taskRoot ('capability-evidence/diagnostics/af-final87/candidate'+$CandidateIteration+'-provider-verification.json')
    foreach($taskAction in @('Source','External','Returned')){
        & pwsh -NoProfile -File (Join-Path $taskRoot 'tools/ExchangeOccurrenceProbe/run.ps1') -Action $taskAction -Preparation $taskPreparation -FullVerification $taskFull -ProviderVerification $taskProvider
        if($LASTEXITCODE -ne 0){throw ('Actual external exchange failed: '+$taskAction)}
        $taskEntry.stages+=@{label=('exchange-'+$taskAction);runtimeCompleted=$true}
    }
    & $taskPython (Join-Path $taskRoot 'tools/ExchangeOccurrenceProbe/audit-external.py') $taskPreparation --output (Join-Path (Split-Path $taskPreparation -Parent) 'external-verification1.json')
    if($LASTEXITCODE -ne 0){throw 'External observation audit failed'}
    $taskEntry.state='PERFORMANCE_AND_EXTERNAL_OBSERVATIONS_AUDITED_DESKTOP_AND_LOSS_REVIEW_PENDING'
} catch {
    $taskEntry.state='FAIL';$taskEntry.error=$_.Exception.Message
    throw
} finally {
    $taskEntry.completedUtc=[DateTimeOffset]::UtcNow.ToString('o')
    $taskEntry|ConvertTo-Json -Depth 6|Set-Content $taskEnd
}
