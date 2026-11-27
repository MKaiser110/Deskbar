$ErrorActionPreference = 'Stop'

$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$projectFile = Join-Path $repositoryRoot 'src\Deskbar.App\Deskbar.App.csproj'
$manifestTemplate = Join-Path $repositoryRoot 'src\Deskbar.App\Package.appxmanifest'
$assetsSource = Join-Path $repositoryRoot 'src\Deskbar.App\Assets'
$versionFile = Join-Path $repositoryRoot 'Directory.Build.props'
[xml]$project = Get-Content -LiteralPath $projectFile
$targetFramework = $project.Project.PropertyGroup.TargetFramework
if ([string]::IsNullOrWhiteSpace($targetFramework)) {
    throw 'Deskbar.App.csproj must define TargetFramework.'
}

[xml]$buildProperties = Get-Content -LiteralPath $versionFile
$versionNodes = $buildProperties.SelectNodes('/Project/PropertyGroup/Version')
if ($versionNodes.Count -ne 1 -or $versionNodes[0].InnerText -notmatch '^\d+\.\d+\.\d+$') {
    throw 'Directory.Build.props must define exactly one three-part semantic Version.'
}

$version = $versionNodes[0].InnerText
$packageVersion = "$version.0"
$artifactRoot = Join-Path $repositoryRoot 'artifacts\msix'
$stageDirectory = Join-Path $artifactRoot "stage-$version"
$verificationDirectory = Join-Path $artifactRoot "verify-$version"
$publishDirectory = Join-Path $repositoryRoot "src\Deskbar.App\bin\x64\Release\$targetFramework\publish"
$assetDestination = Join-Path $stageDirectory 'Assets'
$packageFile = Join-Path $artifactRoot "Deskbar-$version-x64.msix"

$sdkRoot = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
$sdkDirectory = Get-ChildItem -LiteralPath $sdkRoot -Directory |
    Where-Object { $_.Name -match '^10\.\d+\.\d+\.\d+$' } |
    Sort-Object { [version]$_.Name } -Descending |
    ForEach-Object {
        $candidate = Join-Path $_.FullName 'x64'
        if ((Test-Path (Join-Path $candidate 'makeappx.exe')) -and
            (Test-Path (Join-Path $candidate 'makepri.exe'))) {
            return $candidate
        }
    } |
    Select-Object -First 1

if ([string]::IsNullOrWhiteSpace($sdkDirectory)) {
    throw 'Windows SDK x64 MakeAppx.exe and MakePri.exe were not found.'
}

New-Item -ItemType Directory -Force -Path $artifactRoot | Out-Null
if (Test-Path -LiteralPath $stageDirectory) {
    Remove-Item -LiteralPath $stageDirectory -Recurse -Force
}
if (Test-Path -LiteralPath $verificationDirectory) {
    Remove-Item -LiteralPath $verificationDirectory -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $stageDirectory | Out-Null

$publishArguments = @(
    'publish',
    $projectFile,
    '--configuration', 'Release',
    '--runtime', 'win-x64',
    '--self-contained', 'false',
    '--output', $publishDirectory,
    '-p:Platform=x64',
    '-p:WindowsPackageType=None',
    '-p:RestoreLockedMode=true'
)
& dotnet @publishArguments
if ($LASTEXITCODE -ne 0) {
    throw "Deskbar publish failed with exit code $LASTEXITCODE."
}

if (-not (Test-Path -LiteralPath (Join-Path $publishDirectory 'Deskbar.exe'))) {
    throw "Published Deskbar.exe was not found at '$publishDirectory'."
}

Copy-Item -Path (Join-Path $publishDirectory '*') -Destination $stageDirectory -Recurse -Force
Remove-Item -LiteralPath (Join-Path $stageDirectory 'Deskbar.pdb') -ErrorAction SilentlyContinue
$runtimeDirectory = Join-Path $stageDirectory 'runtimes'
if (Test-Path -LiteralPath $runtimeDirectory) {
    Get-ChildItem -LiteralPath $runtimeDirectory -Directory |
        Where-Object { $_.Name -ne 'win-x64' } |
        Remove-Item -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $assetDestination | Out-Null
Copy-Item -Path (Join-Path $assetsSource '*') -Destination $assetDestination -Force

$manifestPath = Join-Path $stageDirectory 'AppxManifest.xml'
Copy-Item -LiteralPath $manifestTemplate -Destination $manifestPath
$manifest = New-Object System.Xml.XmlDocument
$manifest.Load($manifestPath)
$identity = $manifest.SelectSingleNode("/*[local-name()='Package']/*[local-name()='Identity']")
if ($null -eq $identity) {
    throw 'Package manifest is missing the Identity element.'
}
$identity.SetAttribute('Version', $packageVersion)
$manifest.Save($manifestPath)

$priConfig = Join-Path $artifactRoot "priconfig-$version.xml"
& (Join-Path $sdkDirectory 'makepri.exe') createconfig /cf $priConfig /dq en-US /o
if ($LASTEXITCODE -ne 0) {
    throw "MakePri config generation failed with exit code $LASTEXITCODE."
}

& (Join-Path $sdkDirectory 'makepri.exe') new /pr $stageDirectory /cf $priConfig /in MKaiser110.Deskbar /of (Join-Path $stageDirectory 'resources.pri') /o
if ($LASTEXITCODE -ne 0) {
    throw "MakePri resource generation failed with exit code $LASTEXITCODE."
}

& (Join-Path $sdkDirectory 'makeappx.exe') pack /d $stageDirectory /p $packageFile /o
if ($LASTEXITCODE -ne 0) {
    throw "MakeAppx package creation failed with exit code $LASTEXITCODE."
}

& (Join-Path $sdkDirectory 'makeappx.exe') unpack /p $packageFile /d $verificationDirectory /o
if ($LASTEXITCODE -ne 0) {
    throw "MakeAppx package verification failed with exit code $LASTEXITCODE."
}

$verifiedManifest = New-Object System.Xml.XmlDocument
$verifiedManifest.Load((Join-Path $verificationDirectory 'AppxManifest.xml'))
$verifiedIdentity = $verifiedManifest.SelectSingleNode("/*[local-name()='Package']/*[local-name()='Identity']")
if ($null -eq $verifiedIdentity -or $verifiedIdentity.GetAttribute('Version') -ne $packageVersion) {
    throw "Packaged MSIX did not preserve expected version $packageVersion."
}
$startupTask = $verifiedManifest.SelectSingleNode(
    "//*[local-name()='Extension' and @Category='windows.startupTask']/*[local-name()='StartupTask' and @TaskId='DeskbarStartup']")
if ($null -eq $startupTask -or $startupTask.GetAttribute('Enabled') -ne 'false') {
    throw 'Packaged MSIX must contain the Deskbar startup task, disabled by default.'
}
if (-not (Test-Path -LiteralPath (Join-Path $verificationDirectory 'resources.pri'))) {
    throw 'Packaged MSIX is missing resources.pri.'
}

Remove-Item -LiteralPath $verificationDirectory -Recurse -Force
Remove-Item -LiteralPath $stageDirectory -Recurse -Force
Remove-Item -LiteralPath $priConfig -Force
Write-Output "Created unsigned x64 MSIX: $packageFile"
