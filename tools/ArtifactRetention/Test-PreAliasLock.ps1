#requires -Version 7.4
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$taskRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. (Join-Path $PSScriptRoot 'ArtifactStorage.ps1')
Assert-CadoryxDirectWorkAllowed $taskRoot
$taskStorage=Assert-CadoryxArtifactStorage $taskRoot -DirectPhysical
$taskFixture=Join-Path $taskStorage.Cache ('persistent/prealias-lock-fixtures/'+[Guid]::NewGuid().ToString('N'))
Assert-CadoryxOrdinaryAncestors $taskFixture
$taskLockDirectory=Join-Path $taskFixture '.local/artifact-retention'
$null=New-Item -ItemType Directory -Path $taskLockDirectory
'{"directPhysicalWorkAllowed":true}'|Set-Content -LiteralPath (Join-Path $taskLockDirectory 'manual-cleanup.lock')
$script:taskConfigReads=0
function Get-CadoryxArtifactStorage {
 param([string]$RepositoryRoot)
 $script:taskConfigReads++
 throw 'TEST_CONFIGURATION_READER_REACHED'
}
try{Assert-CadoryxArtifactStorage $taskFixture;throw 'Expected manual lock rejection'}catch{
 if($_.Exception.Message -cne 'User manual cleanup is active; legacy storage access is disabled before artifacts inspection'){throw}
}
if($script:taskConfigReads -ne 0){throw 'Locked legacy mode reached configuration/alias reader'}
try{Assert-CadoryxArtifactStorage $taskFixture -DirectPhysical;throw 'Expected mocked configuration read'}catch{
 if($_.Exception.Message -cne 'TEST_CONFIGURATION_READER_REACHED'){throw}
}
if($script:taskConfigReads -ne 1){throw 'Independent direct mode should retain normal storage validation'}
try{Assert-CadoryxArtifactStorage (Join-Path $taskFixture 'unlocked');throw 'Expected mocked configuration read'}catch{
 if($_.Exception.Message -cne 'TEST_CONFIGURATION_READER_REACHED'){throw}
}
if($script:taskConfigReads -ne 2){throw 'Unlocked mode should retain normal storage validation'}
@{state='PREALIAS_LOCK_ORDER_FIXTURES3_PASS';fixture=$taskFixture;passed=3;
 legacyLockedConfigReads=0;directAndUnlockedContinueValidation=$true;
 oldAliasCreatedOrInspected=$false;nativeStarted=$false;deleted=$false}|ConvertTo-Json
