[CmdletBinding()]
param([ValidateRange(1,100)][int]$CandidateIteration=1,[switch]$Focused,[switch]$RecoverInterruptedDebug)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. (Join-Path $PSScriptRoot 'resolve-stable-dotnet.ps1')
$taskCompiler=Resolve-FinalStableDotnet -TaskRoot $taskRoot
$taskStage=Join-Path $taskRoot ('artifacts/af-final87-'+$CandidateIteration)
. (Join-Path $taskRoot 'tools/CurrentCadCandidate/require-current-return.ps1')
Assert-CurrentSdkNativeReturn -TaskRoot $taskRoot
. (Join-Path $taskRoot 'tools/CurrentCadCandidate/deferred-step-filter.ps1')
. (Join-Path $taskRoot 'artifacts/assert-cad-native-consumers-idle-2.ps1')
. (Join-Path $taskRoot 'artifacts/a5-native-binding-helper-1.ps1')
$taskFreeze=Get-Content (Join-Path $taskStage 'freeze.json') -Raw|ConvertFrom-Json -DateKind String
$taskPreparationName=if($CandidateIteration -eq 1){'preparation2.json'}else{'preparation.json'}
$taskPreparation=Get-Content (Join-Path $taskStage $taskPreparationName) -Raw|ConvertFrom-Json -DateKind String
$taskSdk=Get-Content (Join-Path $taskStage 'sdk-reception.json') -Raw|ConvertFrom-Json -DateKind String
if((Get-FileHash (Join-Path $taskStage 'sdk-reception.json')).Hash -cne $taskPreparation.sdkReception.sha256){throw 'SDK reception changed after source preparation'}
if($taskFreeze.version -cne $taskSdk.version -or $taskFreeze.nativeAbi -cne $taskSdk.nativeAbi -or $taskFreeze.bridgeVersion -cne $taskSdk.bridgeVersion -or $taskFreeze.version -cnotin @('8.0.1-preview.87','8.0.1-preview.88','8.0.1-preview.89','8.0.1-preview.90','8.0.1-preview.91','8.0.1-preview.92') -or $taskFreeze.expectedTotal -ne $taskPreparation.expectedTotal -or $taskFreeze.expectedExecuted -ne ($taskFreeze.expectedTotal-24) -or $taskFreeze.deferredNames.Count -ne 24){throw 'Current exact SDK and application freeze required'}
$taskRecoverySame91=$taskFreeze.version -ceq '8.0.1-preview.91' -and $taskPreparation.recoveryPriorFreeze -and $taskPreparation.additionalRecoveryCaseCount -eq 7
if($taskFreeze.version -cin @('8.0.1-preview.89','8.0.1-preview.90','8.0.1-preview.91','8.0.1-preview.92') -and ((!$taskPreparation.sdkUpgradeFrom -and !$taskRecoverySame91) -or !$taskPreparation.additionalDiscovery)){throw 'Local89/90/91/92 requires exact preserved discovery and explicit prior freeze'}
if($taskRecoverySame91){
 if($taskFreeze.expectedTotal -ne 7365 -or $taskFreeze.expectedExecuted -ne 7341 -or !$taskPreparation.rawProjection.nativeReasoningCapabilityResponseCapture){throw 'Same91 recovery requires original7358 plus exact7 and capability recording'}
 if((Get-FileHash -LiteralPath (Join-Path $taskRoot $taskPreparation.recoveryPriorFreeze.path)).Hash -cne $taskPreparation.recoveryPriorFreeze.sha256){throw 'Recovery prior freeze changed'}
 if(!$taskPreparation.rawProjectionManifest -or (Get-FileHash -LiteralPath (Join-Path $taskRoot $taskPreparation.rawProjectionManifest.path)).Hash -cne $taskPreparation.rawProjectionManifest.sha256){throw 'Recovery raw projection manifest changed'}
}
if($taskFreeze.version -ceq '8.0.1-preview.90' -and ($taskSdk.state -cne 'FINAL90_EXACT_LOCAL_PACKAGES_INDEPENDENTLY_RECEIVED_APPLICATION_NOT_RUN' -or $taskSdk.nativeAbi -cne '1.122' -or $taskSdk.bridgeVersion -cne '0.137.0')){throw 'Local90 independent reception and exact ABI/bridge required'}
if($taskFreeze.version -ceq '8.0.1-preview.91' -and ($taskSdk.state -cne 'FINAL91_EXACT_LOCAL_PACKAGES_INDEPENDENTLY_RECEIVED_APPLICATION_NOT_RUN' -or $taskSdk.nativeAbi -cne '1.123' -or $taskSdk.bridgeVersion -cne '0.138.0')){throw 'Local91 independent reception and exact ABI/bridge required'}
if($taskFreeze.version -ceq '8.0.1-preview.92'){
 if($taskSdk.state -cne 'FINAL92_EXACT_LOCAL_PACKAGES_INDEPENDENTLY_RECEIVED_APPLICATION_NOT_RUN' -or $taskSdk.nativeAbi -cne '1.124' -or $taskSdk.bridgeVersion -cne '0.139.0'){throw 'Local92 independent reception and exact ABI/bridge required'}
 if(!$taskPreparation.rawProjectionManifest -or !$taskPreparation.rawProjection.nativeReasoningCapabilityResponseCapture -or !$taskPreparation.rawProjection.capabilityCaptureIssuesNoRequests){throw 'Local92 requires the original workflows with actual capability response recording'}
 if((Get-FileHash -LiteralPath (Join-Path $taskRoot $taskPreparation.rawProjectionManifest.path)).Hash -cne $taskPreparation.rawProjectionManifest.sha256){throw 'Raw projection manifest changed'}
}
if($taskFreeze.version -ceq '8.0.1-preview.88'){
 $taskFeedbackProof=$taskPreparation.feedbackPriorFreeze -and $taskPreparation.additionalFeedbackCaseCount -eq 6
 $taskGeneralProof=$taskPreparation.additionalDiscovery -and $taskPreparation.priorFreeze -and $taskPreparation.additionalNames.Count -eq 24 -and
  @($taskPreparation.additionalNames|Where-Object {$_ -cnotlike 'Cadoryx.Tests.GeneralFiniteSurfaceProductTests.*'}).Count -eq 0
 if(!$taskFeedbackProof -and !$taskGeneralProof){throw 'Final88 requires exact preserved feedback or General24 discovery proof'}
}
$taskRunLabel=if($Focused){'focused'}else{'full'}
if(Test-Path (Join-Path $taskStage ($taskRunLabel+'-both-exit.json'))){throw 'Preserve immutable runtime result'}
$taskRows=@()
$taskConfigurations=$taskFreeze.configurations
$taskAttempt=1
if($RecoverInterruptedDebug){
 if($Focused -or $CandidateIteration -ne 21){throw 'Recovery is limited to the observed candidate21 Debug interruption'}
 $taskInterruption=Join-Path $taskStage 'debug1-interruption.json'
 $taskInterrupted=Get-Content $taskInterruption -Raw|ConvertFrom-Json
 if($taskInterrupted.state -cne 'ORIGINAL_PROCESSES_AND_SESSION_MISSING_NO_TERMINAL' -or (Test-Path (Join-Path $taskStage 'full-debug-1/exit.json')) -or (Test-Path (Join-Path $taskStage 'full-debug-1/runtime.trx'))){throw 'Exact observed interruption required'}
 $taskRelease=Get-Content (Join-Path $taskStage 'full-release-1/exit.json') -Raw|ConvertFrom-Json
 if($taskRelease.exitCode -ne 0 -or !$taskRelease.actualNativeBinding){throw 'Completed original Release required'}
 $taskRows+=@($taskRelease)
 $taskConfigurations=@($taskFreeze.configurations|Where-Object configuration -CEQ 'Debug')
 $taskAttempt=2
}
foreach($taskConfig in $taskConfigurations){
 $taskUnrelated=@(Assert-CadNativeConsumersIdle)
 foreach($taskSource in $taskFreeze.candidateSource){if((Get-FileHash (Join-Path $taskFreeze.workspace $taskSource.path)).Hash -cne $taskSource.sha256){throw 'Frozen application input changed'}}
 foreach($taskFile in $taskConfig.payload){if((Get-FileHash (Join-Path $taskConfig.testDirectory $taskFile.path)).Hash -cne $taskFile.sha256){throw 'Frozen test payload changed'}}
 $taskFilter=New-CadDeferredStepFilter -TaskRoot $taskRoot -DiscoveredNames $taskConfig.discoveredNames
 $taskExpectedNames=@($taskConfig.discoveredNames | Where-Object {$_ -notin $taskFreeze.deferredNames})
 if($Focused){
  $taskClasses=@('NativeOmittedGeometryReadTests','NativeCompleteSourceContextTests','AgentNativeSelectionRetentionTests','LmStudioCompletionIntegrityTests','AgentEmptyResponseRecoveryTests')
  if($CandidateIteration -ge 4){$taskClasses+=@('AgentOpaqueIdentityBudgetTests','AgentContextTests','DrawingContractRequestGuideTests','DrawingAgentTests')}
  if($CandidateIteration -ge 6){$taskClasses+=@('DrawingInspectionTypeFeedbackTests','ExchangeOccurrenceSemanticTests','ExchangeMeasurementTests')}
  if($taskPreparation.feedbackPriorFreeze -or $taskPreparation.sdkUpgradeFrom -or $taskPreparation.recoveryPriorFreeze){$taskClasses+=@('AgentLatestToolFeedbackRetentionTests')}
  if($CandidateIteration -ge 11){$taskClasses+=@('AgentSuccessfulActionReceiptTests')}
  $taskExpectedNames=@($taskExpectedNames | Where-Object {($_ -split '\.')[2] -in $taskClasses})
  if(!$taskExpectedNames.Count){throw 'Original focused cases missing from frozen discovery'}
  $taskFilter='('+ (($taskClasses | ForEach-Object {'FullyQualifiedName~Cadoryx.Tests.'+$_+'.'}) -join '|') +')&'+$taskFilter
 }
 $taskOutput=Join-Path $taskStage ($taskRunLabel+'-'+$taskConfig.configuration.ToLower()+'-'+$taskAttempt)
 if(Test-Path $taskOutput){throw 'Preserve immutable config run'}
 $null=New-Item -ItemType Directory -Path $taskOutput
 $taskInfo=[Diagnostics.ProcessStartInfo]::new($taskCompiler.path)
 $taskInfo.WorkingDirectory=$taskFreeze.workspace;$taskInfo.UseShellExecute=$false;$taskInfo.CreateNoWindow=$true;$taskInfo.WindowStyle='Hidden'
 $taskInfo.RedirectStandardOutput=$true;$taskInfo.RedirectStandardError=$true
 foreach($taskArg in @('vstest',(Join-Path $taskConfig.testDirectory 'Cadoryx.Tests.dll'),('/TestCaseFilter:'+$taskFilter),'/Logger:console;verbosity=normal','/Logger:trx;LogFileName=runtime.trx',('/ResultsDirectory:'+$taskOutput))){$taskInfo.ArgumentList.Add($taskArg)}
 $taskProcess=[Diagnostics.Process]::Start($taskInfo);$taskStarted=[DateTimeOffset]::UtcNow
 @{started=$taskStarted.ToString('o');pid=$taskProcess.Id;coordinatorPid=$PID;configuration=$taskConfig.configuration;testDirectory=$taskConfig.testDirectory;expectedExecuted=$taskExpectedNames.Count;deferred24NotRun=$true;filter=$taskFilter;unrelatedPreserved=$taskUnrelated}|ConvertTo-Json -Depth 5|Set-Content (Join-Path $taskOutput 'start.json')
 $taskOut=[IO.File]::Open((Join-Path $taskOutput 'stdout.log'),[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
 $taskErr=[IO.File]::Open((Join-Path $taskOutput 'stderr.log'),[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::Read)
 $taskCopy=$taskProcess.StandardOutput.BaseStream.CopyToAsync($taskOut);$taskErrorCopy=$taskProcess.StandardError.BaseStream.CopyToAsync($taskErr)
 $taskBinding=Join-Path $taskOutput 'loaded-native.json'
 Write-Output ('Current final87 '+$taskRunLabel+' '+$taskConfig.configuration+' '+$taskExpectedNames.Count+' started PID='+$taskProcess.Id+'; exact24 deferred, no desktop input')
 try{
  while(!$taskProcess.WaitForExit(100)){
   if(!(Test-Path $taskBinding)){
    foreach($taskHost in @(Get-Process testhost -ErrorAction SilentlyContinue)){
     if($taskHost.Path -ceq (Join-Path $taskConfig.testDirectory 'testhost.exe')){$null=Save-A5NativeBinding -ProcessId $taskHost.Id -NativeDirectory (Join-Path $taskConfig.testDirectory 'occt') -Expected $taskFreeze.native62 -OutputPath $taskBinding}
    }
   }
  }
  $taskCode=$taskProcess.ExitCode
 }finally{$null=$taskCopy.GetAwaiter().GetResult();$null=$taskErrorCopy.GetAwaiter().GetResult();$taskOut.Dispose();$taskErr.Dispose();$taskProcess.Dispose()}
 $taskRow=@{configuration=$taskConfig.configuration;exitCode=$taskCode;completed=[DateTimeOffset]::UtcNow.ToString('o');output=$taskOutput;actualNativeBinding=(Test-Path $taskBinding);STEP24Retried=$false}
 $taskRow|ConvertTo-Json|Set-Content (Join-Path $taskOutput 'exit.json');$taskRows+=@($taskRow)
 Get-Content (Join-Path $taskOutput 'stdout.log') -Tail 4
 if(!(Test-Path $taskBinding)){throw 'Actual62 binding not captured'}
 $taskAuditNames=if($Focused){@($taskExpectedNames)+@($taskFreeze.deferredNames)}else{$taskConfig.discoveredNames}
 Assert-CadDeferredStepResults -TaskRoot $taskRoot -DiscoveredNames $taskAuditNames -TrxPath (Join-Path $taskOutput 'runtime.trx') -ExitCode $taskCode
}
@{configurations=$taskRows;totalDiscovered=$taskFreeze.expectedTotal;executedEach=$taskExpectedNames.Count;focused=[bool]$Focused;deferred24NotRun=$true;productionApplied=$false;AFComplete=$false}|ConvertTo-Json -Depth 5|Set-Content (Join-Path $taskStage ($taskRunLabel+'-both-exit.json'))
