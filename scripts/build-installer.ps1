# Runs on Windows PowerShell 5.1 and PowerShell 7. With a thumbprint the own programs and the MSI are signed; with a timestamp service as well the
# signatures stay valid after the certificate expires. Without either the MSI is unsigned, and the manifest says so.
# -ArtifactsPath puts the bin and obj folders of the build there (dotnet --artifacts-path) instead of into the projects' own folders.
param(
    [ValidateSet('Wpf','Avalonia')][string]$Application='Wpf',
    [string]$Version,
    [string]$Output,
    [string]$ArtifactsPath,
    [string]$SigningThumbprint,
    [string]$SigningPfx,
    [string]$TimestampUrl
)
$ErrorActionPreference='Stop'
$cadRoot=Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'process-compat.ps1')
$cadIsAvalonia=$Application -eq 'Avalonia'
# One source for the version: what the application writes (RuntimeBaselineTests keeps the baseline equal to the code).
if(!$Version){$Version=(Get-Content -LiteralPath (Join-Path $cadRoot 'Cadoryx.wpf/runtime-baseline.json') -Raw | ConvertFrom-Json).documentWriterVersion}
if($Output){$cadOutput=[IO.Path]::GetFullPath($Output)}else{
    # The artifacts folder is a junction to the storage drive; it is never made here, and there is no other place to fall back to.
    $cadArtifacts=Assert-CadArtifactsJunction -RepoRoot $cadRoot
    $cadPrefix=if($cadIsAvalonia){'installer-avalonia-'}else{'installer-'}
    $cadOutput=Join-Path $cadArtifacts ($cadPrefix+(Get-Date -Format 'yyyyMMdd-HHmmss'))
}
if($TimestampUrl -and !$SigningThumbprint -and !$SigningPfx){throw 'A timestamp needs a signature; pass -SigningThumbprint or -SigningPfx.'}
function Relative([string]$base,[string]$path){
    $prefix=$base.TrimEnd('\','/')+'\'
    if(!$path.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase)){throw "Not below ${base}: $path"}
    return $path.Substring($prefix.Length)
}
. (Join-Path $PSScriptRoot 'signing.ps1')
$cadSigner=if($SigningThumbprint -or $SigningPfx){Get-CadoryxSigner -Thumbprint $SigningThumbprint -Pfx $SigningPfx -TimestampUrl $TimestampUrl}else{$null}
function SignFile([string]$path){Set-CadoryxSignature $cadSigner $path}
if(Test-Path -LiteralPath $cadOutput){throw 'Choose a new output directory to preserve prior evidence.'}
if($Version -notmatch '^\d+\.\d+\.\d+$'){throw 'MSI version must have three numeric parts.'}
New-Item -ItemType Directory -Path $cadOutput -Force | Out-Null
$cadPublish=Join-Path $cadOutput 'publish'
$cadWxs=Join-Path $cadOutput 'Files.wxs'
$cadEntryExe=if($cadIsAvalonia){'Cadoryx.Avalonia.exe'}else{'Cadoryx.wpf.exe'}
$cadProductName=if($cadIsAvalonia){'Cadoryx (Avalonia)'}else{'Cadoryx'}
$cadWxsSource=if($cadIsAvalonia){'installer/Cadoryx.Avalonia.wxs'}else{'installer/Cadoryx.wxs'}
$cadMsi=Join-Path $cadOutput $(if($cadIsAvalonia){"Cadoryx-Avalonia-$Version-win-x64.msi"}else{"Cadoryx-$Version-win-x64.msi"})
$cadBuild=@();$cadNotices=@{Check=$true;Application=$(if($cadIsAvalonia){'Cadoryx.Avalonia'}else{'Cadoryx.wpf'})}
if($ArtifactsPath){$ArtifactsPath=[IO.Path]::GetFullPath($ArtifactsPath);$cadBuild=@('--artifacts-path',$ArtifactsPath);$cadNotices.ArtifactsPath=$ArtifactsPath}
Push-Location $cadRoot
try{
    dotnet tool restore
    if($LASTEXITCODE -ne 0){throw 'WiX tool restore failed.'}
    $cadPackage=([xml](Get-Content -LiteralPath 'Directory.Build.props' -Raw)).Project.PropertyGroup.OcctWrapperVersion
    $cadBaseline=Get-Content -LiteralPath (Join-Path $cadRoot 'Cadoryx.wpf/runtime-baseline.json') -Raw | ConvertFrom-Json
    if($cadBaseline.documentWriterVersion -ne $Version -or $cadBaseline.occtWrapperPackage -ne $cadPackage){throw 'Runtime baseline does not match the installer version or locked OCCT.Wrapper package.'}
    if($cadIsAvalonia){
        dotnet restore Cadoryx.Avalonia/Cadoryx.Avalonia.csproj --configfile (Join-Path $cadRoot 'NuGet.Config') --locked-mode @cadBuild --nologo -v minimal
        if($LASTEXITCODE -ne 0){throw 'Locked Avalonia restore failed.'}
        dotnet publish Cadoryx.Avalonia/Cadoryx.Avalonia.csproj -c Release --no-restore -o $cadPublish @cadBuild --nologo -v minimal
        if($LASTEXITCODE -ne 0){throw 'Avalonia NativeAOT publish failed.'}
        & (Join-Path $PSScriptRoot 'update-third-party-notices.ps1') @cadNotices
        foreach($relative in @('Cadoryx.Avalonia.exe','Cadoryx.Mcp.exe','LICENSE','occt/manifests/Foundation.json','licenses/MathNet.Numerics/LICENSE.md','licenses/THIRD-PARTY-NOTICES.md')){
            if(!(Test-Path -LiteralPath (Join-Path $cadPublish $relative))){throw "Missing publish payload: $relative"}
        }
        $cadPublishedNotices=Get-Content -LiteralPath (Join-Path $cadPublish 'licenses/THIRD-PARTY-NOTICES.md') -TotalCount 1
        if(!$cadPublishedNotices.StartsWith('# Third-party notices (Avalonia interface)',[StringComparison]::Ordinal)){throw 'Published notices are not the Avalonia notices.'}
    }else{
        dotnet restore Cadoryx.wpf/Cadoryx.wpf.csproj --configfile (Join-Path $cadRoot 'NuGet.Config') --locked-mode -p:SelfContained=true @cadBuild --nologo -v minimal
        if($LASTEXITCODE -ne 0){throw 'Locked self-contained restore failed.'}
        # Shipping WPF payload omits dev-only milestone smoke runners while preserving --smoke for installer verification.
        dotnet publish Cadoryx.wpf/Cadoryx.wpf.csproj -c Release -r win-x64 --self-contained true --no-restore -p:PublishTrimmed=false -p:CadoryxIncludeDevDiagnostics=false -o $cadPublish @cadBuild --nologo -v minimal
        if($LASTEXITCODE -ne 0){throw 'Self-contained publish failed.'}
        & (Join-Path $PSScriptRoot 'update-third-party-notices.ps1') @cadNotices
        foreach($relative in @('Cadoryx.wpf.exe','LICENSE','OCCT.Wrapper.Foundation.dll','occt/manifests/Foundation.json','licenses/MathNet.Numerics/LICENSE.md','licenses/THIRD-PARTY-NOTICES.md')){
            if(!(Test-Path -LiteralPath (Join-Path $cadPublish $relative))){throw "Missing publish payload: $relative"}
        }
        $cadPublishedBaseline=Get-Content -LiteralPath (Join-Path $cadPublish 'runtime-baseline.json') -Raw | ConvertFrom-Json
        if($cadPublishedBaseline.documentWriterVersion -ne $Version -or $cadPublishedBaseline.occtWrapperPackage -ne $cadPackage){throw 'Published runtime baseline does not match the installer version or locked OCCT.Wrapper package.'}
        foreach($relative in @('hostfxr.dll','hostpolicy.dll')){
            if(!(Test-Path -LiteralPath (Join-Path $cadPublish $relative))){throw "Self-contained runtime is missing $relative"}
        }
    }
    $cadSignedFiles=@()
    if($cadSigner){
        # Sign Cadoryx.*.exe/dll recursively, including localized satellite resource assemblies (zh-CN, ja-JP).
        Get-ChildItem -LiteralPath $cadPublish -File -Recurse | Where-Object{$_.Name -match '^Cadoryx\..*\.(exe|dll)$'} | Sort-Object FullName | ForEach-Object{
            SignFile $_.FullName
            $cadSignedFiles+=(Relative $cadPublish $_.FullName).Replace('\','/')
        }
    }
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
    dotnet wix build $cadWxsSource $cadWxs -arch x64 -d "ProductVersion=$Version" -out $cadMsi -pdbtype none
    if($LASTEXITCODE -ne 0){throw 'WiX MSI build failed.'}
    if($cadSigner){SignFile $cadMsi}
    $cadManifest=@($cadFiles | ForEach-Object {
        [ordered]@{path=(Relative $cadPublish $_.FullName).Replace('\','/')
            bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}
    })
    [ordered]@{
        schemaVersion=2;product=$cadProductName;application=$Application;entryExecutable=$cadEntryExe
        version=$Version;runtime='win-x64';selfContained=(!$cadIsAvalonia);nativeAot=$cadIsAvalonia
        occtWrapperVersion=$cadPackage
        signingThumbprint=$(if($cadSigner){$cadSigner.Thumbprint}else{$null})
        timestampService=$(if($TimestampUrl){$TimestampUrl}else{$null})
        signedFiles=$cadSignedFiles
        fileCount=$cadFiles.Count;files=$cadManifest
        msiSha256=(Get-FileHash -LiteralPath $cadMsi -Algorithm SHA256).Hash.ToLowerInvariant()
    } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $cadOutput 'manifest.json') -Encoding utf8
    Write-Output "Installer: $cadMsi"
    Write-Output "Manifest: $(Join-Path $cadOutput 'manifest.json')"
}
finally{Pop-Location}
