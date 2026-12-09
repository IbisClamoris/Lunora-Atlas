# Lunora Atlas branded installer

The WinForms bootstrapper provides the Lunora-branded setup window. It embeds the Inno Setup payload generated from `installer/Lunora_Atlas_Setup.iss`. The two projects share the Atlas AppId, so reinstalling detects the existing Atlas version and updates its current installation folder.

Build from the repository root:

```powershell
iscc .\installer\Lunora_Atlas_Setup.iss
dotnet publish .\installer\Bootstrapper\Lunora.Installer.csproj --configuration Release --runtime win-x64 --self-contained true --output .\installer\Output\Branded
```

The branded installer is written to `installer/Output/Branded/Lunora-Atlas-Setup-1.0.0.exe`. The Inno payload remains in `installer/Output/Lunora-Atlas-Setup-1.0.0.exe` and is embedded in the branded executable.
