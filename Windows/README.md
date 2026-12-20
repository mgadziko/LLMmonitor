# LLMmonitor for Windows

This is a Windows 11 WPF companion to the macOS LLMmonitor. It keeps a local remembered fleet, polls Ollama, llama.cpp/OpenAI-compatible, and LM Studio model inventories, scans the active IPv4 `/24`, and can optionally obtain NVIDIA hardware telemetry over a noninteractive OpenSSH alias.

Machine data is stored in `%LOCALAPPDATA%\LLMmonitor\machines.json`. The first launch seeds the current fleet endpoints; unavailable hosts remain visible with their previous inventory. Automatic polling checks model APIs every 30 seconds. A manual refresh can also query each configured SSH host. No passwords or keys are stored.

## Build and test

On Windows with the .NET 9 SDK:

```powershell
dotnet run --project .\LLMmonitor.Windows.Tests\LLMmonitor.Windows.Tests.csproj -c Release
dotnet publish .\LLMmonitor.Windows\LLMmonitor.Windows.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o .\dist\LLMmonitor-Windows
```

## Install

Copy `LLMmonitor.exe`, `Install-Windows.ps1`, and `Uninstall-LLMmonitor.ps1` to the Windows machine, then run:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install-Windows.ps1
```

The installer places the self-contained app under `%LOCALAPPDATA%\Programs\LLMmonitor`, adds desktop and Start menu shortcuts, and registers it in Windows Installed apps. An SSH host alias is optional; for GPU telemetry, configure it in the installing Windows user's `%USERPROFILE%\.ssh\config` and confirm `ssh -o BatchMode=yes <alias> nvidia-smi` works first.
