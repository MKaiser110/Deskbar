# Build and run

## Prerequisites

- Windows 11 x64, build 22631 or later
- .NET 10 SDK
- Windows App SDK 1.8.250907003
- Windows SDK 10.0.26100.0

## Commands

```powershell
dotnet restore .\Deskbar.sln
dotnet build .\Deskbar.sln -c Debug -p:Platform=x64
dotnet test .\Deskbar.sln -c Debug -p:Platform=x64
dotnet run --project .\src\Deskbar.App\Deskbar.App.csproj -c Debug -p:Platform=x64
```

The development run is unpackaged. Unsigned MSIX generation is available through the script below; signing and clean-machine installation verification are still pending. NuGet packages are centrally pinned and `RestorePackagesWithLockFile` generates package lockfiles during restore.

## Unsigned x64 MSIX

The packaging script publishes the app, generates the package resource index, creates the unsigned MSIX with the Windows SDK tools, then unpacks it to verify the manifest version, disabled-by-default startup task and required resources:

```powershell
.\scripts\package-msix.ps1
```

The output is in `artifacts\msix`. The manifest's four-part package version is generated from `Version` in `Directory.Build.props`; its checked-in manifest is only a template. CI uploads the unsigned `.msix` as a build artifact. It is not installable for sideloading until signed with a trusted certificate. Store or release signing must use externally managed secrets and must never commit a certificate or password.
