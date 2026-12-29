#requires -Version 7.0
# Package the published application into a fresh directory for distribution.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Published,
    [Parameter(Mandatory)][string]$Runtime
)
$ErrorActionPreference = 'Stop'
$source = (Get-Item -LiteralPath $Published).FullName
$destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Runtime)
if (Test-Path -LiteralPath $destination) { throw 'Choose a new staging directory.' }
if ($destination.StartsWith($source + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Stage outside the published tree.' }
foreach ($name in 'Sift','Sift.PdfText') {
    $settings = Get-Content -LiteralPath (Join-Path $source "$name.runtimeconfig.json") -Raw | ConvertFrom-Json
    $external = $settings.runtimeOptions.framework.name -eq 'Microsoft.NETCore.App'
    if ($external -or $settings.runtimeOptions.includedFrameworks.name -notcontains 'Microsoft.NETCore.App') { throw "Unexpected .NET runtime selection for $name" }
}
if (!(Test-Path -LiteralPath (Join-Path $source 'coreclr.dll'))) {
    throw 'The runtime files do not match the requested edition.'
}
$filter = 'Filters\multi-onlydomains.txt'
if ((Get-FileHash -LiteralPath (Join-Path $source $filter)).Hash -ne 'B208BCF7739705CBEA9FFE0C90907588025B79FD84D62CA34CFB6011D924D930') {
    throw 'Review the filter list before packaging.'
}
$files = Get-ChildItem -LiteralPath $source -Recurse -File -Force
foreach ($file in $files) {
    $relative = [IO.Path]::GetRelativePath($source, $file.FullName)
    if ($relative -match '^(createdump\.exe|mscordaccore(?:_amd64_amd64_[0-9.]+)?\.dll|mscordbi\.dll|Microsoft\.DiaSymReader\.Native\.amd64\.dll)$') { continue }
    if ($relative -match '(^|\\)(Sift-Diagnostics|Profiles|session\.json|.*\.dpapi|.*\.pdb)($|\\)') {
        throw "Unexpected file in publish folder: $relative"
    }
    $path = Join-Path $destination $relative
    $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
    if ($relative -eq $filter) {
        & "$PSScriptRoot/PackFilter.ps1" -SourceFile $file.FullName -OutputFile "$path.br"
        continue
    }
    if ($relative -notin @('UglyToad.PdfPig.dll', 'UglyToad.PdfPig.Fonts.dll')) {
        [IO.File]::Copy($file.FullName, $path)
        continue
    }
    $bytes = [IO.File]::ReadAllBytes($file.FullName)
    $output = [IO.File]::Open("$path.br", [IO.FileMode]::CreateNew)
    try {
        # Sift.PdfText checks the decoded size and SHA-256 before using the
        # original library. Keep all maps, fonts and language support intact.
        $output.Write([BitConverter]::GetBytes([int]$bytes.Length))
        $output.Write([Security.Cryptography.SHA256]::HashData($bytes))
        $codec = [IO.Compression.BrotliStream]::new($output, [IO.Compression.CompressionLevel]::SmallestSize)
        try { $codec.Write($bytes, 0, $bytes.Length) } finally { $codec.Dispose() }
    } finally { $output.Dispose() }
}
