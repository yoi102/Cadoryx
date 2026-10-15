function Assert-CurrentSdkNativeReturn {
 param([string]$TaskRoot)
 if(Test-Path -LiteralPath (Join-Path $TaskRoot '.local/artifact-retention/manual-cleanup.lock')){throw 'User is manually removing artifacts; rebuild/package/evidence prerequisites must be reviewed before resuming'}
 . (Join-Path $TaskRoot 'tools/ArtifactRetention/ArtifactStorage.ps1')
 $null=Assert-CadoryxArtifactStorage -RepositoryRoot $TaskRoot
 $taskCleanupGrant=Join-Path $TaskRoot 'artifacts/sdk-cleanup-idle-slot1/grant.json'
 if(Test-Path -LiteralPath $taskCleanupGrant){
  $taskCleanupReturn=Join-Path $TaskRoot 'artifacts/sdk-cleanup-idle-slot1/return.json'
  if(!(Test-Path -LiteralPath $taskCleanupReturn)){throw 'Root idle for SDK cleanup; explicit grant-bound return required before compile/native/window/model/performance'}
  $taskCleanup=Get-Content -LiteralPath $taskCleanupReturn -Raw|ConvertFrom-Json
  if(!$taskCleanup.explicitReturn -or !$taskCleanup.rootMayResume -or
   $taskCleanup.PSObject.Properties.Name -cnotcontains 'relatedJobs' -or $taskCleanup.relatedJobs -ne 0 -or
   !$taskCleanup.grant -or !$taskCleanup.grant.path -or
   [IO.Path]::GetFullPath($taskCleanup.grant.path) -cne [IO.Path]::GetFullPath($taskCleanupGrant) -or
   $taskCleanup.grant.sha256 -cne (Get-FileHash -LiteralPath $taskCleanupGrant).Hash){throw 'Cleanup return must cover exact grant and zero jobs'}
 }
 $taskUnitGrant=Join-Path $TaskRoot 'artifacts/d8-authored-unit-sdk-grant1/grant.json'
 if(Test-Path -LiteralPath $taskUnitGrant){
  $taskUnitReturn=Join-Path $TaskRoot 'artifacts/d8-authored-unit-sdk-grant1/return.json'
  if(!(Test-Path -LiteralPath $taskUnitReturn)){throw 'D8 authored-unit SDK qualification lane reserved; explicit grant-bound return required'}
  $taskUnit=Get-Content -LiteralPath $taskUnitReturn -Raw|ConvertFrom-Json
  if(!$taskUnit.explicitReturn -or !$taskUnit.rootMayResume -or
   $taskUnit.PSObject.Properties.Name -cnotcontains 'relatedJobs' -or $taskUnit.relatedJobs -ne 0 -or
   !$taskUnit.grant -or !$taskUnit.grant.path -or
   [IO.Path]::GetFullPath($taskUnit.grant.path) -cne [IO.Path]::GetFullPath($taskUnitGrant) -or
   $taskUnit.grant.sha256 -cne (Get-FileHash -LiteralPath $taskUnitGrant).Hash){throw 'Authored-unit return must cover the exact current grant and zero remaining jobs'}
  foreach($taskUnitKind in @('compile','native','window','fullCpu','model','performance')){
   if($taskUnit.PSObject.Properties.Name -cnotcontains ($taskUnitKind+'Reserved') -or $taskUnit.($taskUnitKind+'Reserved') -ne $false){throw 'Authored-unit qualification still reserves a workload lane'}
  }
 }
 $taskContextGrant=Join-Path $TaskRoot 'artifacts/d8-cap-context-sdk-grant1/grant.json'
 if(Test-Path -LiteralPath $taskContextGrant){
  $taskContextReturn=Join-Path $TaskRoot 'artifacts/d8-cap-context-sdk-grant1/return.json'
  if(!(Test-Path -LiteralPath $taskContextReturn)){throw 'D8 contextual SDK qualification lane reserved; explicit current return required'}
  $taskContext=Get-Content -LiteralPath $taskContextReturn -Raw|ConvertFrom-Json
  if(!$taskContext.explicitReturn -or !$taskContext.rootMayResume -or
   $taskContext.PSObject.Properties.Name -cnotcontains 'relatedJobs' -or $taskContext.relatedJobs -ne 0 -or
   !$taskContext.grant -or !$taskContext.grant.path -or
   [IO.Path]::GetFullPath($taskContext.grant.path) -cne [IO.Path]::GetFullPath($taskContextGrant) -or
   $taskContext.grant.sha256 -cne (Get-FileHash -LiteralPath $taskContextGrant).Hash -or
   $taskContext.candidatePackage -cne '8.0.1-preview.91'){
   throw 'Contextual return must cover the current exact grant and candidate91'
  }
  foreach($taskContextKind in @('compile','native','window','fullCpu','model','performance')){
   if(!$taskContext.jobsByKind -or $taskContext.jobsByKind.PSObject.Properties.Name -cnotcontains $taskContextKind -or
    $taskContext.jobsByKind.$taskContextKind -ne 0){throw 'Contextual SDK return lacks complete idle evidence'}
  }
 }
 $taskLocalValuesGrant=Join-Path $TaskRoot 'artifacts/d8-local-values-native-grant1/grant.json'
 if(Test-Path $taskLocalValuesGrant){
  $taskLocalValuesReturn=Join-Path $TaskRoot 'artifacts/d8-local-values-native-grant1/return.json'
  if(!(Test-Path $taskLocalValuesReturn)){throw 'D8 local-values SDK qualification lane reserved; explicit current return required'}
  $taskLocalValues=Get-Content $taskLocalValuesReturn -Raw|ConvertFrom-Json
  if(!$taskLocalValues.sdkExplicitNativeReturnReceived -or !$taskLocalValues.rootMayResume -or
   $taskLocalValues.parentGrantSHA256 -cne (Get-FileHash $taskLocalValuesGrant).Hash){throw 'Local-values return must cover the current exact grant'}
  if((Get-FileHash -LiteralPath $taskLocalValues.sdkConfirmation.path).Hash -cne $taskLocalValues.sdkConfirmation.sha256){throw 'Local-values SDK return evidence changed'}
 }
 $taskBoundaryGrant=Join-Path $TaskRoot 'artifacts/d8-sdk-boundary-lane-grant1/grant.json'
 if(Test-Path $taskBoundaryGrant){
  $taskBoundaryReturn=Join-Path $TaskRoot 'artifacts/d8-sdk-boundary-lane-grant1/return.json'
  if(!(Test-Path $taskBoundaryReturn)){throw 'D8 SDK qualification lane is reserved; explicit return required before CAD runtime'}
  $taskBoundary=Get-Content $taskBoundaryReturn -Raw|ConvertFrom-Json
  if(!$taskBoundary.sdkExplicitNativeReturnReceived -or !$taskBoundary.rootMayResume -or
    $taskBoundary.parentGrantSHA256 -cne (Get-FileHash $taskBoundaryGrant).Hash){throw 'D8 return must cover current exact grant'}
  if((Get-FileHash -LiteralPath $taskBoundary.sdkConfirmation.path).Hash -cne $taskBoundary.sdkConfirmation.sha256){throw 'D8 SDK return evidence changed'}
 }
 $taskUnitGrant=Join-Path $TaskRoot 'artifacts/f4-occurrence-external-1/sdk-unit-native-grant1.json'
 if(Test-Path $taskUnitGrant){
  $taskUnitReturn=Join-Path $TaskRoot 'artifacts/f4-occurrence-external-1/sdk-unit-native-return1.json'
  if(!(Test-Path $taskUnitReturn)){throw 'New document-unit SDK qualification lane remains reserved; prior final87 returns do not authorize CAD runtime'}
  $taskUnit=Get-Content $taskUnitReturn -Raw|ConvertFrom-Json -DateKind String
  if(!$taskUnit.sdkExplicitNativeReturnReceived -or $taskUnit.acceptedFrozenPackageVersion -cne '8.0.1-preview.88' -or $taskUnit.parentGrantSHA256 -cne (Get-FileHash $taskUnitGrant).Hash){throw 'Unit API explicit return must cover the latest reservation and qualified Preview.88'}
  if((Get-FileHash $taskUnit.sdkConfirmation.path).Hash -cne $taskUnit.sdkConfirmation.sha256){throw 'Unit API explicit return source changed'}
 }
 $taskFinalGrant=Join-Path $TaskRoot 'artifacts/af1082-f5-d7-root-integration-1/sdk-final-da-grant1.json'
 if(Test-Path $taskFinalGrant){
  $taskFinalReturn=Join-Path $TaskRoot 'artifacts/af1082-f5-d7-root-integration-1/sdk-final-da-return-received1.json'
  if(!(Test-Path $taskFinalReturn)){throw 'Final DA exclusive SDK lane remains reserved; the earlier224 return cannot authorize a CAD runtime'}
  $taskFinal=Get-Content $taskFinalReturn -Raw|ConvertFrom-Json -DateKind String
  if(!$taskFinal.sdkExplicitNativeReturnReceived -or $taskFinal.parentGrantSHA256 -cne (Get-FileHash $taskFinalGrant).Hash){throw 'Final DA explicit return must cover the latest reservation'}
  if((Get-FileHash $taskFinal.sdkConfirmation.path).Hash -cne $taskFinal.sdkConfirmation.sha256){throw 'Final DA explicit return source changed'}
 }
 $taskLatestGrant=Join-Path $TaskRoot 'artifacts/af1082-f5-d7-root-integration-1/sdk-native-return224-2.json'
 if(Test-Path $taskLatestGrant){
  $taskCurrentReturn=Join-Path $TaskRoot 'artifacts/af1082-f5-d7-root-integration-1/sdk-explicit-return224-received1.json'
  if(!(Test-Path $taskCurrentReturn)){throw 'Current224 SDK native lane remains reserved; the prior204 return cannot authorize another CAD runtime'}
  $taskCurrent=Get-Content $taskCurrentReturn -Raw|ConvertFrom-Json -DateKind String
  if(!$taskCurrent.sdkExplicitNativeReturnReceived -or $taskCurrent.acceptedFrozenPackageVersion -cne '8.0.1-preview.87.cu1' -or $taskCurrent.parentGrantSHA256 -cne (Get-FileHash $taskLatestGrant).Hash){throw 'Current224 return must explicitly cover the latest reservation and unchanged package'}
  if((Get-FileHash $taskCurrent.sdkConfirmation.path).Hash -cne $taskCurrent.sdkConfirmation.sha256){throw 'SDK current224 explicit return source changed'}
 }
 $taskReturn=Join-Path $TaskRoot 'artifacts/af1082-f5-d7-local87cu1-1/sdk-native-return.json'
 if(!(Test-Path $taskReturn)){throw 'Current SDK native reservation has not been explicitly returned'}
 $taskReceipt=Get-Content $taskReturn -Raw|ConvertFrom-Json -DateKind String
 if(!$taskReceipt.sdkExplicitNativeReturnReceived -or !$taskReceipt.rootMayStartCurrent7117 -or $taskReceipt.acceptedFrozenPackageVersion -cne '8.0.1-preview.87.cu1'){
  throw 'Current native reservation return is invalid for the frozen87.cu1 candidate'
 }
}
