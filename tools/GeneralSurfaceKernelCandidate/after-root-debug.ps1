[CmdletBinding()]
param([Parameter(Mandatory)][int]$PreviousCoordinatorId)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$taskStage=Join-Path $taskRoot 'artifacts/d8-root-next-candidate1'
if(Test-Path $taskStage){throw 'Preserve previous next-candidate attempt'}
$taskPrevious=Get-Process -Id $PreviousCoordinatorId -ErrorAction Stop
$taskIdentity=Get-CimInstance Win32_Process -Filter ('ProcessId='+$PreviousCoordinatorId)
if($taskIdentity.CommandLine -notlike '*after-root-release.ps1*'){throw 'Unexpected coordinator'}
$null=New-Item -ItemType Directory -Path $taskStage
@{previousPid=$taskPrevious.Id;previousStarted=$taskPrevious.StartTime.ToUniversalTime().ToString('o');
 expectedTotal=7238;AFComplete=$false}|ConvertTo-Json|Set-Content (Join-Path $taskStage 'start.json')
while(!$taskPrevious.WaitForExit(1000)){}
$taskVerified=Get-Content (Join-Path $taskRoot 'artifacts/d8-root-combined-debug1/verification.json') -Raw|ConvertFrom-Json
if($taskVerified.state -cne 'CURRENT_ROOT_SELECTED_REGRESSION_PASSED' -or $taskVerified.passed -ne 267){throw 'Actual current Debug267 audit required'}
$taskSources=Get-Content (Join-Path $taskRoot 'artifacts/d8-root-combined-debug1/start.json') -Raw|ConvertFrom-Json
foreach($taskSource in $taskSources.sources){if((Get-FileHash -LiteralPath (Join-Path $taskRoot $taskSource.path)).Hash -cne $taskSource.sha256){throw 'Root source changed after Debug preparation'}}
. (Join-Path $taskRoot 'tools/FinalCadAcceptance/resolve-stable-dotnet.ps1')
$taskCompiler=Resolve-FinalStableDotnet -TaskRoot $taskRoot
foreach($taskConfig in @('Release','Debug')){
 $taskLog=Join-Path $taskStage ('discovery-'+$taskConfig.ToLower()+'.log')
 & $taskCompiler.path vstest (Join-Path $taskRoot ('Cadoryx.Tests/bin/'+$taskConfig+'/net10.0/Cadoryx.Tests.dll')) /ListTests *> $taskLog
 if($LASTEXITCODE -ne 0){throw 'Root discovery failed'}
}
$taskPython='C:/Users/yoiri/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe'
& $taskPython (Join-Path $PSScriptRoot 'prepare-discovery.py')
if($LASTEXITCODE -ne 0){throw 'Exact discovery delta failed'}
& $taskPython (Join-Path $taskRoot 'tools/FinalCadAcceptance/prepare.py') 12 --additional-discovery (Join-Path $taskStage 'additional-discovery.json') --sdk-reception (Join-Path $taskRoot 'artifacts/af-final87-11/sdk-reception.json')
if($LASTEXITCODE -ne 0){throw 'Current source preparation failed'}
@{state='CURRENT_ROOT_BOTH_DISCOVERIES_AND_CANDIDATE12_SOURCE_PREPARED_NOT_BUILT';
 compiler=$taskCompiler;AFComplete=$false}|ConvertTo-Json -Depth 5|Set-Content (Join-Path $taskStage 'exit.json')
