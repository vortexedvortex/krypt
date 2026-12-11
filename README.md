# Krypt

a roblox launcher for people who run way too many clients.

## what it does

- launch up to 32 roblox clients at once, one by one with readiness checks so none of them get cut off
- download any roblox version with the RDD Installer. parallel downloads, cached, with a speed readout
- the version list marks the build Real supports with a green dot, and shows the size and release date of each version
- installed versions show their size, and you can delete them right from the launcher
- a hud overlay with total cpu, gpu and ram, a live graph, and your real hardware names next to the labels
- the hud has spoofers in settings if you feel like lying. 200+ gpus, 100+ cpus, ram from 256 mb to 256 gb
- Memory Guard on the Performance page trims idle client memory and sets a working-set ceiling. It never caps committed memory, so clients do not crash from failed allocations.
- checks github for updates on startup, installs them from Settings > Updates

## build it

you need windows 10 or 11 and the .NET 10 SDK.

```
dotnet build KryptLauncher.csproj -c Release
```

for a standalone copy:

```
dotnet publish KryptLauncher.csproj -c Release -r win-x64 --self-contained true -o publish
```

## notes

versions download from roblox's own cdn. version numbers come from the setup-rbxcdn archive, live build info from WEAO, and the Real support flag from WEAO's Real status. none of them are affiliated with Krypt, and Krypt is not affiliated with roblox.

## license

source-available under the Krypt Non-Commercial License. You can read and modify it for personal use, but commercial use is not allowed. See LICENSE.
