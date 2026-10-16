#requires -Version 7.4
[CmdletBinding()]
param(
 [Parameter(Mandatory)][ValidatePattern('^[a-z0-9][a-z0-9-]{0,79}$')][string]$RunId,
 [Parameter(Mandatory)][ValidateRange(0,35)][int]$Index,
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
$preparation=Join-Path $evidence 'window-preparation.json'
$checked=& $Python -B (Join-Path $PSScriptRoot 'prepare_direct_window.py') verify --run-id $RunId
if($LASTEXITCODE -ne 0){throw 'Original ordered window source matrix or owned inputs changed'}
$prep=($checked|Out-String)|ConvertFrom-Json
if($Mode -ceq 'Plan'){
 @{runId=$RunId;kind=$prep.kind;index=$Index;intent=$prep.matrix[$Index];parentRunId=$prep.parentRunId;
   readinessSeconds=30;observationSeconds=300;requires='Actual parent full R/D, model terminal outcomes, recovery assertions, exact host/fixtures, fresh Window return, idle consumers';
   nativeStarted=$false;windowStarted=$false;hostInjectsInput=$false;desktopReview='PENDING_SEPARATE_REVIEW';AFComplete=$false}|ConvertTo-Json -Depth 20
 return
}
$registry=Get-Content -LiteralPath (Join-Path $taskRoot ('.local/artifact-retention/runs/'+$RunId+'.json')) -Raw|ConvertFrom-Json
if($registry.state -cne 'Active'){throw 'Completed window evidence is read-only; register a fresh runtime'}
if(!$SdkReturnPath -or $SdkReturnSha256 -cnotmatch '^[0-9A-F]{64}$' -or
   (Get-FileHash -LiteralPath $SdkReturnPath).Hash -cne $SdkReturnSha256){throw 'Fresh exact Window SDK return required before launch'}
$lease=Get-Content -LiteralPath $SdkReturnPath -Raw|ConvertFrom-Json
$grantPath=Join-Path $taskRoot '.local/sdk-coordination/analytic-owner-direct-g-grant.json'
$grant=Get-Content -LiteralPath $grantPath -Raw|ConvertFrom-Json
if($lease.state -cne 'EXPLICIT_TEMPORARY_RETURN_TO_CADORYX_CURRENT_CANDIDATE' -or $lease.rootRunId -cne $RunId -or
   $lease.grantId -cne $grant.id -or $lease.originalGrantSha256 -cne (Get-FileHash -LiteralPath $grantPath).Hash -or
   'Window' -cnotin $lease.rootStages -or $lease.sdkWillStartBuildNativeDesktop -isnot [bool] -or $lease.sdkWillStartBuildNativeDesktop -or
   $lease.requireExplicitReturnBeforeSdkResume -isnot [bool] -or !$lease.requireExplicitReturnBeforeSdkResume){throw 'SDK return does not authorize this exact Window run'}
if(Test-Path -LiteralPath (Join-Path $taskRoot ('.local/sdk-coordination/'+$RunId+'-heavy-return.json'))){throw 'Window lease already returned'}
$jobs=@(Get-CimInstance Win32_Process|Where-Object {$_.Name -in @('dotnet.exe','testhost.exe','MSBuild.exe','csc.exe','VBCSCompiler.exe','cl.exe','link.exe','ninja.exe','vcpkg.exe','Cadoryx.wpf.exe')})
if($jobs.Count){throw 'Build/native/window consumers remain active; window must wait'}
$contextText=& $Python -B (Join-Path $PSScriptRoot 'prepare_direct_window.py') runtime-context --run-id $RunId --index $Index
if($LASTEXITCODE -ne 0){throw 'Actual parent/model/recovery/host/fixture qualifications are required'}
$context=($contextText|Out-String)|ConvertFrom-Json
if((Get-FileHash -LiteralPath $context.compiler.path).Hash -cne $context.compiler.sha256 -or $context.compiler.version -cne '10.0.401'){throw 'Exact qualified fixed401 runtime differs'}
$folder=Join-Path $evidence ('case-'+$Index.ToString('00'))
if(Test-Path -LiteralPath $folder){throw 'Preserve every earlier case including failures; register a fresh runtime'}
$null=New-Item -ItemType Directory -Path $folder
function Save-NewJson([string]$Path,$Value){
 $stream=[IO.File]::Open($Path,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write)
 try{$bytes=[Text.Encoding]::UTF8.GetBytes(($Value|ConvertTo-Json -Depth 40));$stream.Write($bytes)}finally{$stream.Dispose()}
}
Save-NewJson (Join-Path $folder 'runtime-context.json') $context
[IO.File]::Copy($SdkReturnPath,(Join-Path $folder 'sdk-return.json'),$false)
$output=Join-Path $folder 'runtime-1';$binding=Join-Path $folder 'runtime-1-loaded-native.json'
$temporary=Join-Path $storage.Cache ('persistent/'+$RunId+'/case-'+$Index.ToString('00')+'-temp')
$null=New-Item -ItemType Directory -Path $temporary -Force
$assembly=Join-Path $context.candidate 'WindowHost.dll'
$info=[Diagnostics.ProcessStartInfo]::new($context.compiler.path)
$info.WorkingDirectory=$context.candidate;$info.UseShellExecute=$false;$info.CreateNoWindow=$true;$info.WindowStyle='Hidden'
$info.RedirectStandardOutput=$true;$info.RedirectStandardError=$true
$dotnetRoot=[IO.Path]::GetDirectoryName($context.compiler.path)
$info.Environment['DOTNET_ROOT']=$dotnetRoot;$info.Environment['PATH']="$env:WINDIR\System32;$env:WINDIR;"+$dotnetRoot
$info.Environment['TEMP']=$temporary;$info.Environment['TMP']=$temporary
foreach($key in @($info.Environment.Keys)){if($key -match '^(CSF_|CASROOT|OCCT|OCCTSHARP)' -or $key -eq 'DOTNET_STARTUP_HOOKS'){$null=$info.Environment.Remove($key)}}
$info.Environment['CADORYX_ASSET_STORE']='memory'
$info.ArgumentList.Add($assembly)
$info.ArgumentList.Add($(if($prep.kind -ceq 'd6'){'--d6-newbody-ui-smoke'}else{'--d8-from-ui-smoke'}))
foreach($argument in @($output,$context.fixture.path,$context.intent.language,$context.intent.route,$context.intent.phase)){$info.ArgumentList.Add($argument)}
$stdout=Join-Path $folder 'runtime-1.log';$stderr=Join-Path $folder 'runtime-1-stderr.log'
$out=[IO.File]::Open($stdout,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
$err=[IO.File]::Open($stderr,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
$entry=[ordered]@{schema=1;runId=$RunId;parentRunId=$prep.parentRunId;kind=$prep.kind;index=$Index;state='RUNNING';
 candidate=$context.candidate;output=$output;native=$binding;compiler=$context.compiler;readinessSeconds=30;observationSeconds=300;
 hostInjectsInput=$false;desktopReview='PENDING_SEPARATE_REVIEW';AFComplete=$false;sdkReturnSha256=$SdkReturnSha256;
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
  if([IO.Path]::GetDirectoryName($module.FileName) -ine (Join-Path $context.candidate 'occt') -or $hash -cne $context.sdk.native.($module.ModuleName)){throw 'Actual window native module differs from qualified host'}
  @{name=$module.ModuleName;path=$module.FileName;sha256=$hash}
 })
 Save-NewJson $binding @{pid=$process.Id;observed=62;native=$rows;modules=$rows;observedUtc=[DateTime]::UtcNow.ToString('o')}
}
try{
 $process=[Diagnostics.Process]::Start($info)
 $entry.pid=$process.Id;$entry.coordinatorPid=$PID;$entry.arguments=@($info.ArgumentList);$entry.startedUtc=[DateTime]::UtcNow.ToString('o')
 $entry.executedAssemblySha256=(Get-FileHash -LiteralPath $assembly).Hash
 Save-NewJson (Join-Path $folder 'runtime-1-start.json') $entry
 Write-Output ('Original '+$prep.kind+' case '+$Index+' PID='+$process.Id+';30s readiness/300s observation; operate the unique returned production modal through Computer Use')
 $outTask=$process.StandardOutput.BaseStream.CopyToAsync($out);$errTask=$process.StandardError.BaseStream.CopyToAsync($err)
 # The unchanged observer owns its original readiness/interaction deadlines.
 # Coordinator watchdog allows startup and modal completion (30+300+30),
 # without extending the observer's 300-second actual interaction deadline.
 while(!$process.WaitForExit(100)){
  Observe-Native
  if($watch.Elapsed.TotalSeconds -ge 360){throw 'Window coordinator watchdog exceeded; original observer readiness/interaction deadlines remain unchanged'}
 }
 $entry.exitCode=$process.ExitCode
 if($process.ExitCode -ne 0){throw 'Original window observer failed; retain all output and original conditions'}
 if(!(Test-Path -LiteralPath $binding)){throw 'Actual window native62 observation missing'}
 $result=Get-Content -LiteralPath (Join-Path $output 'result.json') -Raw|ConvertFrom-Json
 $expected=$(if($prep.kind -ceq 'd6'){'D6'}else{'FROM'})+'_PRODUCTION_WINDOW_CONTROL_TRACE_AND_DOCUMENT_CHECKS_COMPLETE_PENDING_DESKTOP_REVIEW'
 if($result.state -cne $expected){throw 'Original control trace and document checks did not complete'}
 $entry.state='PROCESS_EXIT0_PENDING_INDEPENDENT_TRACE_AUDIT_AND_DESKTOP_REVIEW'
}catch{$entry.state='FAIL';$entry.error=$_.Exception.Message;throw}
finally{
 if($process -and !$process.HasExited){$process.Kill($true);$process.WaitForExit()}
 if($outTask){$null=$outTask.GetAwaiter().GetResult()};if($errTask){$null=$errTask.GetAwaiter().GetResult()}
 $out.Dispose();$err.Dispose();if($process){$process.Dispose()}
 $entry.completedUtc=[DateTime]::UtcNow.ToString('o');$entry.elapsedMs=$watch.Elapsed.TotalMilliseconds
 $entry.stdoutSha256=(Get-FileHash -LiteralPath $stdout).Hash;$entry.stderrSha256=(Get-FileHash -LiteralPath $stderr).Hash
 Save-NewJson (Join-Path $folder 'runtime-1-exit.json') $entry
}
