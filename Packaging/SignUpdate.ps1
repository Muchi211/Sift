#requires -Version 7.0
# Signed Sift update manifest. Use the original build account on Windows.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$KeyFile,
    [string]$Msi,
    [switch]$Initialize
)
$ErrorActionPreference='Stop'
$keyPath=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($KeyFile)
$source=Join-Path $PSScriptRoot '..\Core\UpdateKey.txt'
$version=([xml](Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\Sift\Sift.csproj') -Raw)).Project.PropertyGroup.Version
$signer=[System.Security.Cryptography.ECDsa]::Create([System.Security.Cryptography.ECCurve+NamedCurves]::nistP256)
try {
    if($Initialize){
        if((Test-Path -LiteralPath $source) -or (Test-Path -LiteralPath $keyPath)){throw 'A key already exists. Keep the existing update identity.'}
        $protected=[System.Security.Cryptography.ProtectedData]::Protect($signer.ExportPkcs8PrivateKey(),$null,'CurrentUser')
        [IO.File]::WriteAllBytes($keyPath,$protected)
        [IO.File]::WriteAllText($source,[Convert]::ToBase64String($signer.ExportSubjectPublicKeyInfo()))
        return
    }
    $material=[System.Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($keyPath),$null,'CurrentUser')
    $read=0
    $signer.ImportPkcs8PrivateKey($material,[ref]$read)
    if ([Convert]::ToBase64String($signer.ExportSubjectPublicKeyInfo()) -cne (Get-Content -Raw -LiteralPath $source).Trim()) {throw 'Release identity mismatch.'}
    $file=Get-Item -LiteralPath $Msi
    if($file.Name -cne 'Sift-Windows-x64.msi'){throw 'Expected a Sift installer.'}
    $sha=(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    $length=$file.Length
    $message=("SiftWindows-x64","$version","$length","$sha") -join [char]10
    $sig=$signer.SignData([Text.Encoding]::UTF8.GetBytes($message),[System.Security.Cryptography.HashAlgorithmName]::SHA256)
    $info=[ordered]@{Version="$version";Bytes=$length;Sha256=$sha;Signature=[Convert]::ToBase64String($sig)}
    $out=Join-Path $file.DirectoryName "Sift-update.json"
    [IO.File]::WriteAllText($out,($info|ConvertTo-Json -Compress))
    Write-Output "Signed Sift $version update metadata"
}
finally {
    if($material){[Array]::Clear($material,0,$material.Length)}
    $signer.Dispose()
}
