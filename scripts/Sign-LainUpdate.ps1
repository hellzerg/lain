[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9]+\.[0-9]+$')]
    [string] $Version,

    [Parameter(Mandatory = $true)]
    [ValidateScript({ Test-Path -LiteralPath $_ -PathType Leaf })]
    [string] $ExePath,

    [Parameter(Mandatory = $true)]
    [ValidateScript({ Test-Path -LiteralPath $_ -PathType Leaf })]
    [string] $PrivateKeyPath,

    [Parameter(Mandatory = $true)]
    [string] $OutputPath
)

$ErrorActionPreference = 'Stop'

$parsedVersion = [Version]::Parse($Version)
if ($parsedVersion.Build -ne -1 -or $parsedVersion.Revision -ne -1 -or $parsedVersion.ToString(2) -cne $Version) {
    throw 'Version must use the exact major.minor format, for example 4.1.'
}

$assetName = "Lain-$Version.exe"
$asset = Get-Item -LiteralPath $ExePath
if ($asset.Name -cne $assetName) {
    throw "The release executable must be named exactly '$assetName'."
}
if ($asset.Length -le 0 -or $asset.Length -gt 256MB) {
    throw 'The release executable must be between 1 byte and 256 MiB.'
}

$sha256 = (Get-FileHash -LiteralPath $asset.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
$payload = "LAIN-UPDATE-MANIFEST-V1`nversion=$Version`nasset=$assetName`nsha256=$sha256`n"
$payloadBytes = [Text.Encoding]::ASCII.GetBytes($payload)

$rsa = New-Object Security.Cryptography.RSACryptoServiceProvider -ArgumentList 3072
$sha = [Security.Cryptography.SHA256]::Create()
try {
    $rsa.PersistKeyInCsp = $false
    $rsa.FromXmlString([IO.File]::ReadAllText((Resolve-Path -LiteralPath $PrivateKeyPath).Path, [Text.Encoding]::ASCII))
    if ($rsa.KeySize -ne 3072) {
        throw 'The update-signing key must be at least 3072 bits.'
    }

    $signature = $rsa.SignData($payloadBytes, $sha)
    $manifest = $payload + 'signature=' + [Convert]::ToBase64String($signature) + "`n"
    $output = [IO.Path]::GetFullPath($OutputPath)
    $outputDirectory = [IO.Path]::GetDirectoryName($output)
    if (-not [IO.Directory]::Exists($outputDirectory)) {
        [IO.Directory]::CreateDirectory($outputDirectory) | Out-Null
    }
    [IO.File]::WriteAllText($output, $manifest, [Text.Encoding]::ASCII)

    Write-Output "Signed update manifest written to: $output"
    Write-Output "Version: $Version"
    Write-Output "Asset: $assetName"
    Write-Output "SHA-256: $sha256"
}
finally {
    if ($signature) { [Array]::Clear($signature, 0, $signature.Length) }
    [Array]::Clear($payloadBytes, 0, $payloadBytes.Length)
    $sha.Dispose()
    $rsa.Dispose()
}
