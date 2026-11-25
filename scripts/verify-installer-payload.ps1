# Unpacks an MSI without installing it (an administrative extraction: no registration, no shortcuts) and compares every file with the manifest.
param([Parameter(Mandatory=$true)][string]$Installer,[Parameter(Mandatory=$true)][string]$Output)
$ErrorActionPreference='Stop'
$msi=(Resolve-Path -LiteralPath $Installer).Path
$manifest=[IO.File]::ReadAllText((Join-Path (Split-Path -Parent $msi) 'manifest.json'))|ConvertFrom-Json
$target=[IO.Path]::GetFullPath($Output)
if(Test-Path -LiteralPath $target){throw 'Choose a new output directory.'}
if((Get-FileHash -LiteralPath $msi -Algorithm SHA256).Hash.ToLowerInvariant() -ne $manifest.msiSha256){throw 'Installer hash differs from the manifest.'}
if($manifest.signingThumbprint){
    $signature=Get-AuthenticodeSignature -LiteralPath $msi
    if($signature.SignerCertificate.Thumbprint -ne $manifest.signingThumbprint){throw 'Installer signer differs from the manifest.'}
    if($manifest.timestampService -and !$signature.TimeStamperCertificate){throw 'Installer signature has no timestamp.'}
}
$null=New-Item -ItemType Directory -Path $target
$process=Start-Process -FilePath msiexec.exe -ArgumentList @('/a',('"'+$msi+'"'),'/qn',('TARGETDIR="'+$target+'"')) -Wait -PassThru -WindowStyle Hidden
if($process.ExitCode -ne 0){throw "Windows Installer exited $($process.ExitCode)."}
$program=@(Get-ChildItem -LiteralPath $target -Recurse -Filter 'Cadoryx.wpf.exe')
if($program.Count -ne 1){throw 'The program was not unpacked exactly once.'}
$root=$program[0].DirectoryName
foreach($file in $manifest.files){
    $path=Join-Path $root $file.path
    if(!(Test-Path -LiteralPath $path -PathType Leaf)){throw "File missing: $($file.path)"}
    if((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $file.sha256){throw "File differs: $($file.path)"}
}
$extra=@(Get-ChildItem -LiteralPath $root -Recurse -File).Count-$manifest.fileCount
if($extra -ne 0){throw "The package holds $extra files that the manifest does not list."}
Write-Output "PASS: $($manifest.fileCount) files match the manifest; signed: $([bool]$manifest.signingThumbprint); timestamped: $([bool]$manifest.timestampService)."
