# Writes licenses/THIRD-PARTY-NOTICES.md: every package whose files are shipped with the application, its version, licence and copyright, and the licence
# texts that the packages carry. Reads the restored application only, so restore Cadoryx.wpf first. Runs on Windows PowerShell 5.1 and PowerShell 7.
param([switch]$Check)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$assetsPath=Join-Path $root 'Cadoryx.wpf/obj/project.assets.json'
if(!(Test-Path -LiteralPath $assetsPath)){throw 'Restore Cadoryx.wpf first.'}
$assets=[IO.File]::ReadAllText($assetsPath)|ConvertFrom-Json
$target=@($assets.targets.PSObject.Properties|Where-Object{$_.Name -like '*/win-x64'})
if($target.Count -ne 1){throw 'The restored application has no win-x64 target.'}
$folders=@($assets.packageFolders.PSObject.Properties|ForEach-Object{$_.Name})
function Shipped($library){
    foreach($kind in 'runtime','native','resource','runtimeTargets'){
        $group=$library.$kind
        if($group -and @($group.PSObject.Properties|Where-Object{!$_.Name.EndsWith('_._')}).Count){return $true}
    }
    return $false
}
function Text($node){if($node -is [string]){return $node.Trim()};if($node){return ([string]$node.InnerText).Trim()};return ''}
$rows=@();$texts=New-Object System.Collections.Specialized.OrderedDictionary
$mit=@'
Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
'@
foreach($entry in @($target[0].Value.PSObject.Properties|Where-Object{$_.Value.type -eq 'package' -and (Shipped $_.Value)}|Sort-Object Name)){
    $id,$version=$entry.Name.Split('/')
    $folder=$null
    foreach($f in $folders){$candidate=Join-Path $f ($id.ToLowerInvariant()+'/'+$version.ToLowerInvariant());if(Test-Path -LiteralPath $candidate){$folder=$candidate;break}}
    if(!$folder){throw "Package folder is missing: $($entry.Name)"}
    $nuspec=[xml][IO.File]::ReadAllText((Get-ChildItem -LiteralPath $folder -Filter *.nuspec|Select-Object -First 1).FullName)
    $meta=$nuspec.package.metadata
    $licence='';$files=@()
    if($meta.license){
        $type=$meta.license.GetAttribute('type');$value=Text $meta.license
        if($type -eq 'expression'){$licence=$value}else{$licence='see text';$files+=(Join-Path $folder $value)}
    }elseif($meta.licenseUrl){$licence=Text $meta.licenseUrl}
    $carried=Join-Path $folder 'licenses'
    if(Test-Path -LiteralPath $carried){
        $files+=@(Get-ChildItem -LiteralPath $carried -Recurse -File|Sort-Object FullName|ForEach-Object FullName)
        if(!$licence){$licence='see text'}
    }
    if(!$licence){throw "Package states no licence: $($entry.Name)"}
    $copyright=((Text $meta.copyright) -replace '\s+',' ').Replace('|','/');if(!$copyright){$copyright=((Text $meta.authors) -replace '\s+',' ').Replace('|','/')}
    $rows+="| $id | $version | $licence | $copyright |"
    foreach($file in $files){
        if(!(Test-Path -LiteralPath $file)){throw "Licence file is missing: $file"}
        $body=([IO.File]::ReadAllText($file)).Replace("`r`n","`n").Trim()
        if(!$texts.Contains($body)){$texts[$body]=New-Object System.Collections.ArrayList}
        $null=$texts[$body].Add("$id ("+$file.Substring($folder.Length).TrimStart('\','/').Replace('\','/')+')')
    }
}
if(!$rows.Count){throw 'No shipped packages were found.'}
$out=New-Object Text.StringBuilder
$null=$out.Append("# Third-party notices`n`nWritten by scripts/update-third-party-notices.ps1 from the restored application. Packages that only take part in the build are not listed. A self-contained installation also ships the .NET runtime and Windows Desktop runtime (MIT, Copyright (c) .NET Foundation and Contributors), whose own notices are installed with them.`n`n| Package | Version | Licence | Copyright or authors |`n|---|---|---|---|`n")
foreach($row in $rows){$null=$out.Append($row+"`n")}
$null=$out.Append("`n## MIT licence`n`nFor the packages above whose licence is MIT, with their copyright lines:`n`n"+$mit.Replace("`r`n","`n").Trim()+"`n")
foreach($key in $texts.Keys){$null=$out.Append("`n## "+(($texts[$key]|Sort-Object -Unique) -join ', ')+"`n`n``````text`n"+$key.Replace('```',"'''")+"`n```````n")}
$path=Join-Path $root 'licenses/THIRD-PARTY-NOTICES.md'
if($Check){
    if(!(Test-Path -LiteralPath $path)-or ([IO.File]::ReadAllText($path)).Replace("`r`n","`n") -cne $out.ToString()){throw 'licenses/THIRD-PARTY-NOTICES.md is out of date; run scripts/update-third-party-notices.ps1.'}
    Write-Output "Up to date: $($rows.Count) packages."
}else{
    [IO.File]::WriteAllText($path,$out.ToString(),(New-Object Text.UTF8Encoding($false)))
    Write-Output "Wrote $($rows.Count) packages and $($texts.Count) licence texts."
}
