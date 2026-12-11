# Unpacks an MSI without installing it (an administrative extraction: no registration, no shortcuts) and compares every file with the manifest.
param(
    [Parameter(Mandatory=$true)][string]$Installer,
    [Parameter(Mandatory=$true)][string]$Output,
    [switch]$AllowUntrustedTestCert
)
$ErrorActionPreference='Stop'
$msi=(Resolve-Path -LiteralPath $Installer).Path
$manifest=[IO.File]::ReadAllText((Join-Path (Split-Path -Parent $msi) 'manifest.json'))|ConvertFrom-Json
$target=[IO.Path]::GetFullPath($Output)
if(Test-Path -LiteralPath $target){throw 'Choose a new output directory.'}
if((Get-FileHash -LiteralPath $msi -Algorithm SHA256).Hash.ToLowerInvariant() -ne $manifest.msiSha256){throw 'Installer hash differs from the manifest.'}
function Assert-CadSignature([string]$Path,[string]$ExpectedThumbprint,[bool]$RequireTimestamp){
    $sig=Get-AuthenticodeSignature -LiteralPath $Path
    $allowed=if($AllowUntrustedTestCert){@('Valid','UnknownError')}else{@('Valid')}
    if($sig.Status -notin $allowed){throw "Signature status invalid for ${Path}: $($sig.Status) ($($sig.StatusMessage))"}
    if($null -eq $sig.SignerCertificate -or $sig.SignerCertificate.Thumbprint -ne $ExpectedThumbprint){throw "Signer differs from the manifest for $Path."}
    if($RequireTimestamp -and !$sig.TimeStamperCertificate){throw "Signature has no timestamp for $Path."}
}
if($manifest.signingThumbprint){
    Assert-CadSignature -Path $msi -ExpectedThumbprint $manifest.signingThumbprint -RequireTimestamp ([bool]$manifest.timestampService)
}
$null=New-Item -ItemType Directory -Path $target
$process=Start-Process -FilePath msiexec.exe -ArgumentList @('/a',('"'+$msi+'"'),'/qn',('TARGETDIR="'+$target+'"')) -Wait -PassThru -WindowStyle Hidden
if($process.ExitCode -ne 0){throw "Windows Installer exited $($process.ExitCode)."}
$entryExe=if($manifest.PSObject.Properties['entryExecutable'] -and $manifest.entryExecutable){$manifest.entryExecutable}else{'Cadoryx.wpf.exe'}
$program=@(Get-ChildItem -LiteralPath $target -Recurse -Filter $entryExe)
if($program.Count -ne 1){throw "The program ($entryExe) was not unpacked exactly once."}
$root=$program[0].DirectoryName
foreach($file in $manifest.files){
    $path=Join-Path $root $file.path
    if(!(Test-Path -LiteralPath $path -PathType Leaf)){throw "File missing: $($file.path)"}
    if((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $file.sha256){throw "File differs: $($file.path)"}
}
if($manifest.signingThumbprint){
    $payloadBinaries=@(Get-ChildItem -LiteralPath $root -File -Recurse | Where-Object{$_.Name -match '^Cadoryx\..*\.(exe|dll)$'})
    if(!$payloadBinaries.Count){throw 'No Cadoryx binaries found in unpacked payload.'}
    foreach($bin in $payloadBinaries){
        Assert-CadSignature -Path $bin.FullName -ExpectedThumbprint $manifest.signingThumbprint -RequireTimestamp ([bool]$manifest.timestampService)
    }
}
$extra=@(Get-ChildItem -LiteralPath $root -Recurse -File).Count-$manifest.fileCount
if($extra -ne 0){throw "The package holds $extra files that the manifest does not list."}
Write-Output "PASS: $($manifest.fileCount) files match the manifest ($entryExe); signed: $([bool]$manifest.signingThumbprint); timestamped: $([bool]$manifest.timestampService)."
