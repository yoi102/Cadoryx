#requires -Version 7.4
[CmdletBinding()]
param(
 [Parameter(Mandatory)][ValidatePattern('^[a-z0-9][a-z0-9-]{0,79}$')][string]$RunId,
 [ValidateSet('Plan','FixtureBuild','FixtureRun')][string]$Mode='Plan',
 [string]$SdkReturnPath,[string]$SdkReturnSha256,
 [string]$Python='C:/Users/yoiri/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe'
)
$ErrorActionPreference='Stop';Set-StrictMode -Version Latest
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. (Join-Path $taskRoot 'tools/ArtifactRetention/ArtifactStorage.ps1')
Assert-CadoryxDirectWorkAllowed $taskRoot
$storage=Assert-CadoryxArtifactStorage $taskRoot -DirectPhysical
$evidence=Join-Path $taskRoot ('.local/evidence/'+$RunId)
$preparation=Join-Path $evidence 'fixture-source-preparation.json'
& $Python -B (Join-Path $PSScriptRoot 'prepare_direct_d6_fixtures.py') verify --run-id $RunId
if($LASTEXITCODE -ne 0){throw 'Exact original fixture source/matrix inputs failed verification'}
$prep=Get-Content -LiteralPath $preparation -Raw|ConvertFrom-Json
$generated=[IO.Path]::GetFullPath((Join-Path $storage.Cache ('inputs/'+$RunId+'/generated-fixtures')))
if($Mode -ceq 'Plan'){
 @{runId=$RunId;parentRunId=$prep.parentRunId;source=$prep.source;build=$prep.build;generated=$generated;
   sourceBytesRecovered=$true;originalArchiveBytesRecovered=$false;plannedFixtures=6;originalMatrix=36;
   requires='Both parent full regressions, fresh exact FixtureBuild/FixtureRun return, idle consumers';
   compilerStarted=$false;nativeStarted=$false;windowStarted=$false;AFComplete=$false}|ConvertTo-Json
 return
}
$registry=Get-Content -LiteralPath (Join-Path $taskRoot ('.local/artifact-retention/runs/'+$RunId+'.json')) -Raw|ConvertFrom-Json
if($registry.state -cne 'Active'){throw 'A completed fixture run is read-only; register a fresh active run before build/native generation'}
if(!$SdkReturnPath -or $SdkReturnSha256 -cnotmatch '^[0-9A-F]{64}$' -or
   (Get-FileHash -LiteralPath $SdkReturnPath).Hash -cne $SdkReturnSha256){throw 'Fresh exact SDK FixtureBuild/FixtureRun return required'}
$lease=Get-Content -LiteralPath $SdkReturnPath -Raw|ConvertFrom-Json
$grantPath=Join-Path $taskRoot '.local/sdk-coordination/analytic-owner-direct-g-grant.json'
$grant=Get-Content -LiteralPath $grantPath -Raw|ConvertFrom-Json
if($lease.state -cne 'EXPLICIT_TEMPORARY_RETURN_TO_CADORYX_CURRENT_CANDIDATE' -or $lease.rootRunId -cne $RunId -or
   $lease.grantId -cne $grant.id -or $lease.originalGrantSha256 -cne (Get-FileHash -LiteralPath $grantPath).Hash -or
   $Mode -cnotin $lease.rootStages -or $lease.sdkWillStartBuildNativeDesktop -isnot [bool] -or $lease.sdkWillStartBuildNativeDesktop -or
   $lease.requireExplicitReturnBeforeSdkResume -isnot [bool] -or !$lease.requireExplicitReturnBeforeSdkResume){throw 'SDK return does not authorize this exact fixture run/stage'}
if(Test-Path -LiteralPath (Join-Path $taskRoot ('.local/sdk-coordination/'+$RunId+'-heavy-return.json'))){throw 'Fixture lease was already returned'}
$jobs=@(Get-CimInstance Win32_Process|Where-Object {$_.Name -in @('dotnet.exe','testhost.exe','MSBuild.exe','csc.exe','VBCSCompiler.exe','cl.exe','link.exe','ninja.exe','vcpkg.exe','Cadoryx.wpf.exe')})
if($jobs.Count){throw 'Build/native/window consumers remain active; fixture work must wait'}
$parentText=& $Python -B (Join-Path $PSScriptRoot 'audit_direct_candidate.py') --run-id $prep.parentRunId
if($LASTEXITCODE -ne 0){throw 'Both complete parent regressions required before fixture compile/native work'}
$parentAudit=($parentText|Out-String)|ConvertFrom-Json
$parentPrep=Get-Content -LiteralPath (Join-Path $taskRoot ('.local/evidence/'+$prep.parentRunId+'/preparation.json')) -Raw|ConvertFrom-Json
. (Join-Path $PSScriptRoot 'resolve-stable-dotnet.ps1')
$compiler=Resolve-FinalStableDotnet -TaskRoot $taskRoot -DirectPhysical
$stage=Join-Path $evidence $Mode
if(Test-Path -LiteralPath $stage){throw 'Preserve previous fixture stages, including failures; use a fresh run'}
function Save-NewJson([string]$Path,$Value){
 $stream=[IO.File]::Open($Path,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write)
 try{$bytes=[Text.Encoding]::UTF8.GetBytes(($Value|ConvertTo-Json -Depth 20));$stream.Write($bytes)}finally{$stream.Dispose()}
}
function Get-BuiltPayload([string]$Directory){
 $pending=[Collections.Generic.Stack[string]]::new();$pending.Push($Directory)
 $rows=[Collections.Generic.List[object]]::new()
 while($pending.Count){
  $current=$pending.Pop();Assert-CadoryxOrdinaryAncestors $current
  foreach($file in Get-ChildItem -LiteralPath $current -Force){
   Assert-CadoryxOrdinaryAncestors $file.FullName
   if($file.PSIsContainer){$pending.Push($file.FullName)}else{
    $rows.Add(@{name=[IO.Path]::GetRelativePath($Directory,$file.FullName).Replace('\','/');sha256=(Get-FileHash -LiteralPath $file.FullName).Hash})
   }
  }
 }
 return @($rows.ToArray()|Sort-Object name)
}
if($Mode -ceq 'FixtureRun'){
 $verified=& $Python -B (Join-Path $PSScriptRoot 'audit_direct_d6_fixtures.py') build --run-id $RunId
 if($LASTEXITCODE -ne 0){throw 'Both exact producer builds must independently pass before native generation'}
 if(Test-Path -LiteralPath $generated){throw 'Preserve every earlier generated/partial fixture set'}
}
$null=New-Item -ItemType Directory -Path $stage
Save-NewJson (Join-Path $stage 'parent-audit.json') (($parentText|Out-String)|ConvertFrom-Json)
[IO.File]::Copy($SdkReturnPath,(Join-Path $stage 'sdk-return.json'),$false)
$commands=[Collections.Generic.List[object]]::new();$outputs=[Collections.Generic.List[object]]::new()
function Observe-Native([Diagnostics.Process]$Process,[string]$Directory,[string]$Destination){
 if(Test-Path -LiteralPath $Destination){return}
 $live=Get-Process -Id $Process.Id -ErrorAction SilentlyContinue
 if(!$live){return}
 try{$modules=@($live.Modules|Where-Object {$parentPrep.sdk.native.PSObject.Properties.Name -icontains $_.ModuleName})}
 catch{if($Process.HasExited){return};throw}
 if($modules.Count -ne 62){return}
 $rows=@(foreach($module in $modules){
  $hash=(Get-FileHash -LiteralPath $module.FileName).Hash
  if([IO.Path]::GetDirectoryName($module.FileName) -ine (Join-Path $Directory 'occt') -or $hash -cne $parentPrep.sdk.native.($module.ModuleName)){throw 'Actual fixture DLL escaped its qualified payload'}
  @{name=$module.ModuleName;path=$module.FileName;sha256=$hash}
 })
 Save-NewJson $Destination @{pid=$Process.Id;observed=62;modules=$rows;observedUtc=[DateTime]::UtcNow.ToString('o')}
}
function Invoke-FixtureCommand([string]$Label,[string[]]$Arguments,[string]$NativeDirectory=''){
 $stdout=Join-Path $stage ($Label+'.stdout.log');$stderr=Join-Path $stage ($Label+'.stderr.log')
 $info=[Diagnostics.ProcessStartInfo]::new($compiler.path)
 $info.WorkingDirectory=$prep.source;$info.UseShellExecute=$false;$info.CreateNoWindow=$true;$info.WindowStyle='Hidden'
 $info.RedirectStandardOutput=$true;$info.RedirectStandardError=$true
 $temporary=if($NativeDirectory){Join-Path $storage.Cache ('persistent/'+$RunId+'/fixture-temp')}else{Join-Path $prep.build 'compiler-temp'}
 $null=New-Item -ItemType Directory -Path $temporary -Force
 $info.Environment['TEMP']=$temporary;$info.Environment['TMP']=$temporary;$info.Environment['DOTNET_CLI_UI_LANGUAGE']='en-US'
 $info.Environment['DOTNET_ROOT']=[IO.Path]::GetDirectoryName($compiler.path)
 $info.Environment['DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER']='1';$info.Environment['MSBUILDDISABLENODEREUSE']='1'
 if($NativeDirectory){
  $info.WorkingDirectory=$NativeDirectory
  $info.Environment['PATH']="$env:WINDIR\System32;$env:WINDIR;"+[IO.Path]::GetDirectoryName($compiler.path)
  foreach($key in @($info.Environment.Keys)){if($key -match '^(CSF_|CASROOT|OCCT|OCCTSHARP)' -or $key -eq 'DOTNET_STARTUP_HOOKS'){$null=$info.Environment.Remove($key)}}
 }
 foreach($argument in $Arguments){$info.ArgumentList.Add($argument)}
 $out=[IO.File]::Open($stdout,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
 $err=[IO.File]::Open($stderr,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
 $process=$null;$outTask=$null;$errTask=$null
 try{
  $process=[Diagnostics.Process]::Start($info)
  Save-NewJson (Join-Path $stage ($Label+'-start.json')) @{pid=$process.Id;coordinatorPid=$PID;arguments=$Arguments;startedUtc=[DateTime]::UtcNow.ToString('o');executedAssemblySha256=$(if($NativeDirectory){(Get-FileHash -LiteralPath $Arguments[0]).Hash}else{$null})}
  Write-Output ('Starting '+$Label+' PID='+$process.Id)
  $outTask=$process.StandardOutput.BaseStream.CopyToAsync($out);$errTask=$process.StandardError.BaseStream.CopyToAsync($err)
  while(!$process.WaitForExit(100)){if($NativeDirectory){Observe-Native $process $NativeDirectory (Join-Path $stage 'actual-native.json')}}
  $exitCode=$process.ExitCode
 }finally{
  if($process -and !$process.HasExited){$process.Kill($true);$process.WaitForExit()}
  if($outTask){$null=$outTask.GetAwaiter().GetResult()};if($errTask){$null=$errTask.GetAwaiter().GetResult()}
  $out.Dispose();$err.Dispose();if($process){$process.Dispose()}
 }
 $row=@{label=$Label;exitCode=$exitCode;stdout=$stdout;stderr=$stderr;stdoutSha256=(Get-FileHash -LiteralPath $stdout).Hash;stderrSha256=(Get-FileHash -LiteralPath $stderr).Hash}
 Save-NewJson (Join-Path $stage ($Label+'-exit.json')) $row;$commands.Add($row)
 Get-Content -LiteralPath $stdout -Tail 4
 if($exitCode -ne 0){throw ('Fixture command failed: '+$Label)}
 if(!$NativeDirectory -and ((Get-Content -LiteralPath $stdout -Raw)+(Get-Content -LiteralPath $stderr -Raw) -match '\b(?:warning|error)\s+(?:[A-Z]+\d+|:)')){throw 'Fixture build/restore emitted warning or error'}
}
try{
 if($Mode -ceq 'FixtureBuild'){
  $project=Join-Path $prep.source 'FixtureWriter.csproj';$lock=Join-Path $prep.source 'packages.lock.json'
  $release=@($prep.configurations|Where-Object configuration -ceq 'Release');if($release.Count -ne 1){throw 'Exact Release app required'}
  $restore=@('restore',$project,'--configfile',$prep.nugetConfig,'--artifacts-path',$prep.build,'--disable-build-servers',('-p:CandidatePayload='+$release[0].app))
  if(Test-Path -LiteralPath $lock){$restore+='--locked-mode'}
  Invoke-FixtureCommand 'restore' $restore
  if(!(Test-Path -LiteralPath $lock)){throw 'Original producer retained package lock missing'}
  $lockHash=(Get-FileHash -LiteralPath $lock).Hash
  Invoke-FixtureCommand 'locked-restore' (@($restore|Where-Object {$_ -cne '--locked-mode'})+'--locked-mode')
  if((Get-FileHash -LiteralPath $lock).Hash -cne $lockHash){throw 'Producer lock changed during locked restore'}
  foreach($config in @('Release','Debug')){
   $candidate=@($prep.configurations|Where-Object configuration -ceq $config);if($candidate.Count -ne 1){throw 'Exact app configuration required'}
   $output=[IO.Path]::GetFullPath((Join-Path $prep.build ('producer/'+$config)))
   Invoke-FixtureCommand ('publish-'+$config) @('publish',$project,'-c',$config,'-o',$output,'--no-restore','--artifacts-path',$prep.build,'--disable-build-servers','-p:UseSharedCompilation=false','-m:1',('-p:CandidatePayload='+$candidate[0].app))
   $payload=@(Get-BuiltPayload $output)
   $outputs.Add(@{configuration=$config;output=$output;candidate=$candidate[0].app;lock=@{path=$lock;sha256=$lockHash};assemblySha256=(Get-FileHash -LiteralPath (Join-Path $output 'FixtureWriter.dll')).Hash;payload=$payload})
  }
 }else{
  $producer=[IO.Path]::GetFullPath((Join-Path $prep.build 'producer/Release'))
  Assert-CadoryxOrdinaryAncestors $producer;Assert-CadoryxOrdinaryAncestors ([IO.Path]::GetDirectoryName($generated))
  Invoke-FixtureCommand 'generate-six' @((Join-Path $producer 'FixtureWriter.dll'),$generated) $producer
  if(!(Test-Path -LiteralPath (Join-Path $stage 'actual-native.json')) -or !(Test-Path -LiteralPath (Join-Path $generated 'result.json'))){throw 'Actual native62 or complete original producer result missing'}
 }
 & $Python -B (Join-Path $PSScriptRoot 'prepare_direct_d6_fixtures.py') verify --run-id $RunId
 if($LASTEXITCODE -ne 0){throw 'Original source/matrix or current app drifted'}
 Save-NewJson (Join-Path $stage 'summary.json') @{schema=1;runId=$RunId;mode=$Mode;parentRunId=$prep.parentRunId;preparationSha256=(Get-FileHash -LiteralPath $preparation).Hash;compiler=$compiler;sdkReturnSha256=$SdkReturnSha256;commands=$commands.ToArray();outputs=$outputs.ToArray();generated=$generated;runner=@{path=$PSCommandPath;sha256=(Get-FileHash -LiteralPath $PSCommandPath).Hash};windowStarted=$false;originalArchiveBytesRecovered=$false;AFComplete=$false}
}catch{
 Save-NewJson (Join-Path $stage 'failure.json') @{runId=$RunId;mode=$Mode;message=$_.Exception.Message;commands=$commands.ToArray();AFComplete=$false}
 throw
}
