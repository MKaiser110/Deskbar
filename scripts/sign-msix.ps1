param(
    [string]$PackagePath,
    [string]$PfxPath,
    [string]$CertificateThumbprint,
    [string]$TimestampUrl = 'http://timestamp.digicert.com',
    [ValidateSet('CurrentUser', 'LocalMachine')]
    [string]$CertificateStoreLocation = 'LocalMachine'
)

$ErrorActionPreference = 'Stop'

$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$package = if ([string]::IsNullOrWhiteSpace($PackagePath)) {
    [xml]$buildProperties = Get-Content -LiteralPath (Join-Path $repositoryRoot 'Directory.Build.props')
    $versionNodes = $buildProperties.SelectNodes('/Project/PropertyGroup/Version')
    if ($versionNodes.Count -ne 1 -or $versionNodes[0].InnerText -notmatch '^\d+\.\d+\.\d+$') {
        throw 'Directory.Build.props must define exactly one three-part semantic Version.'
    }
    Join-Path $repositoryRoot "artifacts\msix\Deskbar-$($versionNodes[0].InnerText)-x64.msix"
} else {
    (Resolve-Path -LiteralPath $PackagePath).Path
}

if (-not (Test-Path -LiteralPath $package)) {
    throw "MSIX package not found: $package"
}
if ([string]::IsNullOrWhiteSpace($PfxPath) -eq [string]::IsNullOrWhiteSpace($CertificateThumbprint)) {
    throw 'Specify exactly one of PfxPath or CertificateThumbprint.'
}

$sdkRoot = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
$signTool = Get-ChildItem -LiteralPath $sdkRoot -Directory |
    Where-Object { $_.Name -match '^10\.\d+\.\d+\.\d+$' } |
    Sort-Object { [version]$_.Name } -Descending |
    ForEach-Object {
        $candidate = Join-Path $_.FullName 'x64\signtool.exe'
        if (Test-Path -LiteralPath $candidate) {
            return $candidate
        }
    } |
    Select-Object -First 1

if ([string]::IsNullOrWhiteSpace($signTool)) {
    throw 'Windows SDK x64 SignTool.exe was not found.'
}

$arguments = @('sign', '/fd', 'SHA256', '/td', 'SHA256', '/tr', $TimestampUrl, '/d', 'Deskbar')
if (-not [string]::IsNullOrWhiteSpace($PfxPath)) {
    $resolvedPfx = (Resolve-Path -LiteralPath $PfxPath).Path
    $password = $env:DESKBAR_PFX_PASSWORD
    if ([string]::IsNullOrEmpty($password)) {
        throw 'DESKBAR_PFX_PASSWORD must contain the PFX password; never pass it on the command line.'
    }

    $arguments += @('/f', $resolvedPfx, '/p', $password)
} else {
    $arguments += @('/sha1', $CertificateThumbprint)
    if ($CertificateStoreLocation -eq 'LocalMachine') {
        $arguments += '/sm'
    }
}
$arguments += $package

& $signTool @arguments
if ($LASTEXITCODE -ne 0) {
    throw "SignTool failed with exit code $LASTEXITCODE."
}

& $signTool verify /pa /all /v $package
if ($LASTEXITCODE -ne 0) {
    throw "Signed package verification failed with exit code $LASTEXITCODE."
}

Write-Output "Signed MSIX: $package"
