#requires -Version 7.4
[CmdletBinding()]
param(
 [Parameter(Mandatory)][ValidatePattern('^[a-z0-9][a-z0-9-]{0,79}$')][string]$ParentRunId,
 [Parameter(Mandatory)][ValidatePattern('^[a-z0-9][a-z0-9-]{0,79}$')][string]$RunId,
 [ValidateSet('Plan','Run')][string]$Mode='Plan',
 [ValidateSet('drawing','workspace','both')][string]$Scenario='both',
 [string]$SdkReturnPath,[string]$SdkReturnSha256,
 [string]$Python='C:/Users/yoiri/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe'
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if($RunId -ceq $ParentRunId){throw 'Provider attempts need a distinct run ID'}
. (Join-Path $taskRoot 'tools/ArtifactRetention/ArtifactStorage.ps1')
Assert-CadoryxDirectWorkAllowed $taskRoot
$storage=Assert-CadoryxArtifactStorage $taskRoot -DirectPhysical
$parentEvidence=Join-Path $taskRoot ('.local/evidence/'+$ParentRunId)
$prep=Get-Content -LiteralPath (Join-Path $parentEvidence 'preparation.json') -Raw|ConvertFrom-Json
if($prep.runId -cne $ParentRunId -or $prep.source -ine (Join-Path $storage.Cache ('inputs/'+$ParentRunId+'/source'))){throw 'Exact owned parent candidate required'}
$providerBase=Join-Path $prep.build 'bin/CadAgentWorkflowProbeRawTransport'
Assert-CadoryxOrdinaryAncestors $providerBase
$providers=@(Get-ChildItem -LiteralPath $providerBase -Directory|Where-Object {$_.Name -imatch '^release(?:_|$)' -and (Test-Path -LiteralPath (Join-Path $_.FullName 'CadAgentWorkflowProbe.dll'))})
if($providers.Count -ne 1){throw 'One actual frozen Release raw provider required'}
$provider=$providers[0].FullName
$scenarios=if($Scenario -ceq 'both'){@('drawing','workspace')}else{@($Scenario)}
$model='prism-ml/bonsai-27b';$variant='prism-ml/bonsai-27b@q1_0';$endpoint='http://127.0.0.1:15630/v1'
if($Mode -ceq 'Plan'){
 @{ParentRunId=$ParentRunId;RunId=$RunId;Provider=$provider;Scenarios=$scenarios;Model=$model;Variant=$variant;
  Endpoint=$endpoint;Context=8192;ToolRounds=16;PerTurnMinutes=4;RequiredTurnsEach=8;
  Requires='Complete independently audited parent and a fresh owned active provider run plus SDK Provider return';
  ModelRequested=$false;NativeStarted=$false;OldArtifactsAccessed=$false;AFComplete=$false}|ConvertTo-Json -Depth 4
 return
}
if(!$SdkReturnPath -or $SdkReturnSha256 -cnotmatch '^[0-9A-F]{64}$' -or
   (Get-FileHash -LiteralPath $SdkReturnPath).Hash -cne $SdkReturnSha256){throw 'Exact fresh SDK Provider return required'}
$returned=Get-Content -LiteralPath $SdkReturnPath -Raw|ConvertFrom-Json
$grantPath=Join-Path $taskRoot '.local/sdk-coordination/analytic-owner-direct-g-grant.json'
$grant=Get-Content -LiteralPath $grantPath -Raw|ConvertFrom-Json
if($returned.state -cne 'EXPLICIT_TEMPORARY_RETURN_TO_CADORYX_CURRENT_CANDIDATE' -or
   $returned.grantId -cne $grant.id -or $returned.originalGrantSha256 -cne (Get-FileHash -LiteralPath $grantPath).Hash -or
   $returned.rootRunId -cne $RunId -or 'Provider' -cnotin $returned.rootStages -or
   $returned.sdkWillStartBuildNativeDesktop -isnot [bool] -or $returned.sdkWillStartBuildNativeDesktop -or
   $returned.requireExplicitReturnBeforeSdkResume -isnot [bool] -or !$returned.requireExplicitReturnBeforeSdkResume){throw 'SDK return does not authorize this provider run'}
if(Test-Path -LiteralPath (Join-Path $taskRoot ('.local/sdk-coordination/'+$RunId+'-heavy-return.json'))){throw 'Provider lease was already returned'}
$registry=Get-Content -LiteralPath (Join-Path $taskRoot ('.local/artifact-retention/runs/'+$RunId+'.json')) -Raw|ConvertFrom-Json
$evidence=Join-Path $taskRoot ('.local/evidence/'+$RunId)
if($registry.id -cne $RunId -or $registry.root -ine $taskRoot -or $registry.state -cne 'Active' -or
   $registry.evidence -ine $evidence -or $registry.build -ine (Join-Path $storage.Cache ('runs/'+$RunId+'/build'))){throw 'Register a fresh owned provider run first'}
if(Test-Path -LiteralPath (Join-Path $evidence 'provider-start.json')){throw 'Preserve every previous provider attempt'}
$jobs=@(Get-CimInstance Win32_Process|Where-Object {$_.Name -in @('dotnet.exe','testhost.exe','MSBuild.exe','csc.exe','VBCSCompiler.exe','cl.exe','link.exe','vcpkg.exe','Cadoryx.wpf.exe')})
if($jobs.Count){throw 'Native/build/application consumers remain active'}
function Save-NewJson([string]$Path,$Value){
 $stream=[IO.File]::Open($Path,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write)
 try{$bytes=[Text.Encoding]::UTF8.GetBytes(($Value|ConvertTo-Json -Depth 20));$stream.Write($bytes)}finally{$stream.Dispose()}
}
# A missing terminal cannot authorize model requests, even if builds/discovery passed.
$auditText=& $Python -B (Join-Path $PSScriptRoot 'audit_direct_candidate.py') --run-id $ParentRunId
if($LASTEXITCODE -ne 0){throw 'Both real complete parent regressions required before any model request'}
$audit=($auditText|Out-String)|ConvertFrom-Json
Save-NewJson (Join-Path $evidence 'parent-audit.json') $audit
[IO.File]::Copy($SdkReturnPath,(Join-Path $evidence 'sdk-temporary-return.json'),$false)
. (Join-Path $PSScriptRoot 'resolve-stable-dotnet.ps1')
$compiler=Resolve-FinalStableDotnet -TaskRoot $taskRoot -DirectPhysical
$app=$audit.configurations|Where-Object configuration -ceq 'Release'|Select-Object -ExpandProperty appDirectory
$shared=@(Get-ChildItem -LiteralPath $app -File -Filter 'Cadoryx*.dll'|Where-Object {Test-Path -LiteralPath (Join-Path $provider $_.Name)})
if($shared.Count -lt 16){throw 'Complete provider/application shared payload required'}
foreach($file in $shared){if((Get-FileHash -LiteralPath $file.FullName).Hash -cne (Get-FileHash -LiteralPath (Join-Path $provider $file.Name)).Hash){throw 'Provider and actual WPF application differ'}}
foreach($kind in @('managed','native')){
 $folder=if($kind -ceq 'native'){Join-Path $provider 'occt'}else{$provider}
 Assert-CadoryxOrdinaryAncestors $folder
 $expected=$prep.sdk.$kind
 $files=@(Get-ChildItem -LiteralPath $folder -File -Filter $(if($kind -ceq 'native'){'*.dll'}else{'OcctSharp*.dll'}))
 if($files.Count -ne @($expected.PSObject.Properties).Count){throw 'Provider SDK closure differs'}
 foreach($file in $files){if($file.Name -cnotin $expected.PSObject.Properties.Name -or (Get-FileHash -LiteralPath $file.FullName).Hash -cne $expected.($file.Name)){throw 'Provider SDK byte mismatch'}}
}
$payload=@(Get-ChildItem -LiteralPath $provider -File -Recurse|ForEach-Object {
 Assert-CadoryxOrdinaryAncestors ([IO.Path]::GetDirectoryName($_.FullName))
 if($_.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Provider payload links are not allowed'}
 @{path=$_.FullName;sha256=(Get-FileHash -LiteralPath $_.FullName).Hash}
})
$lms=Join-Path $env:USERPROFILE '.lmstudio/bin/lms.exe'
$loaded=(& $lms ps --json|Out-String)|ConvertFrom-Json
if($LASTEXITCODE -ne 0){throw 'Could not read original local model state'}
$selected=@($loaded|Where-Object identifier -CEQ $model)
if($selected.Count -ne 1 -or $selected[0].contextLength -ne 8192 -or $selected[0].selectedVariant -cne $variant){throw 'Original exact loaded model/variant/8192 context required; no substitution'}
$server=(& $lms server status --json|Out-String)|ConvertFrom-Json
if($LASTEXITCODE -ne 0 -or !$server.running -or $server.port -ne 15630){throw 'Original local model endpoint required'}
Save-NewJson (Join-Path $evidence 'provider-start.json') @{runId=$RunId;parentRunId=$ParentRunId;provider=$provider;
 payload=$payload;scenarios=$scenarios;actualModel=$selected[0];endpoint=$endpoint;compiler=$compiler;
 context=8192;toolRounds=16;perTurnMinutes=4;originalPromptsAndAssertionsChanged=$false;sdkReturnSha256=$SdkReturnSha256;
 parentAuditSha256=(Get-FileHash -LiteralPath (Join-Path $evidence 'parent-audit.json')).Hash;
 runner=@{path=$PSCommandPath;sha256=(Get-FileHash -LiteralPath $PSCommandPath).Hash};AFComplete=$false}
$terminals=[Collections.Generic.List[object]]::new()
foreach($case in $scenarios){
 foreach($file in $payload){if((Get-FileHash -LiteralPath $file.path).Hash -cne $file.sha256){throw 'Frozen provider changed between scenarios'}}
 $output=Join-Path $evidence ('provider-'+$case)
 if(Test-Path -LiteralPath $output){throw 'Original provider creates its own new output; preserve previous attempt'}
 $info=[Diagnostics.ProcessStartInfo]::new($compiler.path)
 $info.WorkingDirectory=$provider;$info.UseShellExecute=$false;$info.CreateNoWindow=$true;$info.WindowStyle='Hidden'
 $info.RedirectStandardOutput=$true;$info.RedirectStandardError=$true
 $temporary=Join-Path $storage.Cache ('persistent/'+$RunId+'/provider-temp')
 $null=New-Item -ItemType Directory -Path $temporary -Force
 $info.Environment['TEMP']=$temporary;$info.Environment['TMP']=$temporary
 foreach($arg in @((Join-Path $provider 'CadAgentWorkflowProbe.dll'),'--provider','lmstudio','--endpoint',$endpoint,'--model',$model,'--scenario',$case,'--output',$output)){$info.ArgumentList.Add($arg)}
 $stdout=Join-Path $evidence ($case+'.stdout.log');$stderr=Join-Path $evidence ($case+'.stderr.log')
 $out=[IO.File]::Open($stdout,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
 $err=[IO.File]::Open($stderr,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
 $process=$null;$outTask=$null;$errTask=$null;$binding=Join-Path $evidence ($case+'-actual-native.json')
 try{
  $process=[Diagnostics.Process]::Start($info)
  Save-NewJson (Join-Path $evidence ($case+'-start.json')) @{pid=$process.Id;coordinatorPid=$PID;startedUtc=[DateTime]::UtcNow.ToString('o');arguments=@($info.ArgumentList);providerStartSha256=(Get-FileHash -LiteralPath (Join-Path $evidence 'provider-start.json')).Hash}
  Write-Output ("Original provider $case PID="+$process.Id+'; eight turns,8192/16/4min; no desktop input')
  $outTask=$process.StandardOutput.BaseStream.CopyToAsync($out);$errTask=$process.StandardError.BaseStream.CopyToAsync($err)
  while(!$process.WaitForExit(250)){
   if(!(Test-Path -LiteralPath $binding)){
    $live=Get-Process -Id $process.Id -ErrorAction Stop
    $modules=@($live.Modules|Where-Object {$prep.sdk.native.PSObject.Properties.Name -icontains $_.ModuleName})
    if($modules.Count -eq 62){
     $rows=@(foreach($module in $modules){
      $hash=(Get-FileHash -LiteralPath $module.FileName).Hash
      if($hash -cne $prep.sdk.native.($module.ModuleName) -or [IO.Path]::GetDirectoryName($module.FileName) -ine (Join-Path $provider 'occt')){throw 'Actual model native module escaped its selected payload'}
      @{name=$module.ModuleName;path=$module.FileName;sha256=$hash}
     })
     Save-NewJson $binding @{pid=$process.Id;observed=62;modules=$rows;observedUtc=[DateTime]::UtcNow.ToString('o')}
    }
   }
  }
  $exit=$process.ExitCode
 }finally{
  if($process -and !$process.HasExited){$process.Kill($true);$process.WaitForExit()}
  if($outTask){$null=$outTask.GetAwaiter().GetResult()};if($errTask){$null=$errTask.GetAwaiter().GetResult()}
  $out.Dispose();$err.Dispose();if($process){$process.Dispose()}
 }
 $resultPath=Join-Path $output 'result.json'
 $row=@{scenario=$case;exitCode=$exit;output=$output;binding=$binding;result=$resultPath;
  stdout=$stdout;stderr=$stderr;stdoutSha256=(Get-FileHash -LiteralPath $stdout).Hash;stderrSha256=(Get-FileHash -LiteralPath $stderr).Hash;
  finishedUtc=[DateTime]::UtcNow.ToString('o');context=8192;toolRounds=16;perTurnMinutes=4;
  evidenceComplete=((Test-Path -LiteralPath $resultPath) -and (Test-Path -LiteralPath $binding));AFComplete=$false}
 Save-NewJson (Join-Path $evidence ($case+'-exit.json')) $row;$terminals.Add($row)
 Get-Content -LiteralPath $stdout -Tail 4
 # A real FAIL still allows the independent second scenario, but is never accepted.
 if(!$row.evidenceComplete){Write-Output "Provider $case lacks complete result/native evidence; retained as unverified and continuing the independent scenario";continue}
 $result=Get-Content -LiteralPath $resultPath -Raw|ConvertFrom-Json
 if($result.scenario -cne $case -or $result.provider -cne 'lmstudio' -or $result.model -cne $model -or $result.endpoint -cne $endpoint -or
    !$result.actualProductionTools -or $result.assetsAfterClose -ne 0 -or
    $exit -ne $(if($result.passed){0}else{1})){throw 'Original result/process/asset identity differs'}
 if($result.passed -and ($result.turns.Count -ne 8 -or $null -ne $result.failure)){throw 'A partial workflow cannot become PASS'}
}
Save-NewJson (Join-Path $evidence 'provider-terminal.json') @{runId=$RunId;parentRunId=$ParentRunId;scenarios=$terminals.ToArray();
 actualModel=$selected[0];allPassed=($terminals.Count -eq $scenarios.Count -and @($terminals|Where-Object {$_.exitCode -ne 0 -or !$_.evidenceComplete}).Count -eq 0);desktopInputStarted=$false;AFComplete=$false}
