# Shared Windows PowerShell 5.1 and PowerShell 7+ compatibility helpers for Cadoryx scripts.

function Assert-CadArtifactsJunction {
    param([Parameter(Mandatory)][string]$RepoRoot)
    $artifacts = Join-Path $RepoRoot 'artifacts'
    $item = Get-Item -LiteralPath $artifacts -Force -ErrorAction SilentlyContinue
    if (-not $item -or -not ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Repository artifacts junction is missing at '$artifacts'; establish it with tools/ArtifactRetention/Initialize-ArtifactStorage.ps1 (Plan/Apply/Verify) first or pass an explicit output path."
    }
    return $item.FullName
}

function Format-CadCommandLineArgument {
    param([AllowEmptyString()][string]$Value)
    if ($Value.Length -gt 0 -and $Value -notmatch '[\s"]') {
        return $Value
    }
    $escaped = [regex]::Replace($Value, '(\\*)"', '$1$1\"')
    $escaped = [regex]::Replace($escaped, '(\\+)$', '$1$1')
    return '"' + $escaped + '"'
}

function Set-CadProcessArguments {
    param(
        [Parameter(Mandatory)][Diagnostics.ProcessStartInfo]$StartInfo,
        [Parameter(Mandatory)][string[]]$Arguments
    )
    if ($PSVersionTable.PSVersion.Major -ge 7) {
        $StartInfo.ArgumentList.Clear()
        foreach ($arg in $Arguments) {
            $null = $StartInfo.ArgumentList.Add($arg)
        }
    }
    else {
        $StartInfo.Arguments = ($Arguments | ForEach-Object { Format-CadCommandLineArgument $_ }) -join ' '
    }
}

function Set-CadProcessEnvironment {
    # -Value $null removes the variable from the child's environment. The value is not a [string] parameter: PowerShell turns $null passed to
    # one into '', so the variable stayed, empty (2026-12-14).
    param(
        [Parameter(Mandatory)][Diagnostics.ProcessStartInfo]$StartInfo,
        [Parameter(Mandatory)][string]$Name,
        [AllowNull()][object]$Value
    )
    if ($PSVersionTable.PSVersion.Major -ge 7) {
        if ($null -eq $Value) { $null = $StartInfo.Environment.Remove($Name) }
        else { $StartInfo.Environment[$Name] = [string]$Value }
    }
    else {
        if ($null -eq $Value) { $StartInfo.EnvironmentVariables.Remove($Name) }
        else { $StartInfo.EnvironmentVariables[$Name] = [string]$Value }
    }
}

function Remove-CadProcessEnvironmentPattern {
    param(
        [Parameter(Mandatory)][Diagnostics.ProcessStartInfo]$StartInfo,
        [Parameter(Mandatory)][string]$Pattern
    )
    if ($PSVersionTable.PSVersion.Major -ge 7) {
        @($StartInfo.Environment.Keys) | Where-Object { $_ -match $Pattern } | ForEach-Object { $null = $StartInfo.Environment.Remove($_) }
    }
    else {
        @($StartInfo.EnvironmentVariables.Keys) | Where-Object { $_ -match $Pattern } | ForEach-Object { $StartInfo.EnvironmentVariables.Remove($_) }
    }
}

function Stop-CadProcessTree {
    # Each step has its own try: a step that fails (the process already gone, a child that cannot be ended) does not skip the next one
    # (2026-12-14: Windows PowerShell 5.1 turns taskkill's redirected error text into error records, which stop a caller running with
    # $ErrorActionPreference = 'Stop', and the one try around everything then skipped the fallback Kill() and the wait).
    param([Parameter(Mandatory)][Diagnostics.Process]$Process)
    $ErrorActionPreference = 'Continue'
    try { if ($Process.HasExited) { return } } catch { return }
    if ($PSVersionTable.PSVersion.Major -ge 7) {
        try { $Process.Kill($true) } catch { }
    }
    else {
        try { & taskkill.exe /PID $Process.Id /T /F 2>$null | Out-Null } catch { }
    }
    try { if (-not $Process.HasExited) { $Process.Kill() } } catch { }
    try { $null = $Process.WaitForExit(10000) } catch { }
}

function Get-CadSha512Base64 {
    param([Parameter(Mandatory)][string]$FilePath)
    $sha = [Security.Cryptography.SHA512]::Create()
    $stream = [IO.File]::OpenRead($FilePath)
    try {
        return [Convert]::ToBase64String($sha.ComputeHash($stream))
    }
    finally {
        $stream.Dispose()
        $sha.Dispose()
    }
}
