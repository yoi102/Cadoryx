# Checks the process helpers of process-compat.ps1 the verify scripts use, without Pester. Run it under both Windows PowerShell 5.1 and PowerShell 7:
#   powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/test-process-compat.ps1
#   pwsh -NoProfile -File scripts/test-process-compat.ps1
# It starts only short-lived ping.exe and cmd.exe children of its own and ends them; nothing else is touched.
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'process-compat.ps1')
$compatChecks=[Collections.Generic.List[string]]::new()
function Check([bool]$Condition,[string]$Name){if(!$Condition){throw "FAILED: $Name"};$compatChecks.Add($Name)}
function Test-StartEnvironment([Diagnostics.ProcessStartInfo]$StartInfo,[string]$Name){
 if($PSVersionTable.PSVersion.Major -ge 7){return $StartInfo.Environment.ContainsKey($Name)}
 return $StartInfo.EnvironmentVariables.ContainsKey($Name)
}
function Get-StartEnvironment([Diagnostics.ProcessStartInfo]$StartInfo,[string]$Name){
 if($PSVersionTable.PSVersion.Major -ge 7){return $StartInfo.Environment[$Name]}
 return $StartInfo.EnvironmentVariables[$Name]
}
function Start-Child([string]$File,[string[]]$Arguments,[Diagnostics.ProcessStartInfo]$StartInfo){
 if(!$StartInfo){$StartInfo=[Diagnostics.ProcessStartInfo]::new($File)}
 $StartInfo.UseShellExecute=$false;$StartInfo.CreateNoWindow=$true
 if($Arguments){Set-CadProcessArguments -StartInfo $StartInfo -Arguments $Arguments}
 return [Diagnostics.Process]::Start($StartInfo)
}
function Get-ChildIds([int]$ParentId){@(Get-CimInstance Win32_Process -Filter "ParentProcessId=$ParentId" | ForEach-Object { [int]$_.ProcessId })}
$started=[Collections.Generic.List[Diagnostics.Process]]::new()
try{
 # Set-CadProcessEnvironment: $null removes the variable from the child's environment, a value sets it as text.
 $name='CADORYX_COMPAT_PROBE'
 $start=[Diagnostics.ProcessStartInfo]::new("$env:WINDIR\System32\cmd.exe")
 Set-CadProcessEnvironment -StartInfo $start -Name $name -Value 'present'
 Check ((Get-StartEnvironment $start $name) -ceq 'present') 'A value sets the variable'
 Set-CadProcessEnvironment -StartInfo $start -Name $name -Value $null
 Check (!(Test-StartEnvironment $start $name)) '$null removes the variable'
 Set-CadProcessEnvironment -StartInfo $start -Name $name -Value $null
 Check (!(Test-StartEnvironment $start $name)) 'Removing an absent variable is no error'
 Set-CadProcessEnvironment -StartInfo $start -Name $name -Value 42
 Check ((Get-StartEnvironment $start $name) -ceq '42') 'A number is set as its text'
 Set-CadProcessEnvironment -StartInfo $start -Name $name -Value $null
 $start.RedirectStandardOutput=$true
 $child=Start-Child -StartInfo $start -Arguments @('/d','/c',"if defined $name (echo defined) else (echo absent)");$started.Add($child)
 $said=$child.StandardOutput.ReadToEnd().Trim();$null=$child.WaitForExit(30000)
 Check ($said -ceq 'absent') 'The child does not see a removed variable'

 # Stop-CadProcessTree ends the process and its children.
 $tree=Start-Child "$env:WINDIR\System32\cmd.exe" @('/d','/c',"$env:WINDIR\System32\ping.exe -n 120 127.0.0.1 > nul");$started.Add($tree)
 $deadline=[DateTime]::UtcNow.AddSeconds(20);$children=@()
 while($children.Count -eq 0 -and [DateTime]::UtcNow -lt $deadline){Start-Sleep -Milliseconds 100;$children=Get-ChildIds $tree.Id}
 Check ($children.Count -gt 0) 'The tree has a child to end'
 Stop-CadProcessTree $tree
 Check $tree.HasExited 'The process of a tree is ended'
 $deadline=[DateTime]::UtcNow.AddSeconds(20)
 while(@($children | Where-Object { Get-Process -Id $_ -ErrorAction SilentlyContinue }).Count -gt 0 -and [DateTime]::UtcNow -lt $deadline){Start-Sleep -Milliseconds 100}
 Check (@($children | Where-Object { Get-Process -Id $_ -ErrorAction SilentlyContinue }).Count -eq 0) 'The children of a tree are ended'

 # A taskkill that complains (as when a child is already gone or may not be ended) leaves the fallback Kill() to end the process, also for a
 # caller with $ErrorActionPreference = 'Stop' under Windows PowerShell 5.1, where the complaint becomes an error record. The stand-in asks
 # the real taskkill for a process that does not exist, so its error text is real; PowerShell 7 ends the tree without taskkill.
 function global:taskkill.exe { & "$env:WINDIR\System32\taskkill.exe" /PID 2147483647 /T /F }
 try{
  $quiet=[Diagnostics.ProcessStartInfo]::new("$env:WINDIR\System32\ping.exe");$quiet.RedirectStandardOutput=$true
  $lone=Start-Child -StartInfo $quiet -Arguments @('-n','120','127.0.0.1');$started.Add($lone)
  Check (!$lone.HasExited) 'The process to end runs'
  Stop-CadProcessTree $lone
  Check $lone.HasExited 'A complaining taskkill does not keep the process alive'
 }
 finally{Remove-Item -LiteralPath Function:\taskkill.exe -ErrorAction SilentlyContinue}

 # A process that has already exited is no error.
 $done=Start-Child "$env:WINDIR\System32\cmd.exe" @('/d','/c','exit 0');$started.Add($done);$null=$done.WaitForExit(30000)
 Stop-CadProcessTree $done
 Check $done.HasExited 'Ending a process that has exited is no error'
 [pscustomobject]@{passed=$compatChecks.Count;checks=@($compatChecks);powershell=$PSVersionTable.PSVersion.ToString()}
}
finally{
 foreach($p in $started){try{if(!$p.HasExited){$p.Kill()}}catch{};$p.Dispose()}
}
