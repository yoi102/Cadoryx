param([Parameter(Mandatory)][int]$ProviderCoordinatorPid,[Parameter(Mandatory)][int]$CandidateIteration)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$taskStage=Join-Path $taskRoot 'artifacts/d8-local90-domain-probe1'
$taskCandidate=Join-Path $taskRoot ('artifacts/af-final87-'+$CandidateIteration)
$taskExisting=Get-CimInstance Win32_Process -Filter ('ProcessId='+$ProviderCoordinatorPid)
if(!$taskExisting -or $taskExisting.CommandLine -notmatch 'FinalCadAcceptance.after-full.ps1' -or $taskExisting.CommandLine -notmatch ('-CandidateIteration\s+'+$CandidateIteration+'(?:\s|$)')){throw 'Exact existing model coordinator required; do not restart it'}
$taskStarted=Join-Path $taskStage 'started.json'
if(Test-Path $taskStarted){throw 'Preserve prior domain diagnostic'}
@{startedUtc=[DateTimeOffset]::UtcNow.ToString('o');pid=$PID;waitingExistingProviderPid=$ProviderCoordinatorPid;providerCreationDate=$taskExisting.CreationDate;candidate=$CandidateIteration;nativeStarted=$false;AFComplete=$false}|ConvertTo-Json -Depth 4|Set-Content $taskStarted
while($true){
 $taskObserved=Get-CimInstance Win32_Process -Filter ('ProcessId='+$ProviderCoordinatorPid)
 if(!$taskObserved -or $taskObserved.CreationDate -ne $taskExisting.CreationDate){break}
 Start-Sleep -Milliseconds 1000
}
$taskTerminal=Get-Content (Join-Path $taskCandidate 'after-full-exit.json') -Raw|ConvertFrom-Json
if(!$taskTerminal.modelsTerminal){throw 'Both model attempts must have actual terminal outcomes before the domain diagnostic'}
$taskPython='C:/Users/yoiri/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe'
foreach($taskAudit in @('audit-full.py','audit-provider.py')){
 & $taskPython (Join-Path $taskRoot ('tools/FinalCadAcceptance/'+$taskAudit)) $CandidateIteration
 if($LASTEXITCODE -ne 0){throw 'Current full/model evidence incomplete; domain native work not started'}
}
. (Join-Path $taskRoot 'tools/CurrentCadCandidate/require-current-return.ps1')
Assert-CurrentSdkNativeReturn -TaskRoot $taskRoot
. (Join-Path $taskRoot 'artifacts/assert-cad-native-consumers-idle-2.ps1')
$null=Assert-CadNativeConsumersIdle
. (Join-Path $taskRoot 'tools/FinalCadAcceptance/resolve-stable-dotnet.ps1')
$taskCompiler=Resolve-FinalStableDotnet -TaskRoot $taskRoot
$env:MSBUILDDISABLENODEREUSE='1'
$taskWork=Join-Path $taskStage 'workspace'
function Invoke-DomainStep([string]$Name,[string[]]$Arguments){
 $taskLog=Join-Path $taskStage ($Name+'.log')
 if(Test-Path $taskLog){throw 'Preserve prior domain step'}
 & $taskCompiler.path @Arguments *> $taskLog
 $taskCode=$LASTEXITCODE
 @{exitCode=$taskCode;arguments=$Arguments;logSHA256=(Get-FileHash $taskLog).Hash}|ConvertTo-Json -Depth 5|Set-Content (Join-Path $taskStage ($Name+'-exit.json'))
 if($taskCode -ne 0){throw ('Domain diagnostic '+$Name+' failed; preserve original outcome')}
}
Push-Location $taskWork
try{
 $taskCache='-p:RestorePackagesPath='+(Join-Path $taskStage 'packages')
 Invoke-DomainStep 'restore' @('restore','SurfaceCoefficientProbe.csproj','--configfile','NuGet.Config',$taskCache,'-v:minimal')
 Invoke-DomainStep 'restore-locked' @('restore','SurfaceCoefficientProbe.csproj','--locked-mode','--configfile','NuGet.Config',$taskCache,'-v:minimal')
 foreach($taskConfig in @('Release','Debug')){
  $taskLabel=$taskConfig.ToLower()
  Invoke-DomainStep ('build-'+$taskLabel) @('build','SurfaceCoefficientProbe.csproj','-c',$taskConfig,'--no-restore','--disable-build-servers','-p:UseSharedCompilation=false',$taskCache,'-v:minimal')
  $taskResult=Join-Path $taskStage ('result-'+$taskLabel+'.json')
  if(Test-Path $taskResult){throw 'Preserve actual domain diagnostic'}
  Invoke-DomainStep ('runtime-'+$taskLabel) @((Join-Path $taskWork ('bin/'+$taskConfig+'/net10.0/win-x64/SurfaceCoefficientProbe.dll')),$taskResult)
 }
 @{completedUtc=[DateTimeOffset]::UtcNow.ToString('o');diagnosticProcessCompleted=$true;caseFailuresMustStillBeAudited=$true;applicationAccepted=$false;AFComplete=$false}|ConvertTo-Json|Set-Content (Join-Path $taskStage 'terminal.json')
}finally{Pop-Location}
