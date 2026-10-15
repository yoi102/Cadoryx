[CmdletBinding()]
param([Parameter(Mandatory)][ValidateRange(1,100)][int]$CandidateIteration)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$taskStage=Join-Path $taskRoot ('artifacts/af-final87-'+$CandidateIteration)
$taskStart=Join-Path $taskStage 'provider-pair-resume1-start.json'
$taskExit=Join-Path $taskStage 'after-full-exit.json'
if((Test-Path $taskStart)-or(Test-Path $taskExit)){throw 'Preserve actual provider pair or previous resume'}
foreach($taskScenario in @('drawing','workspace')){
    $taskOutput=Join-Path $taskStage ('provider-'+$taskScenario+'-1')
    if((Test-Path $taskOutput)-or(Test-Path ($taskOutput+'-start.json'))-or(Test-Path ($taskOutput+'-exit.json'))){
        throw 'An actual provider attempt already exists; inspect its receipt instead of restarting'
    }
}
. (Join-Path $taskRoot 'artifacts/assert-cad-native-consumers-idle-2.ps1')
$taskIdle=@(Assert-CadNativeConsumersIdle)
@{startedUtc=[DateTimeOffset]::UtcNow.ToString('o');pid=$PID;candidateIteration=$CandidateIteration;
    previousQueueStart=@{path=(Join-Path $taskStage 'after-full-start.json');sha256=(Get-FileHash (Join-Path $taskStage 'after-full-start.json')).Hash};
    previousQueueStoppedBeforeProviderStart=$true;originalProviderIterations=1;originalSettingsChanged=$false;
    unrelatedPreserved=$taskIdle;desktopInputStarted=$false;AFComplete=$false}|ConvertTo-Json -Depth 5|Set-Content $taskStart
$taskRows=@()
foreach($taskScenario in @('drawing','workspace')){
    & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'run-provider.ps1') -Scenario $taskScenario -Iteration 1 -CandidateIteration $CandidateIteration
    $taskCode=$LASTEXITCODE
    $taskTerminal=Join-Path $taskStage ('provider-'+$taskScenario+'-1-exit.json')
    if(!(Test-Path $taskTerminal)){throw 'Provider has no actual terminal receipt; preserve original outcome'}
    $taskRows+=@{scenario=$taskScenario;exitCode=$taskCode;terminal=$taskTerminal;sha256=(Get-FileHash $taskTerminal).Hash}
}
@{scenarios=$taskRows;modelsTerminal=$true;recoveryRuntimeStarted=$false;desktopInputStarted=$false;
    performanceStarted=$false;resumedAfterPrestartRefusal=$true;resumeStartSHA256=(Get-FileHash $taskStart).Hash;
    AFComplete=$false}|ConvertTo-Json -Depth 5|Set-Content $taskExit
