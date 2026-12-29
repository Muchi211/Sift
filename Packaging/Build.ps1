#requires -Version 7.0
[CmdletBinding()]
param(
    [string]$Destination = 'artifacts',
    [string]$Wix,
    [string]$SevenZip,
    [switch]$LiveChecks
)
$ErrorActionPreference = 'Stop'
if (-not $IsWindows -or -not [Environment]::Is64BitProcess) {
    throw 'Build on Windows with 64-bit PowerShell 7.'
}
$root = (Get-Item -LiteralPath $PSScriptRoot).Parent.FullName
$out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
if (Test-Path -LiteralPath $out) {
    throw "Choose a new output folder to keep old builds and profiles separate. Existing path $out"
}
if ($SevenZip) { $SevenZip = (Resolve-Path -LiteralPath $SevenZip).Path }
if ($Wix) { $Wix = (Resolve-Path -LiteralPath $Wix).Path }
$null = New-Item -Path $out -ItemType Directory
$runtime = Join-Path $out 'runtime'
$publish = Join-Path $out 'publish'
$target = Join-Path $out 'Sift-Portable-x64.zip'
Push-Location -LiteralPath $root
try {
    dotnet restore Checks/Checks.csproj --locked-mode
    if ($LASTEXITCODE) { throw 'Could not restore the test dependencies.' }
    $options = @()
    if ($LiveChecks) { $options = @('--network', '--extensions') }
    dotnet run --project Checks/Checks.csproj -c Release --no-restore -- @options
    if ($LASTEXITCODE) { throw 'Checks failed.' }
    dotnet restore Sift/Sift.csproj --locked-mode -p:Platform=x64 -m:1
    if ($LASTEXITCODE) { throw 'Could not restore the app dependencies.' }
    dotnet publish Sift/Sift.csproj -m:1 -c Release -p:Platform=x64 -p:DebugSymbols=false -p:DebugType=None -r win-x64 --self-contained true -o $publish --no-restore
    if ($LASTEXITCODE) { throw 'Publishing failed.' }
    # Stage only distributable runtime files. Keep optional CLR dump and debugger
    # tools in the developer publish directory, never modify the SDK or source.
    & ./Packaging/Stage.ps1 -Published $publish -Runtime $runtime
    foreach ($name in @('Sift.exe','Sift.dll','Sift.PdfText.exe','Sift.PdfText.dll','Sift.PdfText.deps.json','Sift.PdfText.runtimeconfig.json','UglyToad.PdfPig.dll.br','UglyToad.PdfPig.Fonts.dll.br','QrCodeGenerator.dll','Notices\QrCodeGenerator.txt','Notices\Readability.txt','Notices\PdfPig.txt','SiftMark.png','Sift.pri','App.xbf','Start-here.txt','Notices\LICENSE-Search.txt','Notices\Sift.txt','Notices\NoMusic-ISC.txt','Notices\HaGeZi-GPL.txt','Notices\HaramBlur-AGPL.txt','AddOns\HaramBlur\dist\content.js','AddOns\HaramBlur\src\content.js','Filters\multi-onlydomains.txt.br','WebView2Loader.dll')) {
        if (-not (Test-Path -LiteralPath (Join-Path $runtime $name) -PathType Leaf)) {
            throw "Missing $name in the release."
        }
    }
    if (!$SevenZip) {
        [IO.Compression.ZipFile]::CreateFromDirectory($runtime,$target,[IO.Compression.CompressionLevel]::SmallestSize,$false)
    }
    if ($SevenZip) {
        $archive = Join-Path $out 'Sift-Portable-x64.7z'
        Push-Location -LiteralPath $runtime
        try {
            # Use standard Deflate for Windows Explorer. Repeated passes save space on native libraries.
            & $SevenZip a -tzip -mm=Deflate -mx=9 -mfb=258 -mpass=12 -mmt=2 -mtc=off $target '.\*'
            if ($LASTEXITCODE) { throw 'Portable ZIP compression failed.' }
            & $SevenZip t $target
            if ($LASTEXITCODE) { throw 'Portable ZIP integrity check failed.' }
            & $SevenZip a -t7z -mx=9 -myx=9 -m0=LZMA2:d=128m:fb=273:lc=4 -ms=on -mqs=on -mmt=2 -mtc=off -mta=off $archive '.\*'
            if ($LASTEXITCODE) { throw 'Portable archive compression failed.' }
            & $SevenZip t $archive
            if ($LASTEXITCODE) { throw 'Portable archive integrity check failed.' }
        } finally { Pop-Location }
        Get-FileHash -LiteralPath $archive -Algorithm SHA256
    }
    Get-FileHash -LiteralPath $target -Algorithm SHA256
    if ($Wix) {
        & ./Packaging/MakeSetup.ps1 -Runtime $runtime -BuildDirectory (Join-Path $out 'msi') -Destination $out -Wix $Wix
        Get-FileHash -LiteralPath (Join-Path $out 'Sift-Windows-x64.msi') -Algorithm SHA256
    }
}
finally {
    Pop-Location
}
