$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'get-sdk-cpu-jobs.ps1')
$taskSdkRoot='C:/qualification/OcctSharp/OcctSharp'
$taskDate=[DateTime]'2026-10-15T00:00:00Z'
function New-TaskProcess([int]$Id,[int]$Parent,[string]$Name,[string]$Command,[int]$Seconds=0){
 [PSCustomObject]@{ProcessId=$Id;ParentProcessId=$Parent;Name=$Name;CommandLine=$Command;CreationDate=$taskDate.AddSeconds($Seconds)}
}
$taskCases=@()
$taskRelative=@(
 (New-TaskProcess 1 0 'codex.exe' 'shared app'),
 (New-TaskProcess 2 1 'pwsh.exe' '& ./OcctSharp/tools/GeneratedMigrationRound/invoke_d8_local90_step.ps1' 1),
 (New-TaskProcess 3 2 'cmake.exe' 'cmake --build --preset release --parallel 6' 2),
 (New-TaskProcess 4 3 'MSBuild.exe' 'MSBuild ALL_BUILD.vcxproj' 3),
 (New-TaskProcess 5 4 'cl.exe' 'cl @C:/Temp/compiler.rsp' 4))
$taskFound=@(Get-OcctSdkCpuJobs -SdkRoot $taskSdkRoot -Processes $taskRelative)
if(($taskFound.ProcessId -join ',') -cne '3,4,5'){throw 'Relative SDK native descendants were missed'}
$taskCases+='relative-native-parent-chain'
$taskManaged=@((New-TaskProcess 6 0 'dotnet.exe' 'dotnet build OcctSharp.slnx'),
 (New-TaskProcess 7 6 'dotnet.exe' 'dotnet MSBuild.dll /nodemode:1' 1))
if((@(Get-OcctSdkCpuJobs -SdkRoot $taskSdkRoot -Processes $taskManaged).ProcessId -join ',') -cne '6,7'){throw 'Relative SDK managed descendants were missed'}
$taskCases+='relative-managed-parent-chain'
$taskUnrelated=@((New-TaskProcess 8 0 'codex.exe' ('shared app --cwd '+$taskSdkRoot)),
 (New-TaskProcess 9 8 'pwsh.exe' 'pwsh run Cadoryx benchmark' 1),
 (New-TaskProcess 10 9 'dotnet.exe' 'dotnet build Cadoryx.slnx' 2))
if(@(Get-OcctSdkCpuJobs -SdkRoot $taskSdkRoot -Processes $taskUnrelated).Count){throw 'Shared app ancestor contaminated unrelated build ownership'}
$taskCases+='unrelated-sibling-shared-host-boundary'
$taskReused=@((New-TaskProcess 11 12 'cl.exe' 'cl @C:/Temp/compiler.rsp'),
 (New-TaskProcess 12 0 'pwsh.exe' ('run '+$taskSdkRoot+'/tools/script.ps1') 10))
if(@(Get-OcctSdkCpuJobs -SdkRoot $taskSdkRoot -Processes $taskReused).Count){throw 'Reused parent PID was trusted'}
$taskCases+='reused-parent-pid'
$taskCycle=@((New-TaskProcess 13 14 'cl.exe' 'cl @file'),(New-TaskProcess 14 13 'MSBuild.exe' 'MSBuild project'))
if(@(Get-OcctSdkCpuJobs -SdkRoot $taskSdkRoot -Processes $taskCycle).Count){throw 'Unowned cycle was trusted'}
$taskCases+='parent-cycle'
$taskAbsolute=@((New-TaskProcess 15 0 'testhost.exe' ('testhost '+$taskSdkRoot+'/tests/test.dll')))
if((@(Get-OcctSdkCpuJobs -SdkRoot $taskSdkRoot -Processes $taskAbsolute).ProcessId -join ',') -cne '15'){throw 'Original absolute path matching regressed'}
$taskCases+='absolute-path'
if(@(Get-OcctSdkCpuJobs -SdkRoot $taskSdkRoot -Processes @()).Count){throw 'Empty process snapshot was not empty'}
$taskCases+='empty-snapshot'
[PSCustomObject]@{state='PASS';cases=$taskCases;count=$taskCases.Count;nativeOrCompileStarted=$false}|ConvertTo-Json -Depth 3
