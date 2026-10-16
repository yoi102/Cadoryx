#requires -Version 7.4
[CmdletBinding()]
param(
 [Parameter(Mandatory)][ValidatePattern('^[a-z0-9][a-z0-9-]{0,79}$')][string]$RunId,
 [ValidateSet('Plan','Build')][string]$Mode='Plan',
 [string]$SdkReturnPath,[string]$SdkReturnSha256,
 [string]$Python='C:/Users/yoiri/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe'
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. (Join-Path $taskRoot 'tools/ArtifactRetention/ArtifactStorage.ps1')
Assert-CadoryxDirectWorkAllowed $taskRoot
$storage=Assert-CadoryxArtifactStorage $taskRoot -DirectPhysical
$evidence=Join-Path $taskRoot ('.local/evidence/'+$RunId)
$preparation=Join-Path $evidence 'material-source-preparation.json'
$prep=Get-Content -LiteralPath $preparation -Raw|ConvertFrom-Json
$sourceVerification=& $Python -B (Join-Path $PSScriptRoot 'prepare_direct_material.py') verify --run-id $RunId
if($LASTEXITCODE -ne 0){throw 'Frozen material host inputs failed verification'}
if($Mode -ceq 'Plan'){
 @{runId=$RunId;parentRunId=$prep.parentRunId;projects=$prep.projects;configurations=@('Release','Debug');
   requires='Both actual parent regressions, fresh exact HostBuild SDK return, idle consumers';
   source=$prep.source;build=$prep.build;evidence=$evidence;originalCases=82;originalFrames=346;frameWidth=480;frameHeight=320;compilerStarted=$false;rendererStarted=$false;windowStarted=$false;AFComplete=$false}|ConvertTo-Json -Depth 5
 return
}
# This return is intentionally distinct from FullRegression, Provider or Window.
$parentPrep=Get-Content -LiteralPath $prep.parentPreparation.path -Raw|ConvertFrom-Json
$registry=Get-Content -LiteralPath (Join-Path $taskRoot ('.local/artifact-retention/runs/'+$RunId+'.json')) -Raw|ConvertFrom-Json
if($registry.state -cne 'Active'){throw 'A completed material host run is read-only; register a fresh active run before compiling'}
if(!$SdkReturnPath -or $SdkReturnSha256 -cnotmatch '^[0-9A-F]{64}$' -or
   (Get-FileHash -LiteralPath $SdkReturnPath).Hash -cne $SdkReturnSha256){throw 'A fresh exact SDK HostBuild return is required before any compiler work'}
$returned=Get-Content -LiteralPath $SdkReturnPath -Raw|ConvertFrom-Json
$grantPath=Join-Path $taskRoot '.local/sdk-coordination/analytic-owner-direct-g-grant.json'
$grant=Get-Content -LiteralPath $grantPath -Raw|ConvertFrom-Json
if($returned.state -cne 'EXPLICIT_TEMPORARY_RETURN_TO_CADORYX_CURRENT_CANDIDATE' -or
   $returned.rootRunId -cne $RunId -or $returned.grantId -cne $grant.id -or
   $returned.originalGrantSha256 -cne (Get-FileHash -LiteralPath $grantPath).Hash -or 'HostBuild' -cnotin $returned.rootStages -or
   $returned.sdkWillStartBuildNativeDesktop -isnot [bool] -or $returned.sdkWillStartBuildNativeDesktop -or
   $returned.requireExplicitReturnBeforeSdkResume -isnot [bool] -or !$returned.requireExplicitReturnBeforeSdkResume){throw 'SDK return does not authorize this exact host Build run'}
if(Test-Path -LiteralPath (Join-Path $taskRoot ('.local/sdk-coordination/'+$RunId+'-heavy-return.json'))){throw 'HostBuild lease was already returned'}
$jobs=@(Get-CimInstance Win32_Process|Where-Object {$_.Name -in @('dotnet.exe','testhost.exe','MSBuild.exe','csc.exe','VBCSCompiler.exe','cl.exe','link.exe','ninja.exe','vcpkg.exe','Cadoryx.wpf.exe')})
if($jobs.Count){throw 'Build/native/window consumers are active; host compilation must wait'}
$parentText=& $Python -B (Join-Path $PSScriptRoot 'audit_direct_candidate.py') --run-id $prep.parentRunId
if($LASTEXITCODE -ne 0){throw 'Both actual complete parent regressions must pass before host compilation'}
$parentAudit=($parentText|Out-String)|ConvertFrom-Json
if($parentAudit.runId -cne $prep.parentRunId){throw 'Parent full audit identity differs'}
. (Join-Path $PSScriptRoot 'resolve-stable-dotnet.ps1')
$compiler=Resolve-FinalStableDotnet -TaskRoot $taskRoot -DirectPhysical
$stage=Join-Path $evidence 'HostBuild'
if(Test-Path -LiteralPath $stage){throw 'Preserve every previous host build, including failures; use a fresh run'}
$null=New-Item -ItemType Directory -Path $stage
function Save-NewJson([string]$Path,$Value){
 $stream=[IO.File]::Open($Path,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write)
 try{$bytes=[Text.Encoding]::UTF8.GetBytes(($Value|ConvertTo-Json -Depth 16));$stream.Write($bytes)}finally{$stream.Dispose()}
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
Save-NewJson (Join-Path $stage 'parent-audit.json') $parentAudit
[IO.File]::Copy($SdkReturnPath,(Join-Path $stage 'sdk-return.json'),$false)
$commands=[Collections.Generic.List[object]]::new();$hosts=[Collections.Generic.List[object]]::new()
$temporary=Join-Path $prep.build 'compiler-temp';$null=New-Item -ItemType Directory -Path $temporary -Force
function Invoke-HostCommand([string]$Label,[string[]]$Arguments){
 $stdout=Join-Path $stage ($Label+'.stdout.log');$stderr=Join-Path $stage ($Label+'.stderr.log')
 $info=[Diagnostics.ProcessStartInfo]::new($compiler.path)
 $info.WorkingDirectory=$prep.source;$info.UseShellExecute=$false;$info.CreateNoWindow=$true;$info.WindowStyle='Hidden'
 $info.RedirectStandardOutput=$true;$info.RedirectStandardError=$true
 $info.Environment['TEMP']=$temporary;$info.Environment['TMP']=$temporary;$info.Environment['DOTNET_CLI_UI_LANGUAGE']='en-US'
 $info.Environment['DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER']='1';$info.Environment['MSBUILDDISABLENODEREUSE']='1'
 foreach($argument in $Arguments){$info.ArgumentList.Add($argument)}
 $out=[IO.File]::Open($stdout,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
 $err=[IO.File]::Open($stderr,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
 $process=$null;$outTask=$null;$errTask=$null
 try{
  $process=[Diagnostics.Process]::Start($info)
  Save-NewJson (Join-Path $stage ($Label+'-start.json')) @{pid=$process.Id;coordinatorPid=$PID;arguments=$Arguments;startedUtc=[DateTime]::UtcNow.ToString('o')}
  Write-Output ('Starting '+$Label+' PID='+$process.Id)
  $outTask=$process.StandardOutput.BaseStream.CopyToAsync($out);$errTask=$process.StandardError.BaseStream.CopyToAsync($err)
  $process.WaitForExit();$exitCode=$process.ExitCode
 }finally{
  if($process -and !$process.HasExited){$process.Kill($true);$process.WaitForExit()}
  if($outTask){$null=$outTask.GetAwaiter().GetResult()};if($errTask){$null=$errTask.GetAwaiter().GetResult()}
  $out.Dispose();$err.Dispose();if($process){$process.Dispose()}
 }
 $row=@{label=$Label;exitCode=$exitCode;stdout=$stdout;stderr=$stderr;stdoutSha256=(Get-FileHash -LiteralPath $stdout).Hash;stderrSha256=(Get-FileHash -LiteralPath $stderr).Hash}
 Save-NewJson (Join-Path $stage ($Label+'-exit.json')) $row;$commands.Add($row)
 if($exitCode -ne 0){throw ('Host command failed: '+$Label)}
 if((Get-Content -LiteralPath $stdout -Raw)+(Get-Content -LiteralPath $stderr -Raw) -match '\b(?:warning|error)\s+(?:[A-Z]+\d+|:)'){throw 'Host compilation/restore emitted a warning or error'}
}
try{
 foreach($projectRow in $prep.projects.PSObject.Properties){
  $label=$projectRow.Name;$project=[IO.Path]::GetFullPath((Join-Path $prep.source $projectRow.Value))
  $lock=Join-Path ([IO.Path]::GetDirectoryName($project)) 'packages.lock.json'
  $release=@($prep.configurations|Where-Object configuration -ceq 'Release')
  if($release.Count -ne 1){throw 'Exact Release payload required for host restore'}
  $restore=@('restore',$project,'--configfile',$parentPrep.nugetConfig,'--artifacts-path',$prep.build,'--disable-build-servers','-p:RestorePackagesWithLockFile=true',('-p:CandidatePayload='+$release[0].app),('-p:ExpectedManifest='+$release[0].expectedManifest.path))
  if(Test-Path -LiteralPath $lock){$restore+='--locked-mode'}
  Invoke-HostCommand ($label+'-restore') $restore
  if(!(Test-Path -LiteralPath $lock)){throw 'A retained host package lock is required'}
  $lockHash=(Get-FileHash -LiteralPath $lock).Hash
  Invoke-HostCommand ($label+'-locked-restore') (@($restore|Where-Object {$_ -cne '--locked-mode'})+'--locked-mode')
  if((Get-FileHash -LiteralPath $lock).Hash -cne $lockHash){throw 'Host lock changed during locked restore'}
  foreach($config in @('Release','Debug')){
   $candidate=@($prep.configurations|Where-Object configuration -ceq $config)
   if($candidate.Count -ne 1){throw 'Exact parent configuration required'}
   $output=[IO.Path]::GetFullPath((Join-Path $prep.build ('hosts/'+$label+'/'+$config)))
   Invoke-HostCommand ($label+'-publish-'+$config) @('publish',$project,'-c',$config,'-o',$output,'--no-restore','--artifacts-path',$prep.build,'--disable-build-servers','-p:RestorePackagesWithLockFile=true','-p:UseSharedCompilation=false','-m:1',('-p:CandidatePayload='+$candidate[0].app),('-p:ExpectedManifest='+$candidate[0].expectedManifest.path))
   $payload=@(Get-BuiltPayload $output)
   $hosts.Add(@{label=$label;configuration=$config;project=$project;output=$output;candidate=$candidate[0].app;expectedManifest=$candidate[0].expectedManifest;lock=@{path=$lock;sha256=$lockHash};payload=$payload})
  }
 }
 $sourceVerification=& $Python -B (Join-Path $PSScriptRoot 'prepare_direct_material.py') verify --run-id $RunId
 if($LASTEXITCODE -ne 0){throw 'Parent or observer input drifted during host build'}
 Save-NewJson (Join-Path $stage 'summary.json') @{schema=1;runId=$RunId;parentRunId=$prep.parentRunId;preparationSha256=(Get-FileHash -LiteralPath $preparation).Hash;compiler=$compiler;sdkReturnSha256=$SdkReturnSha256;commands=$commands.ToArray();hosts=$hosts.ToArray();runner=@{path=$PSCommandPath;sha256=(Get-FileHash -LiteralPath $PSCommandPath).Hash};rendererStarted=$false;windowStarted=$false;AFComplete=$false}
}catch{
 Save-NewJson (Join-Path $stage 'failure.json') @{runId=$RunId;message=$_.Exception.Message;commands=$commands.ToArray();rendererStarted=$false;windowStarted=$false;AFComplete=$false}
 throw
}
