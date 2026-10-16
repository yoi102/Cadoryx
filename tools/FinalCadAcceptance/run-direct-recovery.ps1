#requires -Version 7.4
[CmdletBinding()]
param(
 [Parameter(Mandatory)][ValidatePattern('^[a-z0-9][a-z0-9-]{0,79}$')][string]$RunId,
 [Parameter(Mandatory)][ValidateSet('recovery24','main-status36')][string]$Label,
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
$preparation=Join-Path $evidence 'recovery-preparation.json'
$checked=& $Python -B (Join-Path $PSScriptRoot 'prepare_direct_recovery.py') verify --run-id $RunId
if($LASTEXITCODE -ne 0){throw 'Original recovery source assertions or owned inputs changed'}
$prep=($checked|Out-String)|ConvertFrom-Json
if($Mode -ceq 'Plan'){
 @{runId=$RunId;label=$Label;parentRunId=$prep.parentRunId;hostRunId=$prep.hostRunId;
   readinessSecondsEach=30;observationDeadlineSeconds=900;requires='Actual parent full R/D, exact host builds, fresh Recovery return, idle consumers';
   nativeStarted=$false;windowStarted=$false;desktopInputStarted=$false;AFComplete=$false}|ConvertTo-Json
 return
}
$registry=Get-Content -LiteralPath (Join-Path $taskRoot ('.local/artifact-retention/runs/'+$RunId+'.json')) -Raw|ConvertFrom-Json
if($registry.state -cne 'Active'){throw 'Completed recovery evidence is read-only; register a fresh active runtime'}
if(!$SdkReturnPath -or $SdkReturnSha256 -cnotmatch '^[0-9A-F]{64}$' -or
   (Get-FileHash -LiteralPath $SdkReturnPath).Hash -cne $SdkReturnSha256){throw 'Fresh exact Recovery SDK return required before any window'}
$lease=Get-Content -LiteralPath $SdkReturnPath -Raw|ConvertFrom-Json
$grantPath=Join-Path $taskRoot '.local/sdk-coordination/analytic-owner-direct-g-grant.json'
$grant=Get-Content -LiteralPath $grantPath -Raw|ConvertFrom-Json
if($lease.state -cne 'EXPLICIT_TEMPORARY_RETURN_TO_CADORYX_CURRENT_CANDIDATE' -or $lease.rootRunId -cne $RunId -or
   $lease.grantId -cne $grant.id -or $lease.originalGrantSha256 -cne (Get-FileHash -LiteralPath $grantPath).Hash -or
   'Recovery' -cnotin $lease.rootStages -or $lease.sdkWillStartBuildNativeDesktop -isnot [bool] -or $lease.sdkWillStartBuildNativeDesktop -or
   $lease.requireExplicitReturnBeforeSdkResume -isnot [bool] -or !$lease.requireExplicitReturnBeforeSdkResume){throw 'SDK return does not authorize this exact Recovery run'}
if(Test-Path -LiteralPath (Join-Path $taskRoot ('.local/sdk-coordination/'+$RunId+'-heavy-return.json'))){throw 'Recovery lease already returned'}
$jobs=@(Get-CimInstance Win32_Process|Where-Object {$_.Name -in @('dotnet.exe','testhost.exe','MSBuild.exe','csc.exe','VBCSCompiler.exe','cl.exe','link.exe','ninja.exe','vcpkg.exe','Cadoryx.wpf.exe')})
if($jobs.Count){throw 'Build/native/window consumers remain active; recovery must wait'}
$contextText=& $Python -B (Join-Path $PSScriptRoot 'prepare_direct_recovery.py') runtime-context --run-id $RunId --label $Label
if($LASTEXITCODE -ne 0){throw 'Both actual parent regressions and independently audited original host builds required'}
$context=($contextText|Out-String)|ConvertFrom-Json
if((Get-FileHash -LiteralPath $context.compiler.path).Hash -cne $context.compiler.sha256 -or $context.compiler.version -cne '10.0.401'){throw 'Exact qualified fixed401 runtime differs'}
$folder=Join-Path $evidence $Label
if(Test-Path -LiteralPath $folder){throw 'Preserve every earlier runtime including failures; use a fresh run'}
$null=New-Item -ItemType Directory -Path $folder
function Save-NewJson([string]$Path,$Value){
 $stream=[IO.File]::Open($Path,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write)
 try{$bytes=[Text.Encoding]::UTF8.GetBytes(($Value|ConvertTo-Json -Depth 30));$stream.Write($bytes)}finally{$stream.Dispose()}
}
Save-NewJson (Join-Path $folder 'runtime-context.json') $context
[IO.File]::Copy($SdkReturnPath,(Join-Path $folder 'sdk-return.json'),$false)
$output=Join-Path $folder 'runtime-1';$binding=Join-Path $folder 'runtime-1-loaded-native.json'
if($Label -ceq 'main-status36'){$null=New-Item -ItemType Directory -Path $output}
$temporary=Join-Path $storage.Cache ('persistent/'+$RunId+'/'+$Label+'-temp')
$null=New-Item -ItemType Directory -Path $temporary -Force
$assembly=Join-Path $context.candidate $(if($Label -ceq 'recovery24'){'WpfAutoRecoveryConsumer.dll'}else{'Cadoryx.wpf.dll'})
$info=[Diagnostics.ProcessStartInfo]::new($context.compiler.path)
$info.WorkingDirectory=$context.candidate;$info.UseShellExecute=$false;$info.CreateNoWindow=$true;$info.WindowStyle='Hidden'
$info.RedirectStandardOutput=$true;$info.RedirectStandardError=$true
$dotnetRoot=[IO.Path]::GetDirectoryName($context.compiler.path)
$info.Environment['DOTNET_ROOT']=$dotnetRoot;$info.Environment['PATH']="$env:WINDIR\System32;$env:WINDIR;"+$dotnetRoot
$info.Environment['TEMP']=$temporary;$info.Environment['TMP']=$temporary
foreach($key in @($info.Environment.Keys)){if($key -match '^(CSF_|CASROOT|OCCT|OCCTSHARP)' -or $key -eq 'DOTNET_STARTUP_HOOKS'){$null=$info.Environment.Remove($key)}}
$info.ArgumentList.Add($assembly)
if($Label -ceq 'main-status36'){
 $info.Environment['DOTNET_STARTUP_HOOKS']=$context.hook;$info.Environment['CADORYX_ASSET_STORE']='memory'
 $info.ArgumentList.Add('--a5-recovery-status-smoke')
}
$info.ArgumentList.Add($output)
$stdout=Join-Path $folder 'runtime-1.log';$stderr=Join-Path $folder 'runtime-1-stderr.log'
$out=[IO.File]::Open($stdout,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
$err=[IO.File]::Open($stderr,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
$entry=[ordered]@{schema=1;runId=$RunId;parentRunId=$prep.parentRunId;hostRunId=$prep.hostRunId;label=$Label;state='RUNNING';
 planned=$(if($Label -ceq 'recovery24'){24}else{36});candidate=$context.candidate;output=$output;native=$binding;compiler=$context.compiler;
 readinessSecondsEach=30;observationDeadlineSeconds=900;desktopInputStarted=$false;productionApplied=$false;AFComplete=$false;
 sdkReturnSha256=$SdkReturnSha256;preparationSha256=(Get-FileHash -LiteralPath $preparation).Hash;
 runtimeContextSha256=(Get-FileHash -LiteralPath (Join-Path $folder 'runtime-context.json')).Hash;
 startupHook=$(if($context.hook){@{path=$context.hook;sha256=(Get-FileHash -LiteralPath $context.hook).Hash}}else{$null});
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
  if([IO.Path]::GetDirectoryName($module.FileName) -ine (Join-Path $context.candidate 'occt') -or $hash -cne $context.sdk.native.($module.ModuleName)){throw 'Actual recovery native module differs from qualified candidate'}
  @{name=$module.ModuleName;path=$module.FileName;sha256=$hash}
 })
 Save-NewJson $binding @{pid=$process.Id;observed=62;native=$rows;modules=$rows;observedUtc=[DateTime]::UtcNow.ToString('o')}
}
try{
 $process=[Diagnostics.Process]::Start($info)
 $entry.pid=$process.Id;$entry.coordinatorPid=$PID;$entry.arguments=@($info.ArgumentList);$entry.startedUtc=[DateTime]::UtcNow.ToString('o')
 $entry.executedAssemblySha256=(Get-FileHash -LiteralPath $assembly).Hash
 Save-NewJson (Join-Path $folder 'runtime-1-start.json') $entry
 Write-Output ('Original '+$Label+' current WPF runtime PID='+$process.Id+';30s readiness/900s; no keyboard or mouse injection')
 $outTask=$process.StandardOutput.BaseStream.CopyToAsync($out);$errTask=$process.StandardError.BaseStream.CopyToAsync($err)
 while(!$process.WaitForExit(100)){
  Observe-Native
  if($watch.Elapsed.TotalSeconds -ge 900){throw 'Original900s recovery deadline exceeded; preserve original30s readiness'}
 }
 $entry.exitCode=$process.ExitCode
 if($process.ExitCode -ne 0){throw 'Original recovery process failed; retain exact result and conditions'}
 if(!(Test-Path -LiteralPath $binding)){throw 'Actual native62 observation missing; not accepted'}
 $result=Get-Content -LiteralPath (Join-Path $output 'result.json') -Raw|ConvertFrom-Json
 $expected=if($Label -ceq 'recovery24'){'PASS_OWNED_WPF_AUTO_RECOVERY24_PENDING_INDEPENDENT_AUDIT'}else{'PASS_ACTUAL_MAIN_STATUS_RECOVERY36_PENDING_INDEPENDENT_AUDIT'}
 if($result.state -cne $expected -or $result.cases.Count -ne $entry.planned){throw 'Complete original runtime matrix required'}
 $entry.state='PROCESS_PASS_PENDING_INDEPENDENT_AUDIT_AND_IMAGE_REVIEW'
}catch{$entry.state='FAIL';$entry.error=$_.Exception.Message;throw}
finally{
 if($process -and !$process.HasExited){$process.Kill($true);$process.WaitForExit()}
 if($outTask){$null=$outTask.GetAwaiter().GetResult()};if($errTask){$null=$errTask.GetAwaiter().GetResult()}
 $out.Dispose();$err.Dispose();if($process){$process.Dispose()}
 $entry.completedUtc=[DateTime]::UtcNow.ToString('o');$entry.elapsedMs=$watch.Elapsed.TotalMilliseconds
 $entry.stdoutSha256=(Get-FileHash -LiteralPath $stdout).Hash;$entry.stderrSha256=(Get-FileHash -LiteralPath $stderr).Hash
 Save-NewJson (Join-Path $folder 'runtime-1-exit.json') $entry
}
