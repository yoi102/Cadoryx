#requires -Version 7.4
[CmdletBinding()]
param([ValidateSet('Plan','Run')][string]$Mode='Plan',
 [Parameter(Mandatory)][string]$ParentRunId,[Parameter(Mandatory)][string]$ProviderRunId,
 [Parameter(Mandatory)][string]$RunId,[string]$SdkReturnPath,[string]$SdkReturnSha256)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$Runs=2;$Cycles=20;$taskPerformanceLabel='open';$taskRunnerPath=$PSCommandPath
. (Join-Path $PSScriptRoot 'assert-direct-performance-ready.ps1')
if($Mode -ceq 'Plan'){return}
$taskOutput=Join-Path $taskDraft 'performance-open-1'
if(Test-Path -LiteralPath $taskOutput){throw 'Preserve earlier production open attempts'}
$null=New-Item -ItemType Directory -Path $taskOutput
$taskReports=[Collections.Generic.List[object]]::new()
for($taskRun=1;$taskRun -le 2;$taskRun++){
 foreach($taskFile in $taskFreeze.payload){if((Get-FileHash -LiteralPath (Join-Path $taskFreeze.candidate $taskFile.path)).Hash -cne $taskFile.sha256){throw 'Frozen application payload changed'}}
 $taskRunOutput=Join-Path $taskOutput ('run-'+$taskRun)
 $null=New-Item -ItemType Directory -Path $taskRunOutput
 $taskInfo=[Diagnostics.ProcessStartInfo]::new((Join-Path $taskFreeze.candidate 'Cadoryx.wpf.exe'))
 $taskInfo.WorkingDirectory=$taskFreeze.candidate;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.WindowStyle='Hidden'
 $taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
 foreach($taskArg in @('--m14-open-benchmark',$taskInput,$taskRunOutput)){$taskInfo.ArgumentList.Add($taskArg)}
 $taskOut=[IO.File]::Open((Join-Path $taskRunOutput 'stdout.log'),[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
 $taskErr=[IO.File]::Open((Join-Path $taskRunOutput 'stderr.log'),[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
 $taskProcess=$null;$taskCopy=$null;$taskCopyErr=$null;$taskBinding=Join-Path $taskRunOutput 'loaded-native.json'
 try{
  $taskProcess=[Diagnostics.Process]::Start($taskInfo)
  @{pid=$taskProcess.Id;coordinatorPid=$PID;startedUtc=[DateTime]::UtcNow.ToString('o');arguments=@($taskInfo.ArgumentList);
   performanceStartSha256=(Get-FileHash -LiteralPath (Join-Path $taskDraft 'performance-start.json')).Hash}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $taskRunOutput 'process-start.json')
  $taskCopy=$taskProcess.StandardOutput.BaseStream.CopyToAsync($taskOut);$taskCopyErr=$taskProcess.StandardError.BaseStream.CopyToAsync($taskErr)
  Write-Output ('Production open '+$taskRun+' PID='+$taskProcess.Id+'; original900s,4964/1185,full788x411 PNG hash; no desktop input')
  $taskDeadline=[DateTime]::UtcNow.AddSeconds(900)
  while(!$taskProcess.WaitForExit(250)){
   if([DateTime]::UtcNow -gt $taskDeadline){throw 'Production open exceeded original900-second deadline'}
   if(!(Test-Path -LiteralPath $taskBinding)){
    $taskLive=Get-Process -Id $taskProcess.Id -ErrorAction Stop
    $taskModules=@($taskLive.Modules|Where-Object {$taskFreeze.native.name -icontains $_.ModuleName})
    if($taskModules.Count -eq 62){
     $taskRows=@(foreach($taskModule in $taskModules){
      $taskExpected=@($taskFreeze.native|Where-Object name -CEQ $taskModule.ModuleName)
      $taskDigest=(Get-FileHash -LiteralPath $taskModule.FileName).Hash
      if($taskExpected.Count -ne 1 -or $taskDigest -cne $taskExpected[0].sha256 -or [IO.Path]::GetDirectoryName($taskModule.FileName) -ine (Join-Path $taskFreeze.candidate 'occt')){throw 'Production open actual native payload mismatch'}
      @{name=$taskModule.ModuleName;path=$taskModule.FileName;sha256=$taskDigest}
     })
     @{pid=$taskProcess.Id;files=$taskRows}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath $taskBinding
    }
   }
  }
  if($taskProcess.ExitCode -ne 0 -or !(Get-Content -LiteralPath (Join-Path $taskRunOutput 'result.txt') -Raw).StartsWith('PASS:')){throw 'Actual production open failed'}
  if(!(Test-Path -LiteralPath $taskBinding)){throw 'Actual parent native62 observation missing'}
  $taskReport=Get-Content -LiteralPath (Join-Path $taskRunOutput 'report.json') -Raw|ConvertFrom-Json
  if($taskReport.sourceSha256.ToUpperInvariant() -cne $taskHash -or $taskReport.sourceBytes -ne 88258425 -or
     $taskReport.visibleInstances -ne 4964 -or $taskReport.scene.VisibleInstances -ne 4964 -or
     $taskReport.bodies -ne 1185 -or $taskReport.nativeGeometry -ne 1185 -or $taskReport.nativeSources -ne 1185 -or $taskReport.xdeContexts -ne 1){throw 'Production open scene/model identity differs'}
  # Compare the actual newly rendered complete PNG with the retained original
  # digest. This does not claim the deleted reference bytes were recovered.
  $taskPng=Join-Path $taskRunOutput 'full-scene.png';$taskBytes=[IO.File]::ReadAllBytes($taskPng)
  if($taskBytes.Length -lt 24 -or [Convert]::ToHexString($taskBytes[0..7]) -cne '89504E470D0A1A0A' -or
     [Convert]::ToHexString($taskBytes[16..23]) -cne '000003140000019B' -or
     (Get-FileHash -LiteralPath $taskPng).Hash -cne '2E8022953A2D1D2118E6FBC4DDC8A964D7EEC1ACA8CA6B2AF055131595E63852'){throw 'Complete production PNG differs from original788x411 exact image hash'}
  foreach($taskTime in @($taskReport.firstVisibleFromClickMs,$taskReport.fullSceneFromClickMs,$taskReport.scene.CompleteMs,$taskReport.import.Worker.KernelImportMs)){
   if($null -eq $taskTime -or ![double]::IsFinite([double]$taskTime) -or $taskTime -lt 0){throw 'Invalid actual pipeline timing'}
  }
  if($taskReport.firstVisibleFromClickMs -gt $taskReport.fullSceneFromClickMs){throw 'First-visible timing exceeds complete scene'}
  $taskReports.Add(@{run=$taskRun;pid=$taskProcess.Id;report=(Join-Path $taskRunOutput 'report.json');screenshotSha256=(Get-FileHash -LiteralPath $taskPng).Hash;
   firstVisibleFromClickMs=$taskReport.firstVisibleFromClickMs;fullSceneFromClickMs=$taskReport.fullSceneFromClickMs})
 }finally{
  if($taskProcess -and !$taskProcess.HasExited){$taskProcess.Kill($true);$taskProcess.WaitForExit()}
  if($taskCopy){$null=$taskCopy.GetAwaiter().GetResult()};if($taskCopyErr){$null=$taskCopyErr.GetAwaiter().GetResult()}
  $taskOut.Dispose();$taskErr.Dispose()
  if($taskProcess){
   @{pid=$taskProcess.Id;exitCode=$taskProcess.ExitCode;finishedUtc=[DateTime]::UtcNow.ToString('o');
    stdoutSha256=(Get-FileHash -LiteralPath (Join-Path $taskRunOutput 'stdout.log')).Hash;stderrSha256=(Get-FileHash -LiteralPath (Join-Path $taskRunOutput 'stderr.log')).Hash}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $taskRunOutput 'process-exit.json')
   $taskProcess.Dispose()
  }
 }
}
@{state='NEW_MAINTAINED_DRIVER_ORIGINAL_PRODUCTION_OPEN_CONDITIONS_PASS';runs=$taskReports.ToArray();
 originalVerifierBytesRecovered=$false;originalExpectedPngBytesRecovered=$false;wholeImageOriginalDigestMatched=$true;
 desktopInputStarted=$false;physicalDisplayLatency='NOT MEASURED';AFComplete=$false}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $taskOutput 'summary.json')
