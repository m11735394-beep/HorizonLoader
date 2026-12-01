# HorizonLoader

High-performance WPF mod launcher for The Long Drive.

## Build locally

```powershell
dotnet restore
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

## GitHub Actions

Every push and pull request runs `.github/workflows/build.yml` on `windows-latest`.
The workflow publishes a self-contained Windows x64 single-file executable named `HorizonLoader.exe`
and uploads it as the `HorizonLoader-win-x64` artifact.
