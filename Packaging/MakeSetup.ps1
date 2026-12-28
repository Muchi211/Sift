# Run on Windows with PowerShell 7, after publishing to a fresh directory.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Runtime,
    [Parameter(Mandatory)][string]$BuildDirectory,
    [Parameter(Mandatory)][string]$Destination,
    [Parameter(Mandatory)][string]$Wix
)
$ErrorActionPreference='Stop'
$runtimeFolder=(Resolve-Path -LiteralPath $Runtime).Path
$wixPath=(Resolve-Path -LiteralPath $Wix).Path
foreach($file in @("Sift.exe","Sift.dll","Sift.Core.dll","Sift.ico","Microsoft.ui.xaml.dll","coreclr.dll","Notices\LICENSE-Search.txt","Sift.pri","App.xbf","Filters\multi-onlydomains.txt","Notices\NoMusic-ISC.txt","Notices\HaGeZi-GPL.txt")){
    if(-not (Test-Path -LiteralPath (Join-Path $runtimeFolder $file) -PathType Leaf)){throw "Missing file $file"}
}
if(Test-Path -LiteralPath (Join-Path $runtimeFolder 'Sift-Diagnostics')){throw "Use a clean publish output, without diagnostic files."}
$null=New-Item -ItemType Directory -Path $BuildDirectory,$Destination -Force
$dest=(Resolve-Path -LiteralPath $Destination).Path
$build=(Resolve-Path -LiteralPath $BuildDirectory).Path
$source=Join-Path $build 'Sift.wxs'
$outPath=Join-Path $dest 'Sift-Windows-x64.msi'
$project=[Text.StringBuilder]::new()
function Write-MsiSource([string]$markup){$null=$project.AppendLine($markup)}
function Get-WixName([string]$prefix,[string]$relative) {
    $hash=[Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($relative.ToLowerInvariant()))
    return $prefix+[Convert]::ToHexString($hash).Substring(0,24)
}
function Add-SiftDirectory([string]$directory,[string]$id) {
    $component='C_'+$id
    $keyBytes=[Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes('SiftBrowserApp.'+$component))
    $guid=[Guid]::new([byte[]]$keyBytes[0..15])
    Write-MsiSource ('<Component Id="{0}" Guid="{1}" Bitness="always64">' -f $component,$guid)
    Write-MsiSource ('<RegistryValue Root="HKCU" Key="Software\SiftBrowser\InstalledFiles" Name="{0}" Type="integer" Value="1" KeyPath="yes" />' -f $id)
    Write-MsiSource ('<RemoveFolder Id="R_{0}" On="uninstall" />' -f $id)
    if($id -eq 'INSTALLFOLDER'){
        Write-MsiSource '<Shortcut Id="SiftStart" Directory="ProgramMenuFolder" Name="Sift" Description="Sift browser" Target="[INSTALLFOLDER]Sift.exe" WorkingDirectory="INSTALLFOLDER" Icon="SiftIcon.ico" />'
    }
    foreach($item in (Get-ChildItem -LiteralPath $directory -File | Sort-Object Name)){
        $relative=[IO.Path]::GetRelativePath($runtimeFolder,$item.FullName)
        $key=Get-WixName 'F_' $relative
        Write-MsiSource ('<File Id="{0}" Source="{1}" />' -f $key,[Security.SecurityElement]::Escape($item.FullName))
    }
    Write-MsiSource '</Component>'
    foreach($sub in (Get-ChildItem -LiteralPath $directory -Directory | Sort-Object Name)){
        $key=Get-WixName 'D_' ([IO.Path]::GetRelativePath($runtimeFolder,$sub.FullName))
        Write-MsiSource ('<Directory Id="{0}" Name="{1}">' -f $key,[Security.SecurityElement]::Escape($sub.Name))
        Add-SiftDirectory $sub.FullName $key
        Write-MsiSource '</Directory>'
    }
}
Write-MsiSource '<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs">'
Write-MsiSource '<Package Name="Sift Browser Preview" Manufacturer="Sift for Windows" Version="0.2.0" Language="1033" Scope="perUser" UpgradeCode="FEC017E2-967E-4516-ACF7-7720F39D94F2" InstallerVersion="500" Compressed="yes">'
Write-MsiSource '<MajorUpgrade DowngradeErrorMessage="A more recent version of Sift is already installed." />'
Write-MsiSource '<MediaTemplate EmbedCab="yes" CompressionLevel="medium" />'
Write-MsiSource '<Launch Condition="Installed OR VersionNT64" Message="Sift requires 64-bit Windows 10 version 2004 or newer." />'
Write-MsiSource ('<Icon Id="SiftIcon.ico" SourceFile="{0}" />' -f [Security.SecurityElement]::Escape((Join-Path $runtimeFolder 'Sift.ico')))
Write-MsiSource '<Property Id="ARPPRODUCTICON" Value="SiftIcon.ico" />'
Write-MsiSource '<StandardDirectory Id="ProgramMenuFolder" />'
Write-MsiSource '<StandardDirectory Id="LocalAppDataFolder"><Directory Id="INSTALLFOLDER" Name="SiftBrowserApp">'
Add-SiftDirectory $runtimeFolder 'INSTALLFOLDER'
Write-MsiSource '</Directory></StandardDirectory>'
Write-MsiSource '<Feature Id="SiftFeature" Title="Sift" Level="1" AllowAbsent="no">'
foreach($line in $project.ToString().Split([char]10)){
    if($line -match '^<Component Id="([^"]+)"'){Write-MsiSource ('<ComponentRef Id="{0}" />' -f $Matches[1])}
}
Write-MsiSource '</Feature></Package></Wix>'
[IO.File]::WriteAllText($source,$project.ToString(),[Text.UTF8Encoding]::new($false))
& $wixPath build $source -arch x64 -cabcache (Join-Path $build 'cabs') -pdb (Join-Path $build 'Sift.wixpdb') -out $outPath
if($LASTEXITCODE -ne 0){throw 'MSI build failed'}
Get-Item -LiteralPath $outPath | Select-Object Name,Length
