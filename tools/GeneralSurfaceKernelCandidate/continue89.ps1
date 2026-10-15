param([Parameter(Mandatory)][int]$RootCoordinatorId)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$taskIdentity=Get-CimInstance Win32_Process -Filter ('ProcessId='+$RootCoordinatorId)
if($taskIdentity.CommandLine -notlike '*verify-root89.ps1 -Attempt 2*'){throw 'Require exact current root89 coordinator'}
$taskPrevious=Get-Process -Id $RootCoordinatorId -ErrorAction Stop
$taskStage=Join-Path $taskRoot 'artifacts/d8-next89-coordinator1'
if(Test-Path $taskStage){throw 'Preserve previous coordinator'}
$null=New-Item -ItemType Directory -Path $taskStage
@{previousPid=$RootCoordinatorId;previousStarted=$taskPrevious.StartTime.ToUniversalTime().ToString('o');AFComplete=$false}|ConvertTo-Json|Set-Content (Join-Path $taskStage 'start.json')
while(!$taskPrevious.WaitForExit(1000)){}
$taskPython='C:/Users/yoiri/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe'
function Invoke-Next89([string]$Name,[scriptblock]$Action){
 & $Action *> (Join-Path $taskStage ($Name+'.log'))
 if($LASTEXITCODE -ne 0){throw ('Next89 failed: '+$Name)}
}
Invoke-Next89 'prepare' {& pwsh -NoProfile -File (Join-Path $PSScriptRoot 'prepare-next89.ps1') -RootAttempt 2 -Candidate 13}
Invoke-Next89 'build' {& pwsh -NoProfile -File (Join-Path $taskRoot 'tools/FinalCadAcceptance/build.ps1') -CandidateIteration 13}
Invoke-Next89 'freeze' {& $taskPython (Join-Path $taskRoot 'tools/FinalCadAcceptance/freeze.py') 13}
. (Join-Path $taskRoot 'tools/FinalCadAcceptance/resolve-stable-dotnet.ps1')
$taskCompiler=Resolve-FinalStableDotnet -TaskRoot $taskRoot
Invoke-Next89 'shutdown-build-servers' {& $taskCompiler.path build-server shutdown}
Invoke-Next89 'focused' {& pwsh -NoProfile -File (Join-Path $taskRoot 'tools/FinalCadAcceptance/run-full.ps1') -CandidateIteration 13 -Focused}
Invoke-Next89 'focused-audit' {& $taskPython (Join-Path $taskRoot 'tools/FinalCadAcceptance/audit-focused.py') 13}
Invoke-Next89 'full' {& pwsh -NoProfile -File (Join-Path $taskRoot 'tools/FinalCadAcceptance/run-full.ps1') -CandidateIteration 13}
Invoke-Next89 'full-audit' {& $taskPython (Join-Path $taskRoot 'tools/FinalCadAcceptance/audit-full.py') 13}
@{state='LOCAL89_CANDIDATE13_COMPLETE_REGRESSION_AUDITED_MODEL_WINDOW_AF_STILL_PENDING';AFComplete=$false}|ConvertTo-Json|Set-Content (Join-Path $taskStage 'exit.json')
