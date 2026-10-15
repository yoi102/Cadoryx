[CmdletBinding()]
param([ValidateSet('Source','External','Returned')][string]$Action='Source',[ValidateRange(1,100)][int]$Iteration=1,
 [Parameter(Mandatory)][string]$Preparation,
 [Parameter(Mandatory)][string]$FullVerification,
 [Parameter(Mandatory)][string]$ProviderVerification,[switch]$UseLinkGroups)
$ErrorActionPreference='Stop'
if($UseLinkGroups -and $Action -ne 'External'){throw 'Link-group import option applies only to the external CAD stage'}
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$taskPreparation=[IO.Path]::GetFullPath($Preparation)
$taskStage=Split-Path $taskPreparation -Parent
$taskPrep=Get-Content $taskPreparation -Raw|ConvertFrom-Json -DateKind String
if($taskPrep.sdk -cnotin @('8.0.1-preview.88','8.0.1-preview.89','8.0.1-preview.90','8.0.1-preview.91')){throw 'Unit observer requires an exact qualified local88/89/90/91 consumer; original87 preparation is historical'}
if((Get-FileHash (Join-Path $taskRoot $taskPrep.applicationFreeze.path)).Hash -cne $taskPrep.applicationFreeze.sha256){throw 'Application freeze differs from the compiled consumer source'}
& 'C:/Users/yoiri/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe' (Join-Path $PSScriptRoot 'verify-runtime-ready.py') $taskPreparation $FullVerification $ProviderVerification
if($LASTEXITCODE -ne 0){throw 'Exact current two-configuration regression and terminal model evidence required'}
. (Join-Path $taskRoot 'tools/CurrentCadCandidate/require-current-return.ps1')
Assert-CurrentSdkNativeReturn -TaskRoot $taskRoot
. (Join-Path $taskRoot 'artifacts/assert-cad-native-consumers-idle-2.ps1')
$taskUnrelated=@(Assert-CadNativeConsumersIdle)
. (Join-Path $taskRoot 'tools/FinalCadAcceptance/resolve-stable-dotnet.ps1')
$taskRuntimeHost=Resolve-FinalStableDotnet -TaskRoot $taskRoot
foreach($taskFile in $taskPrep.source+$taskPrep.payload){if((Get-FileHash (Join-Path $taskRoot $taskFile.path)).Hash -cne $taskFile.sha256){throw 'Frozen external consumer or collector changed'}}
$taskOutput=Join-Path $taskStage ('runtime-'+$Action.ToLower()+'-'+$Iteration)
$taskSourceDirectory=Join-Path $taskStage ('source-'+$Iteration)
$taskExternalDirectory=Join-Path $taskStage ('freecad-'+$Iteration)
if(Test-Path ($taskOutput+'.start.json')){throw 'Preserve original external runtime attempt'}
@{started=[DateTimeOffset]::UtcNow.ToString('o');coordinatorPid=$PID;action=$Action;iteration=$Iteration;coordinatorSHA256=(Get-FileHash $PSCommandPath).Hash;preparationSHA256=(Get-FileHash $taskPreparation).Hash;fullVerificationSHA256=(Get-FileHash $FullVerification).Hash;providerVerificationSHA256=(Get-FileHash $ProviderVerification).Hash;unrelatedPreserved=$taskUnrelated;runtimeHost=$taskRuntimeHost;useLinkGroups=[bool]$UseLinkGroups;AFComplete=$false}|ConvertTo-Json -Depth 5|Set-Content ($taskOutput+'.start.json')
$taskConsumer=Join-Path $taskPrep.consumerPublished 'ExchangeOccurrenceProbe.dll'
$taskUnitParser=Join-Path $PSScriptRoot 'step_units.py'
$taskUnitParserHash=(Get-FileHash $taskUnitParser).Hash
$taskCode=1;$taskFailure=$null
try{
if($Action -eq 'Source'){
 & $taskRuntimeHost.path $taskConsumer make $taskSourceDirectory *> ($taskOutput+'.log')
 $taskCode=$LASTEXITCODE
}elseif($Action -eq 'External'){
 $taskSource=Join-Path $taskSourceDirectory 'source.step'
 if(!(Test-Path $taskSource)){throw 'Actual native source is missing'}
 $taskExternalArguments=@($taskSource,$taskExternalDirectory)
 if($UseLinkGroups){$taskExternalArguments+='--use-link-groups'}
 & (Join-Path $taskRoot 'tools/MulticopyExchangeProbe/run-freecad.ps1') -Script (Join-Path $PSScriptRoot 'freecad_observe.py') -Arguments $taskExternalArguments -OutputPrefix $taskOutput -TimeoutSeconds 180
 $taskCode=$LASTEXITCODE
}else{
 $taskExternal=Get-Content (Join-Path $taskExternalDirectory 'observation.json') -Raw|ConvertFrom-Json
 $taskExpectedReturn=Join-Path $taskExternalDirectory 'freecad-return.step'
 if(!$taskExternal.observationCompleted -or [IO.Path]::GetFullPath($taskExternal.returned) -cne [IO.Path]::GetFullPath($taskExpectedReturn) -or (Get-FileHash $taskExpectedReturn).Hash -cne $taskExternal.returnedSha256){throw 'Completed actual external return with exact bytes required'}
 & $taskRuntimeHost.path $taskConsumer inspect (Join-Path $taskStage ('returned-native-'+$Iteration+'.json')) $taskExpectedReturn *> ($taskOutput+'.log')
 $taskCode=$LASTEXITCODE
}
if($taskCode -eq 0 -and $Action -in @('Source','External')){
 $taskUnitSource=if($Action -eq 'Source'){Join-Path $taskSourceDirectory 'source.step'}else{Join-Path $taskExternalDirectory 'freecad-return.step'}
 $taskUnitOutput=Join-Path (Split-Path $taskUnitSource -Parent) 'step-length-unit-declarations.json'
 & 'C:/Users/yoiri/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe' $taskUnitParser $taskUnitSource $taskUnitOutput *> ($taskOutput+'-units.log')
 if($LASTEXITCODE -ne 0){throw 'Explicit STEP declaration inventory failed; do not infer units from XCAF or geometry'}
 if((Get-FileHash $taskUnitParser).Hash -cne $taskUnitParserHash){throw 'Unit parser source changed during observation'}
}
}catch{$taskFailure=$_.ToString();$taskCode=1}
finally{
 @{completed=[DateTimeOffset]::UtcNow.ToString('o');action=$Action;iteration=$Iteration;exitCode=$taskCode;error=$taskFailure;unitParserSHA256=$taskUnitParserHash;preparationSHA256=(Get-FileHash $taskPreparation).Hash;fullInteroperabilityAccepted=$false;AFComplete=$false}|ConvertTo-Json|Set-Content ($taskOutput+'.exit.json')
}
if($taskCode -ne 0){throw 'Actual F4 stage failed; preserve source/output/log and repair before a new attempt'}
