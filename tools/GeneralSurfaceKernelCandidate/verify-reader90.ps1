param([ValidateRange(1,20)][int]$Attempt=1)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. (Join-Path $taskRoot 'tools/CurrentCadCandidate/require-current-return.ps1')
Assert-CurrentSdkNativeReturn -TaskRoot $taskRoot
$taskStage=Join-Path $taskRoot ('artifacts/d8-reader90-qualification'+$Attempt)
$taskWork=Join-Path $taskStage 'workspace'
if(Test-Path (Join-Path $taskStage 'started.json')){throw 'Preserve prior reader qualification'}
. (Join-Path $taskRoot 'tools/FinalCadAcceptance/resolve-stable-dotnet.ps1')
$taskCompiler=Resolve-FinalStableDotnet -TaskRoot $taskRoot
@{startedUtc=[DateTimeOffset]::UtcNow.ToString('o');compiler=$taskCompiler;AFComplete=$false}|ConvertTo-Json -Depth 5|Set-Content (Join-Path $taskStage 'started.json')
function Invoke-ReaderStage([string]$Name,[string[]]$Arguments){
 $taskLog=Join-Path $taskStage ($Name+'.log')
 & $taskCompiler.path @Arguments *> $taskLog
 $taskCode=$LASTEXITCODE
 @{exitCode=$taskCode;arguments=$Arguments;logSha256=(Get-FileHash -LiteralPath $taskLog).Hash}|ConvertTo-Json -Depth 5|Set-Content (Join-Path $taskStage ($Name+'-exit.json'))
 Get-Content -LiteralPath $taskLog -Tail 4
 if($taskCode -ne 0){throw ('Reader90 '+$Name+' failed; preserve original evidence')}
}
Push-Location $taskWork
try{
 $taskCache='-p:RestorePackagesPath='+(Join-Path $taskStage 'packages')
 Invoke-ReaderStage 'restore' @('restore','Reader.Tests.csproj','--configfile','NuGet.Config',$taskCache,'-v:minimal')
 Invoke-ReaderStage 'restore-locked' @('restore','Reader.Tests.csproj','--locked-mode','--configfile','NuGet.Config',$taskCache,'-v:minimal')
 foreach($taskConfig in @('Release','Debug')){
  $taskLabel=$taskConfig.ToLower()
  Invoke-ReaderStage ('build-'+$taskLabel) @('build','Reader.Tests.csproj','-c',$taskConfig,'--no-restore','--disable-build-servers','-p:UseSharedCompilation=false',$taskCache,'-v:minimal')
  $env:CADORYX_READER90_OBSERVATIONS=Join-Path $taskStage ('actual-native-'+$taskLabel+'.jsonl')
  Invoke-ReaderStage ('runtime-'+$taskLabel) @('vstest',(Join-Path $taskWork ('bin/'+$taskConfig+'/net10.0/win-x64/Reader.Tests.dll')),'/Logger:trx;LogFileName=runtime.trx',('/ResultsDirectory:'+(Join-Path $taskStage $taskLabel)))
 }
}finally{Pop-Location}
