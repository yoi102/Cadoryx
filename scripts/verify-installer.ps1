param(
    [Parameter(Mandatory=$true)][string]$Installer,
    [string]$Output,
    # A folder with a software opengl32.dll, for machines without a graphics driver; it is put beside the program after its files were checked.
    [string]$SoftwareOpenGl,
    [switch]$AllowUntrustedTestCert,
    [int]$SmokeTimeoutSeconds=420
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'process-compat.ps1')
$cadMsi=(Resolve-Path -LiteralPath $Installer).Path
$cadPackage=Split-Path -Parent $cadMsi
$cadManifest=Get-Content -LiteralPath (Join-Path $cadPackage 'manifest.json') -Raw | ConvertFrom-Json
$cadOutput=if($Output){[IO.Path]::GetFullPath($Output)}else{
    Join-Path $cadPackage ('verification-'+(Get-Date -Format 'yyyyMMdd-HHmmss'))
}
if(Test-Path -LiteralPath $cadOutput){throw 'Choose a new verification output directory.'}
if((Get-FileHash -LiteralPath $cadMsi -Algorithm SHA256).Hash.ToLowerInvariant() -ne $cadManifest.msiSha256){
    throw 'Installer hash differs from the release manifest.'
}
function Assert-CadSignature([string]$Path,[string]$ExpectedThumbprint,[bool]$RequireTimestamp){
    $sig=Get-AuthenticodeSignature -LiteralPath $Path
    $allowed=if($AllowUntrustedTestCert){@('Valid','UnknownError')}else{@('Valid')}
    if($sig.Status -notin $allowed){throw "Signature status invalid for ${Path}: $($sig.Status) ($($sig.StatusMessage))"}
    if($null -eq $sig.SignerCertificate -or $sig.SignerCertificate.Thumbprint -ne $ExpectedThumbprint){throw "Signer differs from the manifest for $Path."}
    if($RequireTimestamp -and !$sig.TimeStamperCertificate){throw "Signature has no timestamp for $Path."}
}
if($cadManifest.signingThumbprint){
    Assert-CadSignature -Path $cadMsi -ExpectedThumbprint $cadManifest.signingThumbprint -RequireTimestamp ([bool]$cadManifest.timestampService)
}
$cadProductName=if($cadManifest.PSObject.Properties['product'] -and $cadManifest.product){$cadManifest.product}else{'Cadoryx'}
$cadEntryExe=if($cadManifest.PSObject.Properties['entryExecutable'] -and $cadManifest.entryExecutable){$cadManifest.entryExecutable}else{'Cadoryx.wpf.exe'}
$cadIsAvalonia=$cadEntryExe -ieq 'Cadoryx.Avalonia.exe'
function GetCadoryxRegistration {
    foreach($key in @('HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall',
                     'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall')){
        Get-ChildItem -Path $key -ErrorAction SilentlyContinue |
            ForEach-Object {Get-ItemProperty $_.PSPath} |
            Where-Object DisplayName -eq $cadProductName
    }
}
if(@(GetCadoryxRegistration).Count){throw "$cadProductName is already installed; refusing to replace it during verification."}
$cadInstall=Join-Path $cadOutput 'Installed'
if(Test-Path -LiteralPath $cadInstall){throw 'Test installation target already exists.'}
New-Item -ItemType Directory -Path $cadOutput | Out-Null
$cadLink=Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\$cadProductName\$cadProductName.lnk"
$cadUserData=Join-Path $env:LOCALAPPDATA 'Cadoryx'
$cadHadData=Test-Path -LiteralPath $cadUserData
$cadInstalled=$false
function RunMsi([string[]]$arguments,[string]$log){
    $args=@($arguments)+@('/qn','/norestart','/L*v',('"'+$log+'"'))
    $process=Start-Process -FilePath msiexec.exe -ArgumentList $args -Wait -PassThru -WindowStyle Hidden
    if($process.ExitCode -ne 0){throw "Windows Installer exited $($process.ExitCode); see $log"}
}
try{
    RunMsi @('/i',('"'+$cadMsi+'"'),('INSTALLFOLDER="'+$cadInstall+'"')) (Join-Path $cadOutput 'install.log')
    $cadInstalled=$true
    if(!(Test-Path -LiteralPath $cadLink)){throw 'Start-menu shortcut was not installed.'}
    if(!@(GetCadoryxRegistration).Count){throw 'Windows uninstall registration is missing.'}
    $cadFiles=@($cadManifest.files)
    foreach($file in $cadFiles){
        $path=Join-Path $cadInstall $file.path
        if(!(Test-Path -LiteralPath $path -PathType Leaf)){throw "Installed file missing: $($file.path)"}
        $hash=(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
        if($hash -ne $file.sha256){throw "Installed file differs: $($file.path)"}
    }
    if($cadManifest.signingThumbprint){
        $payloadBinaries=@(Get-ChildItem -LiteralPath $cadInstall -File -Recurse | Where-Object{$_.Name -match '^Cadoryx\..*\.(exe|dll)$'})
        if(!$payloadBinaries.Count){throw 'No Cadoryx binaries found in installed folder.'}
        foreach($bin in $payloadBinaries){
            Assert-CadSignature -Path $bin.FullName -ExpectedThumbprint $cadManifest.signingThumbprint -RequireTimestamp ([bool]$cadManifest.timestampService)
        }
    }
    if($SoftwareOpenGl){Get-ChildItem -LiteralPath $SoftwareOpenGl -Filter *.dll | Copy-Item -Destination $cadInstall}
    $cadSmoke=Join-Path $cadOutput 'smoke'
    $exe=Join-Path $cadInstall $cadEntryExe
    $start=[Diagnostics.ProcessStartInfo]::new($exe)
    $start.WorkingDirectory=$cadInstall
    $start.UseShellExecute=$false
    $start.CreateNoWindow=$true
    $start.WindowStyle=[Diagnostics.ProcessWindowStyle]::Hidden
    $smokeArgs=if($cadIsAvalonia){@('--self-check',$cadSmoke)}else{@('--smoke',$cadSmoke)}
    Set-CadProcessArguments -StartInfo $start -Arguments $smokeArgs
    Set-CadProcessEnvironment -StartInfo $start -Name 'PATH' -Value "$env:WINDIR\System32;$env:WINDIR"
    Set-CadProcessEnvironment -StartInfo $start -Name 'DOTNET_ROOT' -Value $null
    Set-CadProcessEnvironment -StartInfo $start -Name 'CADORYX_USER_DATA' -Value (Join-Path $cadOutput 'user-data')
    $process=[Diagnostics.Process]::Start($start)
    try{
        if(!$process.WaitForExit($SmokeTimeoutSeconds*1000)){
            Stop-CadProcessTree $process
            throw "Installed desktop smoke timed out after ${SmokeTimeoutSeconds}s."
        }
        if($process.ExitCode -ne 0){throw "Installed desktop smoke exited $($process.ExitCode)"}
    }
    finally{$process.Dispose()}
    if(!$cadIsAvalonia){
        $result=Get-Content -LiteralPath (Join-Path $cadSmoke 'result.txt') -Raw
        if(!$result.StartsWith('PASS:')){throw 'Installed desktop smoke failed.'}
        if((Get-Item -LiteralPath (Join-Path $cadSmoke 'bindings.log')).Length -ne 0){
            throw 'Installed desktop smoke recorded WPF binding errors.'
        }
    }else{
        $selfCheckPath=Join-Path $cadSmoke 'self-check.json'
        if(!(Test-Path -LiteralPath $selfCheckPath -PathType Leaf)){throw 'Installed Avalonia self-check did not write self-check.json.'}
        $selfCheck=Get-Content -LiteralPath $selfCheckPath -Raw | ConvertFrom-Json
        if(!$selfCheck.Passed){throw 'Installed Avalonia self-check reported Passed=false.'}
    }
}
finally{
    if($cadInstalled){
        if($SoftwareOpenGl){Get-ChildItem -LiteralPath $SoftwareOpenGl -Filter *.dll | ForEach-Object{Remove-Item -LiteralPath (Join-Path $cadInstall $_.Name) -ErrorAction SilentlyContinue}}
        RunMsi @('/x',('"'+$cadMsi+'"')) (Join-Path $cadOutput 'uninstall.log')
        if(Test-Path -LiteralPath (Join-Path $cadInstall $cadEntryExe)){
            throw 'Uninstall left the executable behind.'
        }
        if(Test-Path -LiteralPath $cadInstall){
            $remaining=@(Get-ChildItem -LiteralPath $cadInstall -Recurse -Force -ErrorAction SilentlyContinue)
            if($remaining.Count -gt 0){throw "Uninstall left $($remaining.Count) items behind in $cadInstall."}
        }
        if(Test-Path -LiteralPath $cadLink){throw 'Uninstall left the start-menu shortcut behind.'}
        if(@(GetCadoryxRegistration).Count){throw 'Uninstall registration remains.'}
        if($cadHadData -and !(Test-Path -LiteralPath $cadUserData)){
            throw 'Uninstall removed existing Cadoryx user data.'
        }
    }
}
Set-Content -LiteralPath (Join-Path $cadOutput 'result.txt') -Value "PASS: $($cadManifest.fileCount) installed file hashes, signature checks, start-menu/uninstall registration, desktop smoke ($cadEntryExe), clean uninstall and preserved existing user data."
Write-Output "Evidence: $cadOutput"
