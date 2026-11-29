# Building Finesse from source

Finesse remains source-available under the existing repository license. Independent builds are a developer workflow, not a second user-facing installer or separate toolkit. Most users should download Finesse.exe from Releases.

## Current development build

The Windows host on the development branch has compiled successfully in GitHub Actions. The older root build.ps1 still targets the historical Finesse.Gui project and is not the current working entry point. Use the actual Windows host workflow commands below, not that legacy script.

Requirements: Windows 11 x64, Git, PowerShell, system-installed .NET 10 SDK on PATH, and network access for dependency restore. No portable SDK or private AMD payload is required for compilation. The executable is self-contained; ordinary users do not install the SDK.

```powershell
git clone https://github.com/DontDoMuch/Finesse.git
Set-Location Finesse
git switch m195-public-build-ci-foundation
dotnet --info
.\verify-public-source.ps1
dotnet run --project Source/test/Finesse.Compatibility.OfflineTests/Finesse.Compatibility.OfflineTests.csproj -c Release
dotnet publish Source/src/Finesse.WindowsHost/Finesse.WindowsHost.csproj --configuration Release --runtime win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishReadyToRun=false -p:PublishTrimmed=false -p:DebugType=None --output dist
Get-FileHash -Algorithm SHA256 -LiteralPath '.\dist\Finesse.exe'
```

Stop if any command fails. For exact CI configuration consult [.github/workflows/m195-windows-host-build.yml](.github/workflows/m195-windows-host-build.yml). Checkout the actual release source commit when reproducing a release, not the moving development branch. Matching hashes are not guaranteed across different SDKs, dependency versions, build paths or configurations. Compare unsigned hashes separately from signed release hashes; no project private signing key is required or distributed for independent builds.

Compilation and offline tests do not prove successful installation on physical hardware. The resulting executable is an unsigned development build, not an official release. Historical engineering notes remain in docs/; they describe their respective checkpoints, not necessarily current implementation status. See [VERIFYING.md](VERIFYING.md) for the planned signing and release policy.
