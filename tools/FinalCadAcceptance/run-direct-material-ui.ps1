#requires -Version 7.4
[CmdletBinding()]
param(
 [Parameter(Mandatory)][ValidatePattern('^[a-z0-9][a-z0-9-]{0,79}$')][string]$RunId,
 [ValidateSet('Plan','Run')][string]$Mode='Plan',
 [string]$SdkReturnPath,[string]$SdkReturnSha256,
 [string]$Python='C:/Users/yoiri/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe'
)
$ErrorActionPreference='Stop';Set-StrictMode -Version Latest
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. (Join-Path $taskRoot 'tools/ArtifactRetention/ArtifactStorage.ps1')
Assert-CadoryxDirectWorkAllowed $taskRoot
$storage=Assert-CadoryxArtifactStorage $taskRoot -DirectPhysical
$evidence=Join-Path $taskRoot ('.local/evidence/'+$RunId)
$preparation=Join-Path $evidence 'material-ui-preparation.json'
$checked=& $Python -B (Join-Path $PSScriptRoot 'prepare_direct_material_ui.py') verify --run-id $RunId
if($LASTEXITCODE -ne 0){throw 'Original material runtime inputs or owned inputs changed'}
$prep=($checked|Out-String)|ConvertFrom-Json
if($Mode -ceq 'Plan'){
 @{runId=$RunId;parentRunId=$prep.parentRunId;originalAssertions=71;readinessSeconds=60;deadlineMinutes=30;
   requires='Actual full R/D, both model terminal outcomes, recovery24/main36, both original material82/346 audits, exact host/picker, fresh MaterialUI return, idle consumers';
   nativeStarted=$false;desktopInputStarted=$false;physicalDisplayAcceptance=$false;AFComplete=$false}|ConvertTo-Json -Depth 20
 return
}
$registry=Get-Content -LiteralPath (Join-Path $taskRoot ('.local/artifact-retention/runs/'+$RunId+'.json')) -Raw|ConvertFrom-Json
if($registry.state -cne 'Active'){throw 'Completed material evidence is read-only; register a fresh runtime'}
if(!$SdkReturnPath -or $SdkReturnSha256 -cnotmatch '^[0-9A-F]{64}$' -or
   (Get-FileHash -LiteralPath $SdkReturnPath).Hash -cne $SdkReturnSha256){throw 'Fresh exact MaterialUI SDK return required before launch'}
$lease=Get-Content -LiteralPath $SdkReturnPath -Raw|ConvertFrom-Json
$grantPath=Join-Path $taskRoot '.local/sdk-coordination/analytic-owner-direct-g-grant.json'
$grant=Get-Content -LiteralPath $grantPath -Raw|ConvertFrom-Json
if($lease.state -cne 'EXPLICIT_TEMPORARY_RETURN_TO_CADORYX_CURRENT_CANDIDATE' -or $lease.rootRunId -cne $RunId -or
   $lease.grantId -cne $grant.id -or $lease.originalGrantSha256 -cne (Get-FileHash -LiteralPath $grantPath).Hash -or
   'MaterialUI' -cnotin $lease.rootStages -or $lease.sdkWillStartBuildNativeDesktop -isnot [bool] -or $lease.sdkWillStartBuildNativeDesktop -or
   $lease.requireExplicitReturnBeforeSdkResume -isnot [bool] -or !$lease.requireExplicitReturnBeforeSdkResume){throw 'SDK return does not authorize this exact MaterialUI run'}
if(Test-Path -LiteralPath (Join-Path $taskRoot ('.local/sdk-coordination/'+$RunId+'-heavy-return.json'))){throw 'MaterialUI lease already returned'}
$jobs=@(Get-CimInstance Win32_Process|Where-Object {$_.Name -in @('dotnet.exe','testhost.exe','MSBuild.exe','csc.exe','VBCSCompiler.exe','cl.exe','link.exe','ninja.exe','vcpkg.exe','Cadoryx.wpf.exe')})
if($jobs.Count){throw 'Build/native/window consumers remain active; material renderer must wait'}
$contextText=& $Python -B (Join-Path $PSScriptRoot 'prepare_direct_material_ui.py') materialize-context --run-id $RunId
if($LASTEXITCODE -ne 0){throw 'Actual parent/model/material host qualifications are required'}
$context=($contextText|Out-String)|ConvertFrom-Json
if((Get-FileHash -LiteralPath $context.compiler.path).Hash -cne $context.compiler.sha256 -or $context.compiler.version -cne '10.0.401'){throw 'Exact qualified fixed401 runtime differs'}
$folder=$evidence
if(Test-Path -LiteralPath (Join-Path $folder 'material-desktop1-start.json')){throw 'Preserve every earlier UI attempt, including failures'}
function Save-NewJson([string]$Path,$Value){
 $stream=[IO.File]::Open($Path,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write)
 try{$bytes=[Text.Encoding]::UTF8.GetBytes(($Value|ConvertTo-Json -Depth 40));$stream.Write($bytes)}finally{$stream.Dispose()}
}
[IO.File]::Copy($SdkReturnPath,(Join-Path $folder 'sdk-return.json'),$false)
$output=Join-Path $folder 'material-desktop1';$binding=Join-Path $folder 'material-desktop1-loaded-native.json'
if(Test-Path -LiteralPath $output){throw 'Preserve earlier actual UI output'}
$temporary=Join-Path $storage.Cache ('persistent/'+$RunId+'/ui-temp')
$null=New-Item -ItemType Directory -Path $temporary -Force
$assembly=Join-Path $context.candidate 'Cadoryx.wpf.dll'
$info=[Diagnostics.ProcessStartInfo]::new($context.compiler.path)
$info.WorkingDirectory=$context.candidate;$info.UseShellExecute=$false;$info.CreateNoWindow=$true;$info.WindowStyle='Normal' # Explicitly authorized visible acceptance application; input remains external
$info.RedirectStandardOutput=$true;$info.RedirectStandardError=$true
$dotnetRoot=[IO.Path]::GetDirectoryName($context.compiler.path)
$info.Environment['DOTNET_ROOT']=$dotnetRoot;$info.Environment['PATH']="$env:WINDIR\System32;$env:WINDIR;"+$dotnetRoot
$info.Environment['TEMP']=$temporary;$info.Environment['TMP']=$temporary
foreach($key in @($info.Environment.Keys)){if($key -match '^(CSF_|CASROOT|OCCT|OCCTSHARP)' -or $key -eq 'DOTNET_STARTUP_HOOKS'){$null=$info.Environment.Remove($key)}}
$info.Environment['CADORYX_ASSET_STORE']='memory'
$info.ArgumentList.Add($assembly)
$info.Environment['DOTNET_STARTUP_HOOKS']=$context.observer
$info.ArgumentList.Add('--a5-material-desktop-smoke');$info.ArgumentList.Add($output)
$stdout=Join-Path $folder 'material-desktop1.log';$stderr=Join-Path $folder 'material-desktop1-stderr.log'
$out=[IO.File]::Open($stdout,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
$err=[IO.File]::Open($stderr,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
$entry=[ordered]@{schema=1;runId=$RunId;parentRunId=$prep.parentRunId;state='RUNNING';
 candidate=$context.candidate;application=$context.candidate;observer=$context.observer;output=$output;native=$binding;actualNative=$binding;compiler=$context.compiler;originalReadySeconds=60;originalDeadlineMinutes=30;freezeSHA256=(Get-FileHash (Join-Path $folder 'freeze.json')).Hash;originalAssertions=71;readinessSeconds=60;deadlineMinutes=30;
 runnerInjectsInput=$false;physicalDisplayAcceptance=$false;externalInputEvidence='PENDING_ACTUAL_INPUT_AND_IMAGE_AUDIT';AFComplete=$false;sdkReturnSha256=$SdkReturnSha256;
 preparationSha256=(Get-FileHash -LiteralPath $preparation).Hash;runtimeContextSha256=(Get-FileHash -LiteralPath (Join-Path $folder 'runtime-context.json')).Hash;
 runner=@{path=$PSCommandPath;sha256=(Get-FileHash -LiteralPath $PSCommandPath).Hash}}
$process=$null;$outTask=$null;$errTask=$null;$watch=[Diagnostics.Stopwatch]::StartNew()
function Observe-Native {
 if(Test-Path -LiteralPath $binding){return}
 $live=Get-Process -Id $process.Id -ErrorAction SilentlyContinue;if(!$live){return}
 try{$modules=@($live.Modules|Where-Object {$context.sdk.native.PSObject.Properties.Name -icontains $_.ModuleName})}
 catch{if($process.HasExited){return};throw}
 if($modules.Count -ne 62){return}
 $rows=@(foreach($module in $modules){
  $hash=(Get-FileHash -LiteralPath $module.FileName).Hash
  if([IO.Path]::GetDirectoryName($module.FileName) -ine (Join-Path $context.candidate 'occt') -or $hash -cne $context.sdk.native.($module.ModuleName)){throw 'Actual material native module differs from qualified host'}
  @{name=$module.ModuleName;path=$module.FileName;sha256=$hash}
 })
 Save-NewJson $binding @{processId=$process.Id;pid=$process.Id;observed=62;native=$rows;modules=$rows;observedUtc=[DateTime]::UtcNow.ToString('o')}
}
try{
 $process=[Diagnostics.Process]::Start($info)
 $entry.pid=$process.Id;$entry.coordinatorPid=$PID;$entry.arguments=@($info.ArgumentList);$entry.startedUtc=[DateTime]::UtcNow.ToString('o')
 $entry.executedAssemblySha256=(Get-FileHash -LiteralPath $assembly).Hash;$entry.startupHookSha256=(Get-FileHash -LiteralPath $context.observer).Hash
 Save-NewJson (Join-Path $folder 'material-desktop1-start.json') $entry
 Write-Output ('Owned material UI PID='+$process.Id+'; 60s ready/30min original workflow; operate actual picker/controls through Computer Use only')
 $outTask=$process.StandardOutput.BaseStream.CopyToAsync($out);$errTask=$process.StandardError.BaseStream.CopyToAsync($err)
 while(!$process.WaitForExit(100)){
  Observe-Native
  if($watch.Elapsed.TotalMinutes -ge 30){throw 'Original30 minute material UI deadline exceeded'}
  if($watch.Elapsed.TotalSeconds -ge 60 -and !(Test-Path -LiteralPath (Join-Path $output 'observer-ready.json'))){throw 'Original60 second observer readiness failed'}
 }
 $entry.exitCode=$process.ExitCode
 if($process.ExitCode -ne 0){throw 'Actual material UI process failed; retain all output and original conditions'}
 if(!(Test-Path -LiteralPath $binding)){throw 'Actual material native62 observation missing'}
 if((Test-Path -LiteralPath (Join-Path $output 'observer-failure.json')) -or @(Get-ChildItem -LiteralPath $output -Filter 'observation-failure-*').Count){throw 'Actual production UI observer failed'}
 if(!(Test-Path -LiteralPath (Join-Path $output 'observer-closed.json'))){throw 'Actual main window did not close through its observer'}
 $entry.state='PROCESS_EXIT0_OBSERVATIONS_RECORDED_PENDING_INDEPENDENT_MANUAL_UI_ASSERTIONS'
}catch{$entry.state='FAIL';$entry.error=$_.Exception.Message;throw}
finally{
 if($process -and !$process.HasExited){$process.Kill($true);$process.WaitForExit()}
 if($outTask){$null=$outTask.GetAwaiter().GetResult()};if($errTask){$null=$errTask.GetAwaiter().GetResult()}
 $out.Dispose();$err.Dispose();if($process){$process.Dispose()}
 $entry.completedUtc=[DateTime]::UtcNow.ToString('o');$entry.elapsedMs=$watch.Elapsed.TotalMilliseconds
 $entry.stdoutSha256=(Get-FileHash -LiteralPath $stdout).Hash;$entry.stderrSha256=(Get-FileHash -LiteralPath $stderr).Hash
 Save-NewJson (Join-Path $folder 'material-desktop1-exit.json') $entry
}
