function Get-OcctSdkCpuJobs {
 param([Parameter(Mandatory)][string]$SdkRoot,[Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Processes)
 $taskSdkPath=[IO.Path]::GetFullPath($SdkRoot).Replace('\','/').TrimEnd('/')
 $taskByPid=@{}
 foreach($taskRow in $Processes){$taskByPid[[int]$taskRow.ProcessId]=$taskRow}
 foreach($taskRow in $Processes){
  if($taskRow.Name -notmatch '^(dotnet|MSBuild|cmake|ninja|cl|link|csc|vstest.console|testhost)\.exe$'){continue}
  $taskSeen=[Collections.Generic.HashSet[int]]::new()
  $taskCurrent=$taskRow
  for($taskHop=0;$taskHop -lt 32 -and $null -ne $taskCurrent;$taskHop++){
   if(!$taskSeen.Add([int]$taskCurrent.ProcessId)){break}
   if($taskCurrent.Name -match '^(codex|ChatGPT|explorer|services|wininit)\.exe$'){break}
   $taskCommand=([string]$taskCurrent.CommandLine).Replace('\','/')
   # SDK scripts can use repository-relative paths; MSBuild/compiler children
   # often contain only a preset, project basename or temporary response file.
   $taskOwned=$taskCommand.IndexOf($taskSdkPath,[StringComparison]::OrdinalIgnoreCase) -ge 0 -or
    $taskCommand -match '(?:^|[\s/"''])OcctSharp/(?:tools|src|tests|eng|artifacts)/' -or
    $taskCommand -match '(?:^|[\s/"''])OcctSharp(?:\.[\w.-]+)?\.(?:slnx?|csproj|vcxproj)(?:[\s"'']|$)'
   if($taskOwned){
    [PSCustomObject]@{ProcessId=[int]$taskRow.ProcessId;ParentProcessId=[int]$taskRow.ParentProcessId;
     Name=$taskRow.Name;CreationDate=$taskRow.CreationDate;MatchedAncestorId=[int]$taskCurrent.ProcessId;
     MatchedAncestorName=$taskCurrent.Name;MatchedCommand=$taskCurrent.CommandLine;AncestorHops=$taskHop}
    break
   }
   $taskParentId=[int]$taskCurrent.ParentProcessId
   if(!$taskByPid.ContainsKey($taskParentId)){break}
   $taskParent=$taskByPid[$taskParentId]
   # A reused parent PID cannot establish ownership of an older child.
   if($taskCurrent.CreationDate -and $taskParent.CreationDate -and
    [DateTime]$taskParent.CreationDate -gt [DateTime]$taskCurrent.CreationDate){break}
   $taskCurrent=$taskParent
  }
 }
}
