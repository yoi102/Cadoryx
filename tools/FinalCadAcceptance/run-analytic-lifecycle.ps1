param([ValidateSet(1,2)][int]$Attempt=1)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. (Join-Path $taskRoot 'tools/CurrentCadCandidate/require-current-return.ps1')
Assert-CurrentSdkNativeReturn -TaskRoot $taskRoot
. (Join-Path $taskRoot 'artifacts/assert-cad-native-consumers-idle-2.ps1')
$null=Assert-CadNativeConsumersIdle
$taskStage=Join-Path $taskRoot 'artifacts/d8-analytic-from-lifecycle1'
$taskPrep=Get-Content (Join-Path $taskStage ('source-preparation'+$Attempt+'.json')) -Raw|ConvertFrom-Json
if((Get-FileHash -LiteralPath $taskPrep.applicationFreeze.path).Hash -cne $taskPrep.applicationFreeze.sha256){throw 'Frozen application changed'}
foreach($taskSource in $taskPrep.sources){if((Get-FileHash -LiteralPath $taskSource.path).Hash -cne $taskSource.sha256){throw 'Prepared analytic source drift'}}
$taskFreeze=Get-Content -LiteralPath $taskPrep.applicationFreeze.path -Raw|ConvertFrom-Json
if($taskFreeze.version -cne '8.0.1-preview.91' -or $taskPrep.cases -ne 27){throw 'Exact qualified91 and all27 required'}
$taskEnd=Join-Path $taskStage ('both-exit'+$Attempt+'.json')
if(Test-Path -LiteralPath $taskEnd){throw 'Preserve the original result'}
$taskDotnet=Join-Path $taskRoot 'artifacts/toolchains/dotnet10-401-1/runtime/dotnet.exe'
$env:MSBUILDDISABLENODEREUSE='1'
$env:CADORYX_CURVE_SDK_RECEIPT=Join-Path $taskRoot 'artifacts/d8-sdk91-reception1/sdk-reception.json'
$taskRows=@()
foreach($taskConfig in $taskFreeze.configurations){
 $taskLabel=$taskConfig.configuration
 $taskOutput=Join-Path $taskStage ('runtime-'+$taskLabel.ToLower()+'-'+$Attempt)
 if(Test-Path -LiteralPath $taskOutput){throw 'Preserve every original attempt'}
 $null=New-Item -ItemType Directory -Path $taskOutput
 foreach($taskPayload in $taskConfig.appPayload){
  if((Get-FileHash -LiteralPath (Join-Path $taskConfig.candidate $taskPayload.path)).Hash -cne $taskPayload.sha256){throw 'Frozen application payload drift'}
 }
 $env:CADORYX_CURVE_OUTPUT=$taskOutput
 $env:CADORYX_CURVE_FROZEN_APP=$taskConfig.candidate
 $taskSourceFolder=if($Attempt -eq 1){'source'}else{'source'+$Attempt}
 $taskProject=Join-Path $taskStage ($taskSourceFolder+'/AnalyticSpanQualification.csproj')
 & $taskDotnet build $taskProject -c $taskLabel ('-p:FrozenApp='+$taskConfig.candidate) -p:UseSharedCompilation=false -m:1 *> (Join-Path $taskOutput 'build.log')
 $taskBuildCode=$LASTEXITCODE
 @{exitCode=$taskBuildCode;configuration=$taskLabel;productionRebuilt=$false;frozenApp=$taskConfig.candidate}|ConvertTo-Json|Set-Content (Join-Path $taskOutput 'build-exit.json')
 if($taskBuildCode -ne 0){Get-Content (Join-Path $taskOutput 'build.log') -Tail 15;throw ('Analytic fixture compile failed: '+$taskLabel)}
 @{pid=$PID;startedUtc=[DateTime]::UtcNow.ToString('o');configuration=$taskLabel;expected=27}|ConvertTo-Json|Set-Content (Join-Path $taskOutput 'start.json')
 & $taskDotnet test $taskProject -c $taskLabel --no-build --no-restore ('-p:FrozenApp='+$taskConfig.candidate) --logger 'trx;LogFileName=analytic.trx' --logger 'console;verbosity=normal' --results-directory $taskOutput *> (Join-Path $taskOutput 'runtime.log')
 $taskCode=$LASTEXITCODE
 $taskRow=@{configuration=$taskLabel;exitCode=$taskCode;expected=27;results=$taskOutput;positiveRejectionsRemainFailures=$true;completedUtc=[DateTime]::UtcNow.ToString('o')}
 $taskRow|ConvertTo-Json|Set-Content (Join-Path $taskOutput 'exit.json')
 $taskRows+=@($taskRow)
 Get-Content (Join-Path $taskOutput 'runtime.log') -Tail 5
}
@{state='ANALYTIC27_BOTH_ACTUAL_TERMINAL_REQUIRES_INDEPENDENT_AUDIT';configurations=$taskRows;AFComplete=$false}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath $taskEnd
