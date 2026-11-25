# Signing of the own programs and the MSI, shared by build-installer.ps1 and test-signing.ps1. The certificate is one of the current user's store (by
# thumbprint) or a PFX file, whose password comes from the environment variable CADORYX_PFX_PASSWORD so that it is on no command line of ours.
function Get-CadoryxSigner {
    param([string]$Thumbprint,[string]$Pfx,[string]$TimestampUrl)
    if($Thumbprint -and $Pfx){throw 'Sign with a thumbprint or a PFX file, not both.'}
    if($TimestampUrl -and $TimestampUrl -notmatch '^https?://'){throw 'The timestamp service must be an http or https address.'}
    if($Thumbprint){$certificate=Get-Item -LiteralPath ("Cert:\CurrentUser\My\"+$Thumbprint) -ErrorAction Stop;$hasKey=$certificate.HasPrivateKey}
    else{
        $path=(Resolve-Path -LiteralPath $Pfx).Path
        $certificate=New-Object Security.Cryptography.X509Certificates.X509Certificate2($path,$env:CADORYX_PFX_PASSWORD,[Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet)
        $hasKey=$certificate.HasPrivateKey
    }
    $usage=@($certificate.Extensions | Where-Object{$_ -is [Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]} | ForEach-Object{$_.EnhancedKeyUsages} | ForEach-Object{$_.Value})
    if(!$hasKey -or $usage -notcontains '1.3.6.1.5.5.7.3.3'){throw 'The selected certificate needs a private key and code-signing usage.'}
    $tool=Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin' -Filter signtool.exe -Recurse |
        Where-Object { $_.FullName -match '\\x64\\signtool.exe$' } | Sort-Object FullName -Descending | Select-Object -First 1
    if(!$tool){throw 'Windows SDK x64 signtool.exe is unavailable.'}
    return [pscustomobject]@{Thumbprint=$certificate.Thumbprint;Pfx=$(if($Pfx){$path}else{$null});TimestampUrl=$TimestampUrl;Tool=$tool.FullName}
}
function Set-CadoryxSignature {
    param($Signer,[string]$Path)
    $arguments=@('sign','/fd','SHA256')
    if($Signer.Pfx){$arguments+=@('/f',$Signer.Pfx);if($env:CADORYX_PFX_PASSWORD){$arguments+=@('/p',$env:CADORYX_PFX_PASSWORD)}}else{$arguments+=@('/sha1',$Signer.Thumbprint,'/s','My')}
    if($Signer.TimestampUrl){$arguments+=@('/tr',$Signer.TimestampUrl,'/td','SHA256')}
    & $Signer.Tool @arguments $Path
    if($LASTEXITCODE -ne 0){throw "Signing failed: $Path"}
    $signature=Get-AuthenticodeSignature -LiteralPath $Path
    if($signature.SignerCertificate.Thumbprint -ne $Signer.Thumbprint){throw "The signer does not match the requested certificate: $Path"}
    if($Signer.TimestampUrl -and !$signature.TimeStamperCertificate){throw "The signature carries no timestamp: $Path"}
}
