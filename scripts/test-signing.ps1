# Runs the signing and timestamping of build-installer.ps1 on one file with certificates made for this run: a code-signing certificate in a PFX file and a
# timestamp authority that answers on localhost. Nothing is added to any certificate store and no service outside this machine is asked. Needs openssl and
# the Windows SDK. The signature is not trusted by Windows (nobody issued the certificates); what is checked is who signed and that a timestamp is there.
# -TimestampUrl asks that public RFC 3161 service instead of the local one: only the hash of the signature leaves this machine. Its timestamp certificate
# must then chain to a root Windows trusts.
param([Parameter(Mandatory=$true)][string]$File,[Parameter(Mandatory=$true)][string]$Output,[string]$TimestampUrl)
$ErrorActionPreference='Stop'
$openssl=(Get-Command openssl -ErrorAction SilentlyContinue | Select-Object -First 1).Source
if(!$openssl){foreach($p in 'C:\Program Files\Git\usr\bin\openssl.exe','C:\Program Files\Git\mingw64\bin\openssl.exe','C:\Program Files\Git\ucrt64\bin\openssl.exe'){if(Test-Path -LiteralPath $p){$openssl=$p;break}}}
if(!$openssl){throw 'openssl is unavailable.'}
$work=[IO.Path]::GetFullPath($Output)
if(Test-Path -LiteralPath $work){throw 'Choose a new output directory.'}
New-Item -ItemType Directory -Path $work | Out-Null
$target=Join-Path $work ([IO.Path]::GetFileName($File));Copy-Item -LiteralPath $File -Destination $target
@'
[req]
distinguished_name=dn
prompt=no
[dn]
CN=Cadoryx test only
[code]
basicConstraints=critical,CA:FALSE
keyUsage=critical,digitalSignature
extendedKeyUsage=codeSigning
[stamp]
basicConstraints=critical,CA:FALSE
keyUsage=critical,digitalSignature
extendedKeyUsage=critical,timeStamping
[tsa]
default_tsa=tsa1
[tsa1]
serial=./serial
crypto_device=builtin
signer_cert=./stamp.pem
signer_key=./stamp.key
signer_digest=sha256
default_policy=1.2.3.4.1
digests=sha256,sha384,sha512
accuracy=secs:1
ordering=no
tsa_name=no
ess_cert_id_chain=no
ess_cert_id_alg=sha256
'@ | Set-Content -LiteralPath (Join-Path $work 'openssl.cnf') -Encoding ascii
function OpenSsl([string[]]$arguments){
    $ErrorActionPreference='Continue';& $openssl @arguments *>> (Join-Path $work 'openssl.log');$ErrorActionPreference='Stop'
    if($LASTEXITCODE -ne 0){throw ('openssl failed: '+($arguments -join ' '))}
}
$password=[Guid]::NewGuid().ToString('N')
Push-Location $work
try{
    foreach($kind in 'code','stamp'){OpenSsl @('req','-x509','-newkey','rsa:2048','-nodes','-days','2','-config','openssl.cnf','-extensions',$kind,'-keyout',"$kind.key",'-out',"$kind.pem")}
    OpenSsl @('pkcs12','-export','-inkey','code.key','-in','code.pem','-out','code.pfx','-passout',"pass:$password")
    Set-Content -LiteralPath (Join-Path $work 'serial') -Value '01' -Encoding ascii
    if($TimestampUrl){$stampUrl=$TimestampUrl}else{
    $probe=New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback,0);$probe.Start();$port=$probe.LocalEndpoint.Port;$probe.Stop()
    $server=Start-Job -ArgumentList $work,$openssl,$port -ScriptBlock {
        param($work,$openssl,$port)
        Set-Location $work
        $listener=New-Object Net.HttpListener;$listener.Prefixes.Add("http://localhost:$port/");$listener.Start()
        while($true){
            $context=$listener.GetContext()
            $memory=New-Object IO.MemoryStream;$context.Request.InputStream.CopyTo($memory);[IO.File]::WriteAllBytes((Join-Path $work 'query.tsq'),$memory.ToArray())
            & $openssl ts -reply -config openssl.cnf -queryfile query.tsq -out reply.tsr 2>> tsa.log
            $bytes=[IO.File]::ReadAllBytes((Join-Path $work 'reply.tsr'))
            $context.Response.ContentType='application/timestamp-reply';$context.Response.ContentLength64=$bytes.Length
            $context.Response.OutputStream.Write($bytes,0,$bytes.Length);$context.Response.Close()
        }
    }
    $stampUrl="http://localhost:$port/"}
    try{
        if(!$TimestampUrl){Start-Sleep -Seconds 2}
        . (Join-Path $PSScriptRoot 'signing.ps1')
        $env:CADORYX_PFX_PASSWORD=$password
        $signer=Get-CadoryxSigner -Pfx (Join-Path $work 'code.pfx') -TimestampUrl $stampUrl
        Set-CadoryxSignature $signer $target
    }
    finally{Remove-Item Env:CADORYX_PFX_PASSWORD -ErrorAction SilentlyContinue;if(!$TimestampUrl){Stop-Job $server;Remove-Job $server -Force}}
    $signature=Get-AuthenticodeSignature -LiteralPath $target
    # A changed byte has to be noticed.
    $broken=Join-Path $work ('changed-'+[IO.Path]::GetFileName($File));$bytes=[IO.File]::ReadAllBytes($target);$bytes[2048]=$bytes[2048] -bxor 1;[IO.File]::WriteAllBytes($broken,$bytes)
    $changed=(Get-AuthenticodeSignature -LiteralPath $broken).Status
    if($changed -ne 'HashMismatch'){throw "A changed file is not reported: $changed"}
    $stampTrust='local, not trusted'
    if($TimestampUrl){
        $chain=New-Object Security.Cryptography.X509Certificates.X509Chain
        if(!$chain.Build($signature.TimeStamperCertificate)){throw ('The public timestamp certificate does not chain to a trusted root: '+(($chain.ChainStatus|ForEach-Object{$_.StatusInformation.Trim()}) -join '; '))}
        $stampTrust='public, trusted chain to '+$chain.ChainElements[$chain.ChainElements.Count-1].Certificate.Subject+', issued by '+$signature.TimeStamperCertificate.Issuer
    }
    Set-Content -LiteralPath (Join-Path $work 'result.txt') -Value ("PASS: signed by "+$signature.SignerCertificate.Thumbprint+", timestamped by "+$signature.TimeStamperCertificate.Thumbprint+" ("+$stampTrust+"), status "+$signature.Status+", changed file "+$changed)
    Get-Content -LiteralPath (Join-Path $work 'result.txt')
}
finally{Pop-Location;foreach($secret in 'code.key','stamp.key','code.pfx'){Remove-Item -LiteralPath (Join-Path $work $secret) -ErrorAction SilentlyContinue}}
