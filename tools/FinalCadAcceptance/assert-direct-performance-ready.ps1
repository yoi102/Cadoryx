# Physical G preflight only; dot-sourced by the maintained original benchmark.
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
foreach($taskId in @($ParentRunId,$ProviderRunId,$RunId)){
 if($taskId -cnotmatch '^[a-z0-9][a-z0-9-]{0,79}$'){throw 'Exact parent/provider/performance run IDs required'}
}
if(@($ParentRunId,$ProviderRunId,$RunId|Select-Object -Unique).Count -ne 3){throw 'Use three distinct run IDs'}
. (Join-Path $taskRoot 'tools/ArtifactRetention/ArtifactStorage.ps1')
Assert-CadoryxDirectWorkAllowed $taskRoot
$taskStorage=Assert-CadoryxArtifactStorage $taskRoot -DirectPhysical
$taskModelReceipt=Join-Path $taskStorage.Cache 'inputs/performance-original/input.json'
Assert-CadoryxOrdinaryAncestors ([IO.Path]::GetDirectoryName($taskModelReceipt))
if((Get-Item -LiteralPath $taskModelReceipt).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Model receipt links are not allowed'}
$taskModel=Get-Content -LiteralPath $taskModelReceipt -Raw|ConvertFrom-Json
$taskInput=Join-Path $taskStorage.Cache 'inputs/performance-original/MiniPC3.step'
Assert-CadoryxOrdinaryAncestors ([IO.Path]::GetDirectoryName($taskInput))
if((Get-Item -LiteralPath $taskInput).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Model input links are not allowed'}
$taskHash='F3773A7F37BD0CB8E717E4BE6F1070A72E5C6E7B2F36F26F9501183DF8C4C68E'
if($taskModel.input.path -ine $taskInput -or $taskModel.input.sha256 -cne $taskHash -or
   (Get-FileHash -LiteralPath $taskInput).Hash -cne $taskHash -or (Get-Item -LiteralPath $taskInput).Length -ne 88258425){throw 'Original exact persistent MiniPC3 required'}
if($Runs -ne 2 -or $Cycles -ne 20){throw 'Original two processes and twenty lifecycle cycles required'}
$taskDeadlineSeconds=if($taskPerformanceLabel -ceq 'direct'){1800}elseif($taskPerformanceLabel -ceq 'open'){900}else{throw 'Unknown performance route'}
$taskBaselinePath=Join-Path $taskRoot 'capability-evidence/diagnostics/af1080-final-ready/performance-freeze.json'
$taskBaseline=Get-Content -LiteralPath $taskBaselinePath -Raw|ConvertFrom-Json
if($taskBaseline.originalDirectRuns -ne 2 -or $taskBaseline.originalLifecycleCyclesPerRun -ne 20 -or
   $taskBaseline.targetMs -ne 6482 -or $taskBaseline.directTimeoutSeconds -ne 1800 -or
   $taskBaseline.productionOpenRuns -ne 2 -or $taskBaseline.productionOpenTimeoutSeconds -ne 900 -or
   $taskBaseline.expectedInstances -ne 4964 -or $taskBaseline.expectedGeometries -ne 1185 -or $taskBaseline.expectedSources -ne 1185 -or
   $taskBaseline.expectedImage.sha256 -cne '2E8022953A2D1D2118E6FBC4DDC8A964D7EEC1ACA8CA6B2AF055131595E63852' -or
   ($taskBaseline.expectedImage.size -join ',') -cne '788,411'){throw 'Original acceptance conditions changed'}
if($Mode -ceq 'Plan'){
 @{state='PHYSICAL_G_PERFORMANCE_PLAN_NOT_RUN';route=$taskPerformanceLabel;ParentRunId=$ParentRunId;ProviderRunId=$ProviderRunId;RunId=$RunId;
  input=$taskModel.input;runs=2;cycles=20;targetMs=6482;timeoutSeconds=$taskDeadlineSeconds;
  requires='Full parent audit, both original model terminal audits, fresh Performance SDK return and idle consumers';
  productionOpen='New maintained driver retains original counts/deadline/full PNG hash; old verifier and original PNG bytes not recovered';
  physicalDisplayLatency='NOT MEASURED';oldArtifactsAccessed=$false;AFComplete=$false}|ConvertTo-Json -Depth 6
 return
}
if(!$SdkReturnPath -or $SdkReturnSha256 -cnotmatch '^[0-9A-F]{64}$' -or
   (Get-FileHash -LiteralPath $SdkReturnPath).Hash -cne $SdkReturnSha256){throw 'Exact fresh SDK Performance return required'}
$taskReturned=Get-Content -LiteralPath $SdkReturnPath -Raw|ConvertFrom-Json
$taskGrantPath=Join-Path $taskRoot '.local/sdk-coordination/analytic-owner-direct-g-grant.json'
$taskGrant=Get-Content -LiteralPath $taskGrantPath -Raw|ConvertFrom-Json
if($taskReturned.state -cne 'EXPLICIT_TEMPORARY_RETURN_TO_CADORYX_CURRENT_CANDIDATE' -or
   $taskReturned.grantId -cne $taskGrant.id -or $taskReturned.originalGrantSha256 -cne (Get-FileHash -LiteralPath $taskGrantPath).Hash -or
   $taskReturned.rootRunId -cne $RunId -or 'Performance' -cnotin $taskReturned.rootStages -or
   $taskReturned.sdkWillStartBuildNativeDesktop -isnot [bool] -or $taskReturned.sdkWillStartBuildNativeDesktop -or
   $taskReturned.requireExplicitReturnBeforeSdkResume -isnot [bool] -or !$taskReturned.requireExplicitReturnBeforeSdkResume){throw 'SDK return does not authorize this performance run'}
if(Test-Path -LiteralPath (Join-Path $taskRoot ('.local/sdk-coordination/'+$RunId+'-heavy-return.json'))){throw 'Performance lease was already returned'}
$taskJobs=@(Get-CimInstance Win32_Process|Where-Object {$_.Name -in @('dotnet.exe','testhost.exe','MSBuild.exe','csc.exe','VBCSCompiler.exe','cl.exe','link.exe','ninja.exe','vcpkg.exe','Cadoryx.wpf.exe')})
if($taskJobs.Count){throw 'Actual build/native/model/application consumers active; do not measure performance'}
$taskDraft=Join-Path $taskRoot ('.local/evidence/'+$RunId)
$taskRegistry=Get-Content -LiteralPath (Join-Path $taskRoot ('.local/artifact-retention/runs/'+$RunId+'.json')) -Raw|ConvertFrom-Json
if($taskRegistry.id -cne $RunId -or $taskRegistry.root -ine $taskRoot -or $taskRegistry.state -cne 'Active' -or
   $taskRegistry.evidence -ine $taskDraft -or $taskRegistry.build -ine (Join-Path $taskStorage.Cache ('runs/'+$RunId+'/build'))){throw 'Register a fresh owned performance run'}
if(Test-Path -LiteralPath (Join-Path $taskDraft 'performance-start.json')){throw 'Preserve prior performance attempts'}
$taskPython='C:/Users/yoiri/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe'
$taskAuditText=& $taskPython -B (Join-Path $PSScriptRoot 'audit_direct_candidate.py') --run-id $ParentRunId
if($LASTEXITCODE -ne 0){throw 'Both actual complete parent regressions required'}
$taskAudit=($taskAuditText|Out-String)|ConvertFrom-Json
$taskProviderText=& $taskPython -B (Join-Path $PSScriptRoot 'audit_direct_provider.py') --run-id $ProviderRunId
if($LASTEXITCODE -ne 0){throw 'Actual raw provider terminal audits required'}
$taskProvider=($taskProviderText|Out-String)|ConvertFrom-Json
if($taskProvider.parentRunId -cne $ParentRunId -or ($taskProvider.scenarios.scenario -join ',') -cne 'drawing,workspace'){throw 'Both original model scenarios must belong to this exact parent'}
# Honest model failures remain failures; performance is an independent gate.
$taskConfig=@($taskAudit.configurations|Where-Object configuration -CEQ 'Release')
if($taskConfig.Count -ne 1){throw 'One audited Release application required'}
$taskCandidate=$taskConfig[0].appDirectory
$taskPrep=Get-Content -LiteralPath (Join-Path $taskRoot ('.local/evidence/'+$ParentRunId+'/preparation.json')) -Raw|ConvertFrom-Json
$taskPayload=@(Get-ChildItem -LiteralPath $taskCandidate -File -Recurse|ForEach-Object{
 Assert-CadoryxOrdinaryAncestors ([IO.Path]::GetDirectoryName($_.FullName))
 if($_.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Application payload links are not allowed'}
 @{path=[IO.Path]::GetRelativePath($taskCandidate,$_.FullName);sha256=(Get-FileHash -LiteralPath $_.FullName).Hash}
})
$taskNative=@($taskPrep.sdk.native.PSObject.Properties|ForEach-Object{@{name=$_.Name;sha256=$_.Value}})
if($taskNative.Count -ne 62){throw 'Exact native62 required'}
$taskFreeze=@{candidate=$taskCandidate;payload=$taskPayload;native=$taskNative}
. (Join-Path $PSScriptRoot 'resolve-stable-dotnet.ps1')
$taskCompiler=Resolve-FinalStableDotnet -TaskRoot $taskRoot -DirectPhysical
$env:DOTNET_ROOT=[IO.Path]::GetDirectoryName($taskCompiler.path)
$env:DOTNET_ROOT_X64=$env:DOTNET_ROOT
$taskTemporary=Join-Path $taskStorage.Cache ('persistent/'+$RunId+'/runtime-temp')
$null=New-Item -ItemType Directory -Path $taskTemporary -Force
$env:TEMP=$taskTemporary;$env:TMP=$taskTemporary
[IO.File]::Copy($SdkReturnPath,(Join-Path $taskDraft 'sdk-temporary-return.json'),$false)
$taskAuditText|Set-Content -LiteralPath (Join-Path $taskDraft 'parent-audit.json') -NoNewline
$taskProviderText|Set-Content -LiteralPath (Join-Path $taskDraft 'provider-audit.json') -NoNewline
@{runId=$RunId;parentRunId=$ParentRunId;providerRunId=$ProviderRunId;candidate=$taskCandidate;payload=$taskPayload;
 input=$taskModel.input;modelReceiptSha256=(Get-FileHash -LiteralPath $taskModelReceipt).Hash;sdkReturnSha256=$SdkReturnSha256;
 compiler=$taskCompiler;route=$taskPerformanceLabel;runs=2;cycles=20;targetMs=6482;timeoutSeconds=$taskDeadlineSeconds;native=$taskNative;
 acceptanceBaseline=@{path=$taskBaselinePath;sha256=(Get-FileHash -LiteralPath $taskBaselinePath).Hash};
 actualConsumersAtStart=$taskJobs.Count;providerAllPassed=$taskProvider.allPassed;desktopInputStarted=$false;
 runner=@{path=$taskRunnerPath;sha256=(Get-FileHash -LiteralPath $taskRunnerPath).Hash};
 preflight=@{path=$PSCommandPath;sha256=(Get-FileHash -LiteralPath $PSCommandPath).Hash};
 physicalDisplayLatency='NOT MEASURED';AFComplete=$false}|ConvertTo-Json -Depth 15|Set-Content -LiteralPath (Join-Path $taskDraft 'performance-start.json')
