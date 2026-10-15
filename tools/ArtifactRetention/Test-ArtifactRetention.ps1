#requires -Version 7.4
[CmdletBinding()]
param()
# Isolated fixtures only: never initialize G:, read production artifacts, or prune them.
$ErrorActionPreference='Stop'
$taskFixtureBase=Join-Path ([IO.Path]::GetTempPath()) ('cadoryx-retention-tests-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $taskFixtureBase|Out-Null
$taskChecks=[Collections.Generic.List[string]]::new()
function Check([bool]$Condition,[string]$Name){if(!$Condition){throw "FAILED: $Name"};$taskChecks.Add($Name)}
function Reject([scriptblock]$Action,[string]$Pattern,[string]$Name){
 $caught=$false
 try{$null=& $Action}catch{if($_.Exception.Message -notmatch $Pattern){throw};$caught=$true}
 Check $caught $Name
}
function New-Fixture([string]$Name){
 $base=Join-Path $taskFixtureBase $Name;$repo=Join-Path $base 'repo';$cache=Join-Path $base 'external-cache'
 $scripts=Join-Path $repo 'tools/ArtifactRetention'
 New-Item -ItemType Directory -Path $scripts|Out-Null
 foreach($name in @('ArtifactStorage.ps1','Initialize-ArtifactStorage.ps1','Manage-ArtifactRuns.ps1')){Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $scripts}
 Set-Content -LiteralPath (Join-Path $repo 'Cadoryx.slnx') -Value '<Solution />'
 Set-Content -LiteralPath (Join-Path $repo 'replay-input.txt') -Value 'durable replay input'
 @{schema=1;project='Cadoryx';cacheRoot=$cache;repositoryAlias='artifacts';persistentLocalRoot='.local'}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $repo 'artifact-storage.json')
 [pscustomobject]@{Repo=$repo;Cache=$cache;Init=(Join-Path $scripts 'Initialize-ArtifactStorage.ps1');Manage=(Join-Path $scripts 'Manage-ArtifactRuns.ps1')}
}
function Initialize($Fixture){$null=& $Fixture.Init -Mode Apply}
function Start-Run($Fixture,[string]$Id,[switch]$Pinned){& $Fixture.Manage -Mode Start -RunId $Id -Pinned:$Pinned}
function Finish-Run($Fixture,$Run,[string]$Outcome='Failed',[int]$Rank=1){
 New-Item -ItemType Directory -Path (Join-Path $Run.Build 'bin'),(Join-Path $Run.Build 'obj')|Out-Null
 Set-Content -LiteralPath (Join-Path $Run.Build 'bin/generated.dll') -Value 'tiny generated binary fixture'
 Set-Content -LiteralPath (Join-Path $Run.Build 'obj/generated.cache') -Value 'tiny generated compiler cache'
 $inputPath=Join-Path $Fixture.Repo 'replay-input.txt'
 $receipt=Join-Path $Run.Evidence 'receipt.json'
 @{schema=1;runId=$Run.RunId;outcome=$Outcome;replay=@{command='fixture replay';inputs=@(@{path=$inputPath;sha256=(Get-FileHash -LiteralPath $inputPath).Hash})}}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath $receipt
 $null=& $Fixture.Manage -Mode Complete -RunId $Run.RunId -Outcome $Outcome.ToLowerInvariant() -QualificationReceipt $receipt
 # Deterministic clock order, confined to fixture registry.
 $registry=Get-Content -LiteralPath $Run.Registry -Raw|ConvertFrom-Json
 $registry.completedUtc=[DateTime]::new(2026,1,1).AddMinutes($Rank).ToString('o')
 $registry|ConvertTo-Json -Depth 8|Set-Content -LiteralPath $Run.Registry
}
try{
 $f=New-Fixture 'retention'
 $null=& $f.Init
 Check (!(Test-Path -LiteralPath $f.Cache)) 'Default storage plan creates nothing'
 Initialize $f
 $verified=& $f.Init -Mode Verify
 Check ($verified.Verified -and (Get-Item -LiteralPath (Join-Path $f.Repo 'artifacts')).LinkType -ceq 'Junction') 'Initialization creates verified external junction'
 $again=& $f.Init -Mode Apply
 Check ($again.Action -ceq 'None') 'Initialization is idempotent'
 $runs=@{}
 $ids=@('oldpass','obsolete','pinned','latest1','latest2','latest3','latest4')
 for($i=0;$i -lt $ids.Count;$i++){
  $id=$ids[$i];$runs[$id]=Start-Run $f $id -Pinned:($id -ceq 'pinned')
  $outcome=if($id -ceq 'oldpass'){'Passed'}else{'Failed'}
  Finish-Run $f $runs[$id] $outcome $i
 }
 $active=Start-Run $f 'active'
 $family=& $f.Manage -Mode Start -RunId 'other-family' -Family 'other'
 Finish-Run $f $family 'Failed' 0
 $plan=& $f.Manage -Mode Plan
 $body=Get-Content -LiteralPath $plan.PlanPath -Raw|ConvertFrom-Json
 Check ($plan.Folders -eq 1 -and $body.targets[0].id -ceq 'obsolete') 'Plan keeps newest four per family, active, pinned and latest successful run'
 Check ((Get-Content -LiteralPath $runs.oldpass.Registry -Raw|ConvertFrom-Json).outcome -ceq 'Passed') 'Lowercase outcome normalizes to preserve latest successful run'
 $forgedPath=Join-Path ([IO.Path]::GetDirectoryName($plan.PlanPath)) 'forged.json'
 $forged=Get-Content -LiteralPath $plan.PlanPath -Raw|ConvertFrom-Json
 $forged.targets[0].build=$f.Repo
 $forged|ConvertTo-Json -Depth 14|Set-Content -LiteralPath $forgedPath
 Reject {& $f.Manage -Mode Verify -PlanPath $forgedPath -PlanSha256 (Get-FileHash -LiteralPath $forgedPath).Hash} 'Run changed' 'Plan cannot replace canonical build target even with recomputed hash'
 $verification=& $f.Manage -Mode Verify -PlanPath $plan.PlanPath -PlanSha256 $plan.Sha256
 Check ($verification.VerifiedFolders -eq 1 -and (Test-Path -LiteralPath $runs.obsolete.Build)) 'Verify does not delete'
 Reject {& $f.Manage -Mode Verify -PlanPath $plan.PlanPath -PlanSha256 ('0'*64)} 'SHA256 mismatch' 'Wrong plan hash rejected'
 Reject {& $f.Manage -Mode Start -RunId '../outside'} 'Invalid run' 'Traversal run id rejected'
 Reject {& $f.Manage -Mode Start -RunId 'con'} 'Invalid run' 'Reserved device id rejected'
 Reject {& $f.Manage -Mode Plan -KeepNewest 3} 'ValidateRange|less than|范围|小于' 'Retention below four rejected'
 Reject {& $f.Manage -Mode Plan -PlanPath (Join-Path $taskFixtureBase 'outside.json')} 'outside allowed' 'Outside plan path rejected'
 $file=Join-Path $runs.obsolete.Build 'bin/generated.dll'
 $original=Get-Content -LiteralPath $file -Raw;$timestamp=(Get-Item -LiteralPath $file).LastWriteTimeUtc
 Add-Content -LiteralPath $file -Value 'changed'
 Reject {& $f.Manage -Mode Verify -PlanPath $plan.PlanPath -PlanSha256 $plan.Sha256} 'changed since plan' 'Changed build rejected'
 [IO.File]::WriteAllText($file,$original);(Get-Item -LiteralPath $file).LastWriteTimeUtc=$timestamp
 $receipt=Join-Path $runs.obsolete.Evidence 'receipt.json';$receiptText=Get-Content -LiteralPath $receipt -Raw
 Add-Content -LiteralPath $receipt -Value ' '
 Reject {& $f.Manage -Mode Verify -PlanPath $plan.PlanPath -PlanSha256 $plan.Sha256} 'receipt changed' 'Changed retained evidence rejected'
 [IO.File]::WriteAllText($receipt,$receiptText)
 $inputFile=Join-Path $f.Repo 'replay-input.txt';$inputText=Get-Content -LiteralPath $inputFile -Raw
 Add-Content -LiteralPath $inputFile -Value 'changed'
 Reject {& $f.Manage -Mode Verify -PlanPath $plan.PlanPath -PlanSha256 $plan.Sha256} 'replay input' 'Changed retained replay input rejected'
 [IO.File]::WriteAllText($inputFile,$inputText)
 $registryText=Get-Content -LiteralPath $runs.obsolete.Registry -Raw
 Add-Content -LiteralPath $runs.obsolete.Registry -Value ' '
 Reject {& $f.Manage -Mode Verify -PlanPath $plan.PlanPath -PlanSha256 $plan.Sha256} 'Run changed' 'Changed registry rejected'
 [IO.File]::WriteAllText($runs.obsolete.Registry,$registryText)
 $git=Join-Path $runs.obsolete.Build '.git';New-Item -ItemType Directory -Path $git|Out-Null
 Reject {& $f.Manage -Mode Plan} 'Git checkouts' 'Embedded Git checkout rejected'
 Remove-Item -LiteralPath $git # Empty fixture directory only.
 $external=Join-Path $taskFixtureBase 'never-delete';New-Item -ItemType Directory -Path $external|Out-Null
 $link=Join-Path $runs.obsolete.Build 'linked'
 New-Item -ItemType Junction -Path $link -Target $external|Out-Null
 Reject {& $f.Manage -Mode Plan} 'Links or Git' 'Nested junction rejected'
 Remove-Item -LiteralPath $link # Junction itself only, never recursive.
 Check (Test-Path -LiteralPath $external) 'External junction target preserved'
 $lock=Join-Path $f.Repo '.local/artifact-retention/manual-cleanup.lock';Set-Content -LiteralPath $lock -Value 'fixture manual cleanup'
 Reject {& $f.Manage -Mode Start -RunId 'blocked'} 'manual cleanup' 'Manual cleanup blocks new run'
 Reject {& $f.Manage -Mode Apply -PlanPath $plan.PlanPath -PlanSha256 $plan.Sha256} 'manual cleanup' 'Manual cleanup blocks apply'
 $legacy=Join-Path $PSScriptRoot 'Remove-SupersededNativeOutputs.ps1'
 Copy-Item -LiteralPath $legacy -Destination (Split-Path $f.Manage)
 Reject {& (Join-Path (Split-Path $f.Manage) 'Remove-SupersededNativeOutputs.ps1') -Mode Plan -PlanPath 'artifacts/never-created.json'} 'manual cleanup' 'Manual guard also blocks legacy native scanner'
 . (Join-Path $PSScriptRoot '../CurrentCadCandidate/require-current-return.ps1')
 Reject {Assert-CurrentSdkNativeReturn -TaskRoot $f.Repo} 'manually removing artifacts' 'Manual guard blocks CAD heavy-work entry'
 Remove-Item -LiteralPath $lock
 $plan=& $f.Manage -Mode Plan
 $held=[IO.File]::Open($file,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::None)
 try{Reject {& $f.Manage -Mode Apply -PlanPath $plan.PlanPath -PlanSha256 $plan.Sha256} 'another process|being used|denied|占用|拒绝' 'Locked fixture produces recorded partial failure'}finally{$held.Dispose()}
 $failed=Get-Content -LiteralPath ($plan.PlanPath+'.result.json') -Raw|ConvertFrom-Json
 Check ($failed.failure -and $failed.removedLogicalBytes -eq 0 -and @($failed.completed).Count -eq 0) 'Partial deletion never claims completed bytes'
 Check (Test-Path -LiteralPath (Join-Path $runs.obsolete.Build '.cadoryx-build-cache.json')) 'Partial failure retains or restores marker in existing folder'
 $retry=& $f.Manage -Mode Plan
 $null=& $f.Manage -Mode Apply -PlanPath $retry.PlanPath -PlanSha256 $retry.Sha256
 $result=Get-Content -LiteralPath ($retry.PlanPath+'.result.json') -Raw|ConvertFrom-Json
 Check (!(Test-Path -LiteralPath $runs.obsolete.Build) -and $result.removedLogicalBytes -eq $retry.LogicalBytes -and @($result.completed).Count -eq 1) 'Fresh plan deletes whole registered build and reports actual completion'
 Check ((Test-Path -LiteralPath $receipt) -and (Test-Path -LiteralPath $inputFile) -and (Test-Path -LiteralPath $active.Build) -and (Test-Path -LiteralPath $runs.oldpass.Build)) 'Evidence, inputs, active and latest passed build survive'
 Reject {& $f.Manage -Mode Apply -PlanPath $retry.PlanPath -PlanSha256 $retry.Sha256} 'protected|changed' 'Applied plan cannot be replayed'
 $empty=& $f.Manage -Mode Plan
 Check ($empty.Folders -eq 0) 'Cleaned build excluded from future plan'
 $invalid=Start-Run $f 'invalid-receipt';$invalidReceipt=Join-Path $invalid.Evidence 'receipt.json'
 Set-Content -LiteralPath $invalidReceipt -Value '{"schema":1}'
 Reject {& $f.Manage -Mode Complete -RunId $invalid.RunId -QualificationReceipt $invalidReceipt} 'Receipt must describe' 'Completion without retained replay inputs rejected'
 Check ((Get-Content -LiteralPath $invalid.Registry -Raw|ConvertFrom-Json).state -ceq 'Active') 'Rejected completion preserves active registry'
 $operationLock=Join-Path $f.Repo '.local/artifact-retention/operation.lock'
 $held=[IO.File]::Open($operationLock,[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
 try{Reject {& $f.Manage -Mode Plan} 'another process|being used|占用' 'Concurrent registry operations rejected'}finally{$held.Dispose()}

 $g=New-Fixture 'ordinary-alias';New-Item -ItemType Directory -Path (Join-Path $g.Repo 'artifacts')|Out-Null
 Reject {& $g.Init -Mode Apply} 'Cannot find|does not exist|junction|不存在|找不到' 'Existing ordinary artifacts directory preserved'
 Check ((Test-Path -LiteralPath (Join-Path $g.Repo 'artifacts')) -and !(Test-Path -LiteralPath $g.Cache)) 'Initializer never moves or deletes ordinary directory'
 $g=New-Fixture 'foreign-cache';New-Item -ItemType Directory -Path $g.Cache|Out-Null
 Set-Content -LiteralPath (Join-Path $g.Cache 'foreign.txt') -Value 'preserve'
 Reject {& $g.Init -Mode Apply} 'nonempty cache' 'Foreign unowned cache preserved'
 $g=New-Fixture 'wrong-alias';New-Item -ItemType Junction -Path (Join-Path $g.Repo 'artifacts') -Target $external|Out-Null
 Reject {& $g.Init -Mode Apply} 'Cannot find|does not exist|identity|junction|不存在|找不到' 'Wrong junction never retargeted'
 Check ((Get-Item -LiteralPath (Join-Path $g.Repo 'artifacts')).Target -ieq $external) 'Wrong junction target unchanged'
 $g=New-Fixture 'manual-init';$manual=Join-Path $g.Repo '.local/artifact-retention'
 New-Item -ItemType Directory -Path $manual|Out-Null;Set-Content -LiteralPath (Join-Path $manual 'manual-cleanup.lock') -Value 'fixture'
 Reject {& $g.Init -Mode Apply} 'Manual deletion' 'Manual cleanup blocks initialization'
 Check (!(Test-Path -LiteralPath $g.Cache)) 'Manual guard writes no cache'
 $g=New-Fixture 'missing-volume'
 $drive=@('Z','Y','X','W')|Where-Object {!(Test-Path -LiteralPath ($_+':\'))}|Select-Object -First 1
 if(!$drive){throw 'Fixture needs one unavailable drive letter'}
 $configPath=Join-Path $g.Repo 'artifact-storage.json';$config=Get-Content -LiteralPath $configPath -Raw|ConvertFrom-Json
 $config.cacheRoot=$drive+':\proCache\Cadoryx';$config|ConvertTo-Json|Set-Content -LiteralPath $configPath
 Reject {& $g.Init -Mode Apply} 'volume unavailable' 'Missing volume fails without fallback'
 Check (!(Test-Path -LiteralPath (Join-Path $g.Repo 'artifacts'))) 'Missing volume never recreates C artifacts'
 $g=New-Fixture 'checkout-ownership';Initialize $g
 $marker=Join-Path $g.Cache '.cadoryx-artifact-storage.json';$metadata=Get-Content -LiteralPath $marker -Raw|ConvertFrom-Json
 $metadata.repositoryRoot=$f.Repo;$metadata|ConvertTo-Json|Set-Content -LiteralPath $marker
 Reject {& $g.Init -Mode Verify} 'identity mismatch' 'Cache ownership cannot be shared by different checkouts'
 $g=New-Fixture 'direct-physical';$manual=Join-Path $g.Repo '.local/artifact-retention'
 New-Item -ItemType Directory -Path $manual|Out-Null
 $lock=Join-Path $manual 'manual-cleanup.lock'
 @{directPhysicalWorkAllowed=$false}|ConvertTo-Json|Set-Content -LiteralPath $lock
 Reject {& $g.Init -Mode Apply -DirectPhysical} 'not been enabled' 'Direct access requires explicit independent-work scope during manual cleanup'
 @{directPhysicalWorkAllowed=$true}|ConvertTo-Json|Set-Content -LiteralPath $lock
 $old=Join-Path $g.Repo 'artifacts';New-Item -ItemType Directory -Path $old|Out-Null
 Set-Content -LiteralPath (Join-Path $old 'user-file.txt') -Value 'untouched'
 $null=& $g.Init -Mode Plan -DirectPhysical
 Check (!(Test-Path -LiteralPath $g.Cache)) 'Direct plan creates nothing'
 $null=& $g.Init -Mode Apply -DirectPhysical
 Check ((& $g.Init -Mode Verify -DirectPhysical).Verified) 'Direct mode verifies owned physical cache without junction'
 Check ((Get-Content -LiteralPath (Join-Path $old 'user-file.txt')) -ceq 'untouched' -and !(Get-Item -LiteralPath $old).LinkType) 'Direct initialization preserves ordinary alias and contents'
 $direct=& $g.Manage -Mode Start -RunId 'independent' -DirectPhysical
 Check ($direct.Build.StartsWith($g.Cache+'\') -and (Test-Path -LiteralPath $direct.Registry)) 'Direct run starts under physical cache during manual deletion'
 $inputPath=Join-Path $g.Repo 'replay-input.txt';$receipt=Join-Path $direct.Evidence 'receipt.json'
 @{schema=1;runId=$direct.RunId;outcome='Passed';replay=@{command='fixture';inputs=@(@{path=$inputPath;sha256=(Get-FileHash -LiteralPath $inputPath).Hash})}}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath $receipt
 $null=& $g.Manage -Mode Complete -RunId $direct.RunId -QualificationReceipt $receipt -DirectPhysical
 Check ((Get-Content -LiteralPath $direct.Registry -Raw|ConvertFrom-Json).state -ceq 'Completed') 'Direct completion retains evidence without touching alias'
 foreach($mode in @('Plan','Verify','Apply')){Reject {& $g.Manage -Mode $mode -DirectPhysical} 'manual cleanup' "Manual cleanup still blocks direct $mode"}
 Reject {& $g.Init -Mode Apply} 'preserved|junction' 'Direct initialization does not enable alias replacement'
 $report=[pscustomobject]@{passed=$taskChecks.Count;checks=@($taskChecks);fixtures=$taskFixtureBase;productionArtifactsTouched=$false;utc=[DateTime]::UtcNow.ToString('o')}
 $report|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $taskFixtureBase 'verification.json')
 $report
}catch{
 @{passed=$taskChecks.Count;checks=@($taskChecks);failure=$_.Exception.Message;fixtures=$taskFixtureBase}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath (Join-Path $taskFixtureBase 'failure.json')
 throw
}
