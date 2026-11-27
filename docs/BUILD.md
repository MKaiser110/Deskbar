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

The first iteration is unpackaged. MSIX generation, installation, signing and clean-machine verification are not implemented yet. NuGet packages are centrally pinned and `RestorePackagesWithLockFile` generates package lockfiles during restore.
