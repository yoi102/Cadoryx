param([ValidateRange(1,100)][int]$Attempt=1)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. (Join-Path $taskRoot 'tools/CurrentCadCandidate/require-current-return.ps1')
Assert-CurrentSdkNativeReturn -TaskRoot $taskRoot
. (Join-Path $taskRoot 'tools/FinalCadAcceptance/resolve-stable-dotnet.ps1')
$taskCompiler=Resolve-FinalStableDotnet -TaskRoot $taskRoot
$taskSdk=Get-Content (Join-Path $taskRoot 'artifacts/d8-sdk89-reception1/sdk-reception.json') -Raw|ConvertFrom-Json
$taskStage=Join-Path $taskRoot ('artifacts/d8-root89-verification'+$Attempt)
if(Test-Path $taskStage){throw 'Preserve original root89 verification'}
$null=New-Item -ItemType Directory -Path $taskStage
function Invoke-Root89([string]$Name,[string[]]$Arguments){
 $taskLog=Join-Path $taskStage ($Name+'.log')
 & $taskCompiler.path @Arguments *> $taskLog
 $taskCode=$LASTEXITCODE
 @{exitCode=$taskCode;arguments=$Arguments;compiler=$taskCompiler;AFComplete=$false}|ConvertTo-Json -Depth 6|Set-Content (Join-Path $taskStage ($Name+'-exit.json'))
 Get-Content $taskLog -Tail 4
 if($taskCode -ne 0){throw ('Root89 '+$Name+' failed; preserve evidence')}
}
Push-Location $taskRoot
try{
 Invoke-Root89 'restore-update' @('restore','Cadoryx.slnx','--force-evaluate','--configfile','NuGet.Config','-v:minimal')
 Invoke-Root89 'restore-locked' @('restore','Cadoryx.slnx','--locked-mode','--configfile','NuGet.Config','-v:minimal')
 foreach($taskConfig in @('Release','Debug')){
  $taskLabel=$taskConfig.ToLower()
  Invoke-Root89 ('build-'+$taskLabel) @('build','Cadoryx.slnx','-c',$taskConfig,'--no-restore','--disable-build-servers','-p:UseSharedCompilation=false','-m:1','-v:minimal')
  $taskText=Get-Content (Join-Path $taskStage ('build-'+$taskLabel+'.log')) -Raw
  if($taskText -cnotmatch '0 Warning\(s\)' -or $taskText -cnotmatch '0 Error\(s\)'){throw 'Require build0'}
  $taskPayload=Join-Path $taskRoot ('Cadoryx.Tests/bin/'+$taskConfig+'/net10.0')
  Invoke-Root89 ('discovery-'+$taskLabel) @('vstest',(Join-Path $taskPayload 'Cadoryx.Tests.dll'),'/ListTests')
  . (Join-Path $taskRoot 'artifacts/a5-native-binding-helper-1.ps1')
  $taskRun=Join-Path $taskStage $taskLabel
  $null=New-Item -ItemType Directory -Path $taskRun
  $taskInfo=[Diagnostics.ProcessStartInfo]::new($taskCompiler.path)
  $taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
  $taskFilter='FullyQualifiedName~Cadoryx.Tests.FiniteSurface|FullyQualifiedName~Cadoryx.Tests.GeneralFiniteSurfaceProductTests|FullyQualifiedName~Cadoryx.Tests.GeneralUntilAnalyticBoundaryTests|FullyQualifiedName~Cadoryx.Tests.AgentSuccessfulActionReceiptTests|FullyQualifiedName~Cadoryx.Tests.AgentEmptyResponseRecoveryTests'
  foreach($taskArg in @('vstest',(Join-Path $taskPayload 'Cadoryx.Tests.dll'),('/TestCaseFilter:'+$taskFilter),'/Logger:trx;LogFileName=runtime.trx',('/ResultsDirectory:'+$taskRun))){$taskInfo.ArgumentList.Add($taskArg)}
  $taskProcess=[Diagnostics.Process]::Start($taskInfo)
  $taskOut=$taskProcess.StandardOutput.ReadToEndAsync();$taskErr=$taskProcess.StandardError.ReadToEndAsync()
  try{
   while(!$taskProcess.WaitForExit(250)){
    if(!(Test-Path (Join-Path $taskRun 'loaded-native.json'))){
     foreach($taskHost in @(Get-Process testhost -ErrorAction SilentlyContinue)){
      if($taskHost.Path -ceq (Join-Path $taskPayload 'testhost.exe')){
       $null=Save-A5NativeBinding -ProcessId $taskHost.Id -NativeDirectory (Join-Path $taskPayload 'occt') -Expected $taskSdk.native62 -OutputPath (Join-Path $taskRun 'loaded-native.json')
      }
     }
    }
   }
   $taskOut.GetAwaiter().GetResult()|Set-Content (Join-Path $taskRun 'stdout.log')
   $taskErr.GetAwaiter().GetResult()|Set-Content (Join-Path $taskRun 'stderr.log')
   @{exitCode=$taskProcess.ExitCode;filter=$taskFilter;AFComplete=$false}|ConvertTo-Json|Set-Content (Join-Path $taskRun 'exit.json')
   if($taskProcess.ExitCode -ne 0){throw 'Root89 focused regression failed; preserve failure'}
  }finally{$taskProcess.Dispose()}
 }
}finally{Pop-Location}
