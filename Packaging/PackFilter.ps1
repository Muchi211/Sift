#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$SourceFile,
    [Parameter(Mandatory)][string]$OutputFile
)
$ErrorActionPreference = 'Stop'

# SFD1 keeps the pinned list in its original order. The penultimate DNS
# label is almost sorted, so store its shared prefix with the preceding row.
# Compress each column separately to keep unrelated strings apart.
$raw = [IO.File]::ReadAllBytes($SourceFile)
if ($raw.Length -ne 3900401 -or (Get-FileHash -LiteralPath $SourceFile -Algorithm SHA256).Hash -ne
    'B208BCF7739705CBEA9FFE0C90907588025B79FD84D62CA34CFB6011D924D930') {
    throw 'Unexpected domain list. Review the pinned bytes before packing.'
}
$ascii = [Text.Encoding]::ASCII
$header = 137
$lines = $ascii.GetString($raw, $header, $raw.Length - $header - 1).Split("`n")
$prefixes = [byte[]]::new($lines.Length)
$stems = [Text.StringBuilder]::new()
$ends = [Text.StringBuilder]::new()
$starts = [Text.StringBuilder]::new()
$previous = ''
for ($i = 0; $i -lt $lines.Length; $i++) {
    $line = $lines[$i]
    $dot = $line.LastIndexOf('.')
    $first = $line.LastIndexOf('.', $dot - 1) + 1
    $stem = $line.Substring($first, $dot - $first)
    $shared = 0
    while ($shared -lt $previous.Length -and $shared -lt $stem.Length -and $previous[$shared] -ceq $stem[$shared]) {
        $shared++
    }
    $prefixes[$i] = $shared
    $null = $stems.Append($stem.Substring($shared)).Append("`n")
    $null = $ends.Append($line.Substring($dot + 1)).Append("`n")
    $null = $starts.Append($line.Substring(0, [Math]::Max(0, $first - 1))).Append("`n")
    $previous = $stem
}

function Write-FilterColumn([byte[]]$Bytes) {
    $packed = [IO.MemoryStream]::new()
    try {
        $codec = [IO.Compression.BrotliStream]::new($packed, [IO.Compression.CompressionLevel]::SmallestSize, $true)
        try { $codec.Write($Bytes, 0, $Bytes.Length) } finally { $codec.Dispose() }
        $writer.Write([int]$packed.Length)
        $packed.WriteTo($writer.BaseStream)
    } finally { $packed.Dispose() }
}
$writer = [IO.BinaryWriter]::new([IO.File]::Open($OutputFile, [IO.FileMode]::CreateNew))
try {
    $writer.Write($ascii.GetBytes('SFD1'))
    $writer.Write($raw, 0, $header)
    Write-FilterColumn $prefixes
    Write-FilterColumn ($ascii.GetBytes($stems.ToString()))
    Write-FilterColumn ($ascii.GetBytes($ends.ToString()))
    Write-FilterColumn ($ascii.GetBytes($starts.ToString()))
} finally { $writer.Dispose() }
