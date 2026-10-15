param([ValidateRange(1,100)][int]$RootAttempt=2,[ValidateRange(1,100)][int]$Candidate=13)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$taskPython='C:/Users/yoiri/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe'
& $taskPython (Join-Path $PSScriptRoot 'audit-root89.py') $RootAttempt
if($LASTEXITCODE -ne 0){throw 'Root exact321 and two discoveries required'}
$taskStage=Join-Path $taskRoot ('artifacts/d8-root89-verification'+$RootAttempt)
$taskProjects=(Get-Content (Join-Path $taskRoot 'artifacts/af-final87-12/preparation.json') -Raw|ConvertFrom-Json).projects
if($taskProjects.Count -ne 54){throw 'Preserve all54 projects'}
$taskSolution=Join-Path $taskStage 'RootAllProjects.slnx'
if(Test-Path $taskSolution){throw 'Preserve original all-project restore'}
$taskXml='<Solution>'+[Environment]::NewLine
foreach($taskProject in $taskProjects){$taskXml+=' <Project Path="'+[Security.SecurityElement]::Escape((Join-Path $taskRoot $taskProject))+'" />'+[Environment]::NewLine}
$taskXml+='</Solution>'
$taskXml|Set-Content $taskSolution
. (Join-Path $taskRoot 'tools/FinalCadAcceptance/resolve-stable-dotnet.ps1')
$taskCompiler=Resolve-FinalStableDotnet -TaskRoot $taskRoot
foreach($taskMode in @('update','locked')){
 $taskArgs=@('restore',$taskSolution,'--configfile',(Join-Path $taskRoot 'NuGet.Config'),'-v:minimal')
 if($taskMode -eq 'update'){$taskArgs+='--force-evaluate'}else{$taskArgs+='--locked-mode'}
 & $taskCompiler.path @taskArgs *> (Join-Path $taskStage ('restore-all-'+$taskMode+'.log'))
 @{exitCode=$LASTEXITCODE;arguments=$taskArgs}|ConvertTo-Json|Set-Content (Join-Path $taskStage ('restore-all-'+$taskMode+'-exit.json'))
 if($LASTEXITCODE -ne 0){throw 'All54 restore failed; preserve evidence'}
}
& $taskCompiler.path build-server shutdown *> (Join-Path $taskStage 'build-server-shutdown.log')
if($LASTEXITCODE -ne 0){throw 'Own build servers must shut down before next isolated runtime'}
& $taskPython (Join-Path $taskRoot 'tools/FinalCadAcceptance/prepare.py') $Candidate --sdk-upgrade --additional-discovery (Join-Path $taskStage 'additional-discovery.json') --sdk-reception (Join-Path $taskRoot 'artifacts/d8-sdk89-reception1/sdk-reception.json')
if($LASTEXITCODE -ne 0){throw 'Next exact local89 candidate preparation failed'}
Write-Output 'Local89 candidate source prepared; full build/runtime NOT RUN.'
