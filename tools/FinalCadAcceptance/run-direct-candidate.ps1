#requires -Version 7.4
[CmdletBinding()]
param(
 [Parameter(Mandatory)][ValidatePattern('^[a-z0-9][a-z0-9-]{0,79}$')][string]$RunId,
 [ValidateSet('Plan','Build','Discover','Focused','FullRegression')][string]$Mode='Plan',
 [string]$SdkReturnPath,[string]$SdkReturnSha256,
 [string]$RootTakeoverPath,[string]$RootTakeoverSha256,
 [string[]]$PreserveUserDesktopPaths=@(),
 [string]$Python='C:/Users/yoiri/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe'
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. (Join-Path $taskRoot 'tools/ArtifactRetention/ArtifactStorage.ps1')
Assert-CadoryxDirectWorkAllowed $taskRoot
$storage=Assert-CadoryxArtifactStorage $taskRoot -DirectPhysical
$evidence=Join-Path $taskRoot ('.local/evidence/'+$RunId)
$preparation=Join-Path $evidence 'preparation.json'
$prep=Get-Content -Raw -LiteralPath $preparation | ConvertFrom-Json
$source=Join-Path $storage.Cache ('inputs/'+$RunId+'/source')
$build=Join-Path $storage.Cache ('runs/'+$RunId+'/build')
$registry=Get-Content -Raw -LiteralPath (Join-Path $taskRoot ('.local/artifact-retention/runs/'+$RunId+'.json')) | ConvertFrom-Json
if($prep.schema -ne 1 -or $prep.runId -cne $RunId -or $prep.source -ine $source -or $prep.build -ine $build -or
   $registry.state -cne 'Active' -or $registry.build -ine $build -or $prep.projects.Count -ne 54){throw 'Owned active current54 candidate required'}
Assert-CadoryxOrdinaryAncestors $source
Assert-CadoryxOrdinaryAncestors $build
if($Mode -ceq 'Plan'){
 [pscustomobject]@{RunId=$RunId;Source=$source;Build=$build;Evidence=$evidence;Projects=54;
  Stages=@('Build: locked restore, application and all54 Release/Debug','Discover: exact two discoveries and SDK payload checks','Focused: frozen F protocol/agent scope Release/Debug, not full regression','FullRegression: current discovery minus exact user-deferred24, actual native modules');
  RequiredReturnState='EXPLICIT_TEMPORARY_RETURN_TO_CADORYX_CURRENT_CANDIDATE';
  RequiredReturnFields=@('grantId','originalGrantSha256','rootRunId','rootStages','sdkWillStartBuildNativeDesktop=false','requireExplicitReturnBeforeSdkResume=true');
  CompilerStarted=$false;OldArtifactsAccessed=$false;AFComplete=$false}|ConvertTo-Json -Depth 5
 return
}

if($RootTakeoverPath){
 if($SdkReturnPath -or $SdkReturnSha256){throw 'Choose one resource handoff type'}
 if(Test-Path -LiteralPath ([IO.Path]::ChangeExtension($RootTakeoverPath,'.returned.json'))){throw 'Root takeover was already returned; obtain a fresh handoff'}
 if($RootTakeoverSha256 -cnotmatch '^[0-9A-F]{64}$' -or
    (Get-FileHash -LiteralPath $RootTakeoverPath).Hash -cne $RootTakeoverSha256){throw 'Exact current root takeover required'}
 $takeover=Get-Content -LiteralPath $RootTakeoverPath -Raw|ConvertFrom-Json
 if($takeover.heavyOwner -cne 'root' -or $takeover.sdkBuildAllowed -isnot [bool] -or $takeover.sdkBuildAllowed -or
    (Get-FileHash -LiteralPath $takeover.sdkTerminal.path).Hash -cne $takeover.sdkTerminal.sha256){throw 'SDK resource terminal/root ownership differs'}
 $SdkReturnSha256=$RootTakeoverSha256
}else{
# A past narrow reader return must never authorize a full build/runtime run.
if(!$SdkReturnPath -or $SdkReturnSha256 -cnotmatch '^[0-9A-F]{64}$'){throw 'An explicit current-run SDK return and exact SHA256 are required before any compiler/native work'}
if((Get-FileHash -LiteralPath $SdkReturnPath).Hash -cne $SdkReturnSha256){throw 'SDK return bytes changed'}
$returned=Get-Content -Raw -LiteralPath $SdkReturnPath | ConvertFrom-Json
$grantPath=Join-Path $taskRoot '.local/sdk-coordination/analytic-owner-direct-g-grant.json'
$grant=Get-Content -Raw -LiteralPath $grantPath | ConvertFrom-Json
if($returned.state -cne 'EXPLICIT_TEMPORARY_RETURN_TO_CADORYX_CURRENT_CANDIDATE' -or
   $returned.grantId -cne $grant.id -or $returned.originalGrantSha256 -cne (Get-FileHash -LiteralPath $grantPath).Hash -or
   $returned.rootRunId -cne $RunId -or $Mode -cnotin $returned.rootStages -or
   $returned.sdkWillStartBuildNativeDesktop -isnot [bool] -or $returned.sdkWillStartBuildNativeDesktop -or
   $returned.requireExplicitReturnBeforeSdkResume -isnot [bool] -or !$returned.requireExplicitReturnBeforeSdkResume){throw 'SDK has not returned this exact run/stage scope'}
if(Test-Path -LiteralPath (Join-Path $taskRoot ('.local/sdk-coordination/'+$RunId+'-heavy-return.json'))){throw 'This run lease was already returned to SDK; request a fresh run instead of reusing a stale return'}
$jobs=@(Get-CimInstance Win32_Process | Where-Object {$_.Name -in @('dotnet.exe','testhost.exe','MSBuild.exe','cl.exe','link.exe','ninja.exe','vcpkg.exe','Cadoryx.wpf.exe')})
if($jobs.Count){throw 'Build/native/application consumers are active; do not overlap the SDK lane'}
}
function Assert-FunctionalLane {
 if($RootTakeoverPath){
  if(Test-Path -LiteralPath ([IO.Path]::ChangeExtension($RootTakeoverPath,'.returned.json'))){throw 'Root takeover was already returned; obtain a fresh handoff'}
  if((Get-FileHash -LiteralPath $RootTakeoverPath).Hash -cne $RootTakeoverSha256 -or
     (Get-FileHash -LiteralPath $takeover.sdkTerminal.path).Hash -cne $takeover.sdkTerminal.sha256){throw 'Resource handoff changed'}
 }
 $all=@(Get-CimInstance Win32_Process)
 $heavy=@($all|Where-Object {$_.Name -in @('dotnet.exe','testhost.exe','cl.exe','link.exe','ninja.exe','vcpkg.exe') -or $_.Name -imatch '^occtsharp.*\.exe$'})
 if($heavy.Count){throw 'Another build/native consumer is active'}
 $observed=[Collections.Generic.List[object]]::new()
 foreach($app in @($all|Where-Object Name -EQ 'Cadoryx.wpf.exe')){
  if(!$RootTakeoverPath -or !$app.ExecutablePath -or $app.ExecutablePath -inotin $PreserveUserDesktopPaths){throw 'Uncoordinated desktop consumer'}
  if($app.ExecutablePath.StartsWith($build+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Cannot rebuild a live desktop candidate'}
  $observed.Add(@{pid=$app.ProcessId;path=$app.ExecutablePath;sha256=(Get-FileHash -LiteralPath $app.ExecutablePath).Hash;noInput=$true})
 }
 $nodes=@($all|Where-Object Name -EQ 'MSBuild.exe');$before=@{}
 foreach($node in $nodes){
  $owner=@($all|Where-Object ProcessId -EQ $node.ParentProcessId)
  if(!$RootTakeoverPath -or $node.CommandLine -notmatch '/nodemode:1 /nodeReuse:true' -or $owner.Count -ne 1 -or $owner[0].Name -cne 'devenv.exe'){throw 'Active or uncoordinated MSBuild consumer'}
  $before[$node.ProcessId]=(Get-Process -Id $node.ProcessId).TotalProcessorTime.Ticks
 }
 if($nodes.Count){Start-Sleep -Milliseconds 1000}
 foreach($node in $nodes){
  $process=Get-Process -Id $node.ProcessId -ErrorAction SilentlyContinue
  if($process){
   $delta=$process.TotalProcessorTime.Ticks-$before[$node.ProcessId]
   if($delta -ne 0){throw 'IDE build node is doing work'}
   $observed.Add(@{pid=$node.ProcessId;idleIdeNode=$true;cpuTickDelta=$delta})
  }
 }
 return $observed.ToArray()
}
$null=Assert-FunctionalLane
& $Python -B (Join-Path $PSScriptRoot 'prepare_direct_candidate.py') verify --run-id $RunId
if($LASTEXITCODE -ne 0){throw 'Frozen direct candidate inputs failed verification'}
. (Join-Path $PSScriptRoot 'resolve-stable-dotnet.ps1')
$compiler=Resolve-FinalStableDotnet -TaskRoot $taskRoot -DirectPhysical
$stage=Join-Path $evidence $Mode
if(Test-Path -LiteralPath $stage){throw 'Preserve every prior stage, including failed attempts; use a fresh run'}
$null=New-Item -ItemType Directory -Path $stage
$env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER='1';$env:MSBUILDDISABLENODEREUSE='1';$env:DOTNET_CLI_UI_LANGUAGE='en-US'
$common=@('--artifacts-path',$build,('-p:RawProgramSource='+$prep.rawProgramSource),('-p:SourceRevisionId='+$prep.baseHead))
$commands=[Collections.Generic.List[object]]::new()

function Save-NewJson([string]$Path,$Value){
 $stream=[IO.File]::Open($Path,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write)
 try{$bytes=[Text.Encoding]::UTF8.GetBytes(($Value|ConvertTo-Json -Depth 16));$stream.Write($bytes)}finally{$stream.Dispose()}
}
function Find-Output([string]$Project,[string]$Configuration,[string]$RequiredFile){
 $base=Join-Path $build ('bin/'+$Project)
 $rows=@(Get-ChildItem -LiteralPath $base -Directory | Where-Object {$_.Name -imatch ('^'+$Configuration+'(?:_|$)') -and (Test-Path -LiteralPath (Join-Path $_.FullName $RequiredFile))})
 if($rows.Count -ne 1){throw "A single actual $Configuration output for $Project is required"}
 return $rows[0].FullName
}
function Save-NativeObservation([string]$TestDirectory,[string]$Output){
 if(Test-Path -LiteralPath $Output){return}
 foreach($candidate in @(Get-Process testhost -ErrorAction SilentlyContinue)){
  if($candidate.Path -ine (Join-Path $TestDirectory 'testhost.exe')){continue}
  $modules=@($candidate.Modules|Where-Object {$prep.sdk.native.PSObject.Properties.Name -icontains $_.ModuleName})
  if($modules.Count -ne $prep.sdk.counts.native){continue}
  $rows=@(foreach($module in $modules){
   $hash=(Get-FileHash -LiteralPath $module.FileName).Hash
   if($hash -cne $prep.sdk.native.($module.ModuleName) -or [IO.Path]::GetDirectoryName($module.FileName) -ine (Join-Path $TestDirectory 'occt')){throw 'Actual native module has an unexpected path/hash'}
   @{name=$module.ModuleName;path=$module.FileName;sha256=$hash}
  })
  Save-NewJson $Output @{pid=$candidate.Id;modules=$rows;observed=$rows.Count;scope='Actual loaded modules, checked against complete independently retained exact91 manifest'}
 }
}
function Invoke-CommandStage([string]$Label,[string[]]$Arguments,[string]$TestDirectory=''){
 $lane=@(Assert-FunctionalLane)
 $stdout=Join-Path $stage ($Label+'.stdout.log');$stderr=Join-Path $stage ($Label+'.stderr.log')
 $info=[Diagnostics.ProcessStartInfo]::new($compiler.path)
 $info.WorkingDirectory=$source;$info.UseShellExecute=$false;$info.CreateNoWindow=$true;$info.WindowStyle='Hidden'
 $info.RedirectStandardOutput=$true;$info.RedirectStandardError=$true
 foreach($arg in $Arguments){$info.ArgumentList.Add($arg)}
 $temporary=if($TestDirectory){Join-Path $storage.Cache ('persistent/'+$RunId+'/test-temp')}else{Join-Path $build 'compiler-temp'}
 $null=New-Item -ItemType Directory -Path $temporary -Force
 $info.Environment['TEMP']=$temporary;$info.Environment['TMP']=$temporary
 if($TestDirectory){
  $info.Environment['CADORYX_FROM_PRODUCT_ARTIFACTS']=Join-Path $stage ($Label+'-from-product')
  $info.Environment['CADORYX_CURVED_EXCHANGE_EVIDENCE_ROOT']=Join-Path $stage ($Label+'-curved-exchange')
  $info.Environment['CADORYX_FROM_PRODUCT_EXPECTED_PAYLOAD']=Join-Path $stage 'qualified91-consumer-input.json'
 }
 $out=[IO.File]::Open($stdout,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
 $err=[IO.File]::Open($stderr,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
 $process=$null;$outTask=$null;$errTask=$null
 try{
  $process=[Diagnostics.Process]::Start($info)
  Save-NewJson (Join-Path $stage ($Label+'-start.json')) @{pid=$process.Id;coordinatorPid=$PID;arguments=$Arguments;compiler=$compiler;startedUtc=[DateTime]::UtcNow.ToString('o');independentConsumers=$lane;functionalOnly=$true;exclusivePerformance=$false;desktopAcceptance=$false}
  Write-Output ("Starting $Label PID="+$process.Id)
  $outTask=$process.StandardOutput.BaseStream.CopyToAsync($out);$errTask=$process.StandardError.BaseStream.CopyToAsync($err)
  while(!$process.WaitForExit(250)){
   if($TestDirectory){Save-NativeObservation $TestDirectory (Join-Path $stage ($Label+'-actual-native.json'))}
  }
  $exit=$process.ExitCode
 }finally{
  if($process -and !$process.HasExited){$process.Kill($true);$process.WaitForExit()}
  if($outTask){$null=$outTask.GetAwaiter().GetResult()};if($errTask){$null=$errTask.GetAwaiter().GetResult()}
  $out.Dispose();$err.Dispose();if($process){$process.Dispose()}
 }
 $row=@{label=$Label;exitCode=$exit;stdout=$stdout;stderr=$stderr;stdoutSha256=(Get-FileHash -LiteralPath $stdout).Hash;stderrSha256=(Get-FileHash -LiteralPath $stderr).Hash;finishedUtc=[DateTime]::UtcNow.ToString('o')}
 Save-NewJson (Join-Path $stage ($Label+'-exit.json')) $row;$commands.Add($row)
 Get-Content -LiteralPath $stdout -Tail 5
 if($exit -ne 0){throw "Stage failed: $Label; original outputs retained"}
 if($Label -like '*build*'){
  $log=Get-Content -LiteralPath $stdout -Raw
  if($log -notmatch '0 Warning\(s\)' -or $log -notmatch '0 Error\(s\)'){throw 'Zero compiler warnings/errors required'}
 }
}
function Confirm-Payload([string]$Directory){
 foreach($kind in @('managed','native')){
  $base=if($kind -ceq 'native'){Join-Path $Directory 'occt'}else{$Directory}
  $files=@(Get-ChildItem -LiteralPath $base -File -Filter $(if($kind -ceq 'native'){'*.dll'}else{'OcctSharp*.dll'}))
  $expected=$prep.sdk.$kind
  if($files.Count -ne @($expected.PSObject.Properties).Count){throw 'Complete disk SDK payload inventory differs'}
  foreach($file in $files){if($file.Name -cnotin $expected.PSObject.Properties.Name -or (Get-FileHash -LiteralPath $file.FullName).Hash -cne $expected.($file.Name)){throw 'Disk SDK payload differs from qualified91 packages'}}
 }
}
function Require-PriorStage([string]$Name,[string[]]$Labels){
 $path=Join-Path $evidence ($Name+'/summary.json')
 $previous=Get-Content -LiteralPath $path -Raw|ConvertFrom-Json
 if($previous.runId -cne $RunId -or $previous.mode -cne $Name -or
    $previous.preparationSha256 -cne (Get-FileHash -LiteralPath $preparation).Hash -or
    $previous.compiler.sha256 -cne $compiler.sha256 -or $previous.commands.Count -ne $Labels.Count -or
    @(Compare-Object ($previous.commands.label|Sort-Object) ($Labels|Sort-Object)).Count){throw 'Prior complete stage scope differs'}
 foreach($row in $previous.commands){
  if($row.exitCode -ne 0 -or (Get-FileHash -LiteralPath $row.stdout).Hash -cne $row.stdoutSha256 -or
     (Get-FileHash -LiteralPath $row.stderr).Hash -cne $row.stderrSha256){throw 'Prior actual stage results changed or failed'}
 }
}
try{
 switch($Mode){
  'Build'{
   Invoke-CommandStage 'restore-locked' (@('restore','DirectAllProjects.slnx','--locked-mode','--configfile',$prep.nugetConfig,'--disable-build-servers')+$common)
   foreach($config in @('Release','Debug')){
    Invoke-CommandStage ('core-build-'+$config) (@('build','Cadoryx.slnx','-c',$config,'--no-restore','--disable-build-servers','-p:UseSharedCompilation=false','-m:1')+$common)
    $app=Find-Output 'Cadoryx.wpf' $config 'Cadoryx.wpf.exe'
    Invoke-CommandStage ('all54-build-'+$config) (@('build','DirectAllProjects.slnx','-c',$config,'--no-restore','--disable-build-servers','-p:UseSharedCompilation=false','-m:1',('-p:FrozenCadoryx='+$app))+$common)
   }
  }
  'Discover'{
   Require-PriorStage 'Build' @('restore-locked','core-build-Release','all54-build-Release','core-build-Debug','all54-build-Debug')
   . (Join-Path $taskRoot 'tools/CurrentCadCandidate/deferred-step-filter.ps1')
   $namesBefore=$null
   foreach($config in @('Release','Debug')){
    $tests=Find-Output 'Cadoryx.Tests' $config 'Cadoryx.Tests.dll';$app=Find-Output 'Cadoryx.wpf' $config 'Cadoryx.wpf.exe'
    Confirm-Payload $tests;Confirm-Payload $app
    $shared=@(Get-ChildItem -LiteralPath $app -File -Filter 'Cadoryx*.dll'|Where-Object {Test-Path -LiteralPath (Join-Path $tests $_.Name)})
    if($shared.Count -lt 16){throw 'Complete shared production managed payload is missing'}
    foreach($file in $shared){if((Get-FileHash -LiteralPath $file.FullName).Hash -cne (Get-FileHash -LiteralPath (Join-Path $tests $file.Name)).Hash){throw 'Actual app/test shared managed assemblies differ'}}
    Invoke-CommandStage ('discovery-'+$config) @('vstest',(Join-Path $tests 'Cadoryx.Tests.dll'),'/ListTests')
    $names=@(Get-Content -LiteralPath (Join-Path $stage ('discovery-'+$config+'.stdout.log'))|ForEach-Object {$_.Trim()}|Where-Object {$_.StartsWith('Cadoryx.Tests.',[StringComparison]::Ordinal)})
    if(!$names.Count){throw 'Actual test discovery is empty'}
    $filter=New-CadDeferredStepFilter -TaskRoot $taskRoot -DiscoveredNames $names
    if($null -ne $namesBefore -and @(Compare-Object ($namesBefore|Sort-Object) ($names|Sort-Object)).Count){throw 'Two configuration discoveries differ'}
    $namesBefore=$names
    Save-NewJson (Join-Path $stage ($config+'.json')) @{configuration=$config;testDirectory=$tests;appDirectory=$app;discoveredNames=$names;filter=$filter;assemblySha256=(Get-FileHash -LiteralPath (Join-Path $tests 'Cadoryx.Tests.dll')).Hash;expectedExecuted=$names.Count-24;deferredNotExecuted=24}
   }
  }
  'Focused'{
   Require-PriorStage 'Build' @('restore-locked','core-build-Release','all54-build-Release','core-build-Debug','all54-build-Debug')
   $classes=@(Get-Content -LiteralPath (Join-Path $source 'tools/FinalCadAcceptance/feedback-focused-classes.json') -Raw|ConvertFrom-Json)
   if($classes.Count -ne 20 -or @($classes|Sort-Object -Unique).Count -ne 20 -or @($classes|Where-Object {$_ -cnotmatch '^[A-Za-z]+Tests$'}).Count){throw 'Exact frozen F focused class scope required'}
   $filter=($classes|ForEach-Object {'FullyQualifiedName~Cadoryx.Tests.'+$_+'.'}) -join '|'
   foreach($config in @('Release','Debug')){
    $tests=Find-Output 'Cadoryx.Tests' $config 'Cadoryx.Tests.dll';$app=Find-Output 'Cadoryx.wpf' $config 'Cadoryx.wpf.exe'
    Confirm-Payload $tests;Confirm-Payload $app
    $shared=@(Get-ChildItem -LiteralPath $app -File -Filter 'Cadoryx*.dll'|Where-Object {Test-Path -LiteralPath (Join-Path $tests $_.Name)})
    if($shared.Count -lt 16){throw 'Focused app/test shared production payload is incomplete'}
    foreach($file in $shared){if((Get-FileHash -LiteralPath $file.FullName).Hash -cne (Get-FileHash -LiteralPath (Join-Path $tests $file.Name)).Hash){throw 'Focused app/test shared managed assemblies differ'}}
    Invoke-CommandStage ('focused-discovery-'+$config) @('vstest',(Join-Path $tests 'Cadoryx.Tests.dll'),'/ListTests')
    $names=@(Get-Content -LiteralPath (Join-Path $stage ('focused-discovery-'+$config+'.stdout.log'))|ForEach-Object {$_.Trim()}|Where-Object {$name=$_;@($classes|Where-Object {$name.StartsWith('Cadoryx.Tests.'+$_+'.',[StringComparison]::Ordinal)}).Count -eq 1})
    foreach($class in $classes){if(!@($names|Where-Object {$_.StartsWith('Cadoryx.Tests.'+$class+'.',[StringComparison]::Ordinal)}).Count){throw 'A frozen focused class has no actual discovered cases'}}
    Save-NewJson (Join-Path $stage ($config+'.json')) @{configuration=$config;classes=$classes;discoveredNames=$names;filter=$filter;testDirectory=$tests;appDirectory=$app;sharedProductionDlls=$shared.Name;assemblySha256=(Get-FileHash -LiteralPath (Join-Path $tests 'Cadoryx.Tests.dll')).Hash;scope='F protocol/agent focused only; not full regression, original model acceptance or AF completion'}
    Invoke-CommandStage ('focused-'+$config) @('vstest',(Join-Path $tests 'Cadoryx.Tests.dll'),('/TestCaseFilter:'+$filter),'/Logger:console;verbosity=normal','/Logger:trx;LogFileName=runtime.trx',('/ResultsDirectory:'+(Join-Path $stage $config))) $tests
   }
  }
  'FullRegression'{
   Require-PriorStage 'Discover' @('discovery-Release','discovery-Debug')
   . (Join-Path $taskRoot 'tools/CurrentCadCandidate/deferred-step-filter.ps1')
   # Use the frozen application's received identity, including local development SDKs.
   $baseline=Get-Content -LiteralPath (Join-Path $source 'Cadoryx.wpf/runtime-baseline.json') -Raw|ConvertFrom-Json
   if($baseline.nativeSha256 -ine $prep.sdk.native.'OcctSharp.Native.dll'){throw 'Frozen baseline and received bridge differ'}
   Save-NewJson (Join-Path $stage 'qualified91-consumer-input.json') @{state='EXACT_LOCAL_PACKAGES_INDEPENDENTLY_RECEIVED_APPLICATION_NOT_RUN';nativeAbi=$baseline.nativeAbi;bridgeVersion=$baseline.bridgeVersion;native62=@($prep.sdk.native.PSObject.Properties|ForEach-Object {@{name=$_.Name;sha256=$_.Value}});managed13=@($prep.sdk.managed.PSObject.Properties|ForEach-Object {@{name=$_.Name;sha256=$_.Value}});scope='Exact received SDK identities from frozen preparation; this is not full SDK or application qualification';AFComplete=$false}
   foreach($config in @('Release','Debug')){
    $discovery=Get-Content -LiteralPath (Join-Path $evidence ('Discover/'+$config+'.json')) -Raw|ConvertFrom-Json
    $tests=$discovery.testDirectory;Confirm-Payload $tests
    if((Get-FileHash -LiteralPath (Join-Path $tests 'Cadoryx.Tests.dll')).Hash -cne $discovery.assemblySha256){throw 'Discovered test assembly changed'}
    $filter=New-CadDeferredStepFilter -TaskRoot $taskRoot -DiscoveredNames $discovery.discoveredNames
    $results=Join-Path $stage $config
    Invoke-CommandStage ('full-'+$config) @('vstest',(Join-Path $tests 'Cadoryx.Tests.dll'),('/TestCaseFilter:'+$filter),'/Logger:console;verbosity=normal','/Logger:trx;LogFileName=runtime.trx',('/ResultsDirectory:'+$results)) $tests
    if(!(Test-Path -LiteralPath (Join-Path $stage ('full-'+$config+'-actual-native.json')))){throw 'Full regression lacks actual native module evidence'}
    Assert-CadDeferredStepResults -TaskRoot $taskRoot -DiscoveredNames $discovery.discoveredNames -TrxPath (Join-Path $results 'runtime.trx') -ExitCode 0
   }
  }
 }
 & $Python -B (Join-Path $PSScriptRoot 'prepare_direct_candidate.py') verify --run-id $RunId
 if($LASTEXITCODE -ne 0){throw 'Source/recovery inputs drifted during execution'}
 Save-NewJson (Join-Path $stage 'summary.json') @{schema=1;runId=$RunId;mode=$Mode;commands=$commands.ToArray();compiler=$compiler;preparationSha256=(Get-FileHash -LiteralPath $preparation).Hash;sdkReturnSha256=$SdkReturnSha256;runtimeToolSource=@(@{path=$PSCommandPath;sha256=(Get-FileHash -LiteralPath $PSCommandPath).Hash});AFComplete=$false;windowModelPerformanceNotAccepted=$true}
}catch{
 Save-NewJson (Join-Path $stage 'failure.json') @{runId=$RunId;mode=$Mode;message=$_.Exception.Message;commands=$commands.ToArray();AFComplete=$false}
 throw
}
