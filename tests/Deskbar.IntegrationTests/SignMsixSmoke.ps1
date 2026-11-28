$ErrorActionPreference = 'Stop'
$directory = Join-Path ([IO.Path]::GetTempPath()) ("DeskbarSignTest_" + [Guid]::NewGuid().ToString('N'))
$oldProgramFiles = [Environment]::GetEnvironmentVariable('ProgramFiles(x86)', 'Process')
$oldLog = [Environment]::GetEnvironmentVariable('DESKBAR_TEST_SIGNTOOL_LOG', 'Process')
$oldPassword = [Environment]::GetEnvironmentVariable('DESKBAR_PFX_PASSWORD', 'Process')

try {
    $scriptDirectory = Join-Path $directory 'scripts'
    $artifactDirectory = Join-Path $directory 'artifacts\msix'
    $sdkDirectory = Join-Path $directory 'sdk\Windows Kits\10\bin\10.0.26100.0\x64'
    New-Item -ItemType Directory -Force -Path $scriptDirectory, $artifactDirectory, $sdkDirectory | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\..\scripts\sign-msix.ps1') -Destination $scriptDirectory
    [IO.File]::WriteAllText((Join-Path $directory 'Directory.Build.props'), '<Project><PropertyGroup><Version>7.8.9</Version></PropertyGroup></Project>')
    $package = Join-Path $artifactDirectory 'Deskbar-7.8.9-x64.msix'
    [IO.File]::WriteAllText($package, 'synthetic package')
    $pfx = Join-Path $directory 'synthetic.pfx'
    [IO.File]::WriteAllText($pfx, 'synthetic certificate')
    $fakeTool = Join-Path $sdkDirectory 'signtool.exe'
    Add-Type -OutputAssembly $fakeTool -OutputType ConsoleApplication -TypeDefinition @'
using System;
using System.IO;
public static class FakeSignTool
{
    public static int Main(string[] args)
    {
        File.AppendAllText(Environment.GetEnvironmentVariable("DESKBAR_TEST_SIGNTOOL_LOG"),
            string.Join("|", args) + Environment.NewLine);
        return 0;
    }
}
'@
    [Environment]::SetEnvironmentVariable('ProgramFiles(x86)', (Join-Path $directory 'sdk'), 'Process')
    $env:DESKBAR_TEST_SIGNTOOL_LOG = Join-Path $directory 'sign-arguments.txt'
    $env:DESKBAR_PFX_PASSWORD = 'synthetic-password'
    $script = Join-Path $scriptDirectory 'sign-msix.ps1'

    & $script -CertificateThumbprint '0123456789' | Out-Null
    $lines = @(Get-Content -LiteralPath $env:DESKBAR_TEST_SIGNTOOL_LOG)
    if ($lines.Count -ne 2 -or $lines[0] -notmatch '\|/sm\|' -or -not $lines[0].EndsWith("|$package") -or $lines[1] -ne "verify|/pa|/all|/v|$package") {
        throw 'Default version or local-machine certificate store was not passed correctly.'
    }

    Remove-Item -LiteralPath $env:DESKBAR_TEST_SIGNTOOL_LOG
    & $script -PackagePath $package -CertificateThumbprint '0123456789' -CertificateStoreLocation CurrentUser | Out-Null
    $lines = @(Get-Content -LiteralPath $env:DESKBAR_TEST_SIGNTOOL_LOG)
    if ($lines.Count -ne 2 -or $lines[0] -match '\|/sm(?:\||$)' -or $lines[0] -notmatch '\|/sha1\|0123456789\|') {
        throw 'Current-user certificate store was not passed correctly.'
    }

    Remove-Item -LiteralPath $env:DESKBAR_TEST_SIGNTOOL_LOG
    & $script -PackagePath $package -PfxPath $pfx | Out-Null
    $lines = @(Get-Content -LiteralPath $env:DESKBAR_TEST_SIGNTOOL_LOG)
    if ($lines.Count -ne 2 -or $lines[0] -notmatch '\|/f\|' -or $lines[0] -notmatch '\|/p\|synthetic-password\|') {
        throw 'Synthetic PFX arguments were not passed correctly.'
    }
    Write-Output 'PASS signing arguments and centralized package version (fake SignTool)'
}
finally {
    [Environment]::SetEnvironmentVariable('ProgramFiles(x86)', $oldProgramFiles, 'Process')
    [Environment]::SetEnvironmentVariable('DESKBAR_TEST_SIGNTOOL_LOG', $oldLog, 'Process')
    [Environment]::SetEnvironmentVariable('DESKBAR_PFX_PASSWORD', $oldPassword, 'Process')
    if (Test-Path -LiteralPath $directory) {
        Remove-Item -LiteralPath $directory -Recurse -Force
    }
}
