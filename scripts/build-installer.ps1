# Runs on Windows PowerShell 5.1 and PowerShell 7. With a thumbprint the own programs and the MSI are signed; with a timestamp service as well the
# signatures stay valid after the certificate expires. Without either the MSI is unsigned, and the manifest says so.
param(
    [string]$Version,
    [string]$Output,
    [string]$SigningThumbprint,
    [string]$TimestampUrl
)
$ErrorActionPreference='Stop'
$cadRoot=Split-Path -Parent $PSScriptRoot
# One source for the version: what the application writes (RuntimeBaselineTests keeps the baseline equal to the code).
if(!$Version){$Version=(Get-Content -LiteralPath (Join-Path $cadRoot 'Cadoryx.wpf/runtime-baseline.json') -Raw | ConvertFrom-Json).documentWriterVersion}
if($Output){$cadOutput=[IO.Path]::GetFullPath($Output)}else{
    # The artifacts folder is a junction to the storage drive; it is never made here, and there is no other place to fall back to.
    $cadArtifacts=Get-Item -LiteralPath (Join-Path $cadRoot 'artifacts') -ErrorAction SilentlyContinue
    if(!$cadArtifacts -or !($cadArtifacts.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'The artifacts junction is not set up; pass -Output.'}
    $cadOutput=Join-Path $cadArtifacts.FullName ('installer-'+(Get-Date -Format 'yyyyMMdd-HHmmss'))
}
if($TimestampUrl -and !$SigningThumbprint){throw 'A timestamp needs a signature; pass -SigningThumbprint.'}
if($TimestampUrl -and $TimestampUrl -notmatch '^https?://'){throw 'The timestamp service must be an http or https address.'}
function Relative([string]$base,[string]$path){
    $prefix=$base.TrimEnd('\','/')+'\'
    if(!$path.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase)){throw "Not below ${base}: $path"}
    return $path.Substring($prefix.Length)
}
$cadSigner=$null;$cadSignTool=$null
if($SigningThumbprint){
    $cadSigner=Get-Item -LiteralPath ("Cert:\CurrentUser\My\"+$SigningThumbprint) -ErrorAction Stop
    if(!$cadSigner.HasPrivateKey -or !@($cadSigner.EnhancedKeyUsageList | Where-Object ObjectId -eq '1.3.6.1.5.5.7.3.3').Count){
        throw 'The selected certificate needs a private key and code-signing usage.'
    }
    $cadSignTool=Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin' -Filter signtool.exe -Recurse |
        Where-Object { $_.FullName -match '\\x64\\signtool.exe$' } | Sort-Object FullName -Descending | Select-Object -First 1
    if(!$cadSignTool){throw 'Windows SDK x64 signtool.exe is unavailable.'}
}
function SignFile([string]$path){
    $arguments=@('sign','/sha1',$cadSigner.Thumbprint,'/s','My','/fd','SHA256')
    if($TimestampUrl){$arguments+=@('/tr',$TimestampUrl,'/td','SHA256')}
    & $cadSignTool.FullName @arguments $path
    if($LASTEXITCODE -ne 0){throw "Signing failed: $path"}
    $signature=Get-AuthenticodeSignature -LiteralPath $path
    if($signature.SignerCertificate.Thumbprint -ne $cadSigner.Thumbprint){throw "The signer does not match the requested certificate: $path"}
    if($TimestampUrl -and !$signature.TimeStamperCertificate){throw "The signature carries no timestamp: $path"}
}
if(Test-Path -LiteralPath $cadOutput){throw 'Choose a new output directory to preserve prior evidence.'}
if($Version -notmatch '^\d+\.\d+\.\d+$'){throw 'MSI version must have three numeric parts.'}
New-Item -ItemType Directory -Path $cadOutput -Force | Out-Null
$cadPublish=Join-Path $cadOutput 'publish'
$cadWxs=Join-Path $cadOutput 'Files.wxs'
$cadMsi=Join-Path $cadOutput "Cadoryx-$Version-win-x64.msi"
Push-Location $cadRoot
try{
    dotnet tool restore
    if($LASTEXITCODE -ne 0){throw 'WiX tool restore failed.'}
    dotnet restore Cadoryx.wpf/Cadoryx.wpf.csproj --configfile (Join-Path $cadRoot 'NuGet.Config') --locked-mode -p:SelfContained=true --nologo -v minimal
    if($LASTEXITCODE -ne 0){throw 'Locked self-contained restore failed.'}
    dotnet publish Cadoryx.wpf/Cadoryx.wpf.csproj -c Release -r win-x64 --self-contained true --no-restore -p:PublishTrimmed=false -o $cadPublish --nologo -v minimal
    if($LASTEXITCODE -ne 0){throw 'Self-contained publish failed.'}
    & (Join-Path $PSScriptRoot 'update-third-party-notices.ps1') -Check
    foreach($relative in @('Cadoryx.wpf.exe','LICENSE','OCCT.Wrapper.Foundation.dll','occt/manifests/Foundation.json','licenses/MathNet.Numerics/LICENSE.md','licenses/THIRD-PARTY-NOTICES.md')){
        if(!(Test-Path -LiteralPath (Join-Path $cadPublish $relative))){throw "Missing publish payload: $relative"}
    }
    $cadBaseline=Get-Content -LiteralPath (Join-Path $cadPublish 'runtime-baseline.json') -Raw | ConvertFrom-Json
    $cadPackage=([xml](Get-Content -LiteralPath 'Directory.Build.props' -Raw)).Project.PropertyGroup.OcctWrapperVersion
    # OCCT.Wrapper payloads (OCCT.Wrapper.*.Native.dll, OCCT toolkits, occt/manifests) are hash-checked by OcctRuntime.Initialize.
    if($cadBaseline.documentWriterVersion -ne $Version -or $cadBaseline.occtWrapperPackage -ne $cadPackage){throw 'Runtime baseline does not match the installer version or locked OCCT.Wrapper package.'}
    foreach($relative in @('hostfxr.dll','hostpolicy.dll')){
        if(!(Test-Path -LiteralPath (Join-Path $cadPublish $relative))){throw "Self-contained runtime is missing $relative"}
    }
    if($cadSigner){Get-ChildItem -LiteralPath $cadPublish -File | Where-Object{$_.Name -match '^Cadoryx\..*\.(exe|dll)$'} | ForEach-Object{SignFile $_.FullName}}
    $cadFiles=@(Get-ChildItem -LiteralPath $cadPublish -File -Recurse | Sort-Object FullName)
    function StableId([string]$prefix,[string]$path){
        $bytes=[Text.Encoding]::UTF8.GetBytes($path.ToLowerInvariant().Replace('\','/'))
        $sha=[Security.Cryptography.SHA256]::Create()
        try{return $prefix+[BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-','').Substring(0,16)}finally{$sha.Dispose()}
    }
    $cadXml=[Xml.XmlDocument]::new()
    $cadXml.AppendChild($cadXml.CreateXmlDeclaration('1.0','utf-8',$null)) | Out-Null
    $cadNs='http://wixtoolset.org/schemas/v4/wxs'
    function AddElement([Xml.XmlNode]$parent,[string]$name,[hashtable]$attributes){
        $node=$cadXml.CreateElement($name,$cadNs)
        foreach($key in $attributes.Keys){$node.SetAttribute($key,[string]$attributes[$key])}
        $parent.AppendChild($node) | Out-Null
        return $node
    }
    $root=$cadXml.CreateElement('Wix',$cadNs)
    $cadXml.AppendChild($root) | Out-Null
    $fragment=AddElement $root 'Fragment' @{}
    $directoryRef=AddElement $fragment 'DirectoryRef' @{Id='INSTALLFOLDER'}
    $groupFragment=AddElement $root 'Fragment' @{}
    $group=AddElement $groupFragment 'ComponentGroup' @{Id='ApplicationFiles'}
    $directories=@{}
    foreach($file in $cadFiles){
        $relative=Relative $cadPublish $file.FullName
        $parts=$relative.Split([IO.Path]::DirectorySeparatorChar)
        $parent=$directoryRef
        $key=''
        for($i=0;$i -lt $parts.Length-1;$i++){
            $key=if($key){$key+'\'+$parts[$i]}else{$parts[$i]}
            if(!$directories.ContainsKey($key)){
                $directories[$key]=AddElement $parent 'Directory' @{Id=(StableId 'D' $key);Name=$parts[$i]}
            }
            $parent=$directories[$key]
        }
        $path=$relative.Replace('\','/')
        $componentId=StableId 'C' $path
        $component=AddElement $parent 'Component' @{Id=$componentId;Guid='*'}
        $null=AddElement $component 'File' @{Id=(StableId 'F' $path);Source=$file.FullName;KeyPath='yes'}
        $null=AddElement $group 'ComponentRef' @{Id=$componentId}
    }
    $cadXml.Save($cadWxs)
    dotnet wix build installer/Cadoryx.wxs $cadWxs -arch x64 -d "ProductVersion=$Version" -out $cadMsi -pdbtype none
    if($LASTEXITCODE -ne 0){throw 'WiX MSI build failed.'}
    if($cadSigner){SignFile $cadMsi}
    $cadManifest=@($cadFiles | ForEach-Object {
        [ordered]@{path=(Relative $cadPublish $_.FullName).Replace('\','/')
            bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}
    })
    [ordered]@{
        schemaVersion=1;product='Cadoryx';version=$Version;runtime='win-x64';selfContained=$true
        occtWrapperVersion=$cadPackage
        signingThumbprint=$(if($cadSigner){$cadSigner.Thumbprint}else{$null})
        timestampService=$(if($TimestampUrl){$TimestampUrl}else{$null})
        fileCount=$cadFiles.Count;files=$cadManifest
        msiSha256=(Get-FileHash -LiteralPath $cadMsi -Algorithm SHA256).Hash.ToLowerInvariant()
    } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $cadOutput 'manifest.json') -Encoding utf8
    Write-Output "Installer: $cadMsi"
    Write-Output "Manifest: $(Join-Path $cadOutput 'manifest.json')"
}
finally{Pop-Location}
