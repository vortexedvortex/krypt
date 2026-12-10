# Krypt

A multi-instance Roblox launcher for Windows, built with WinUI 3 and .NET 10.

Krypt launches several Roblox clients at once from any installed build, downloads specific Roblox versions straight from Roblox's CDN, and shows a lightweight overlay with live client stats while you play.

## Features

- Launch 1 to 10 Roblox clients, one at a time, from the selected build.
- Browse, select, and delete installed Roblox versions, with on-disk sizes.
- RDD Installer: download any Roblox deployment by hash. Packages download in parallel, are MD5-verified against the manifest, and are cached for fast reinstalls. Speed options (parallel count, cache, verification) live on the page.
- The version list marks the build the current Real executor supports with a green dot, using WEAO's exploit status, with Real's status page as a fallback.
- A raw overlay HUD in RTSS style: total client CPU and RAM, a live CPU graph, per-client rows in Advanced mode, and your real CPU, GPU, and RAM names next to their labels.
- Optional HUD spoofers in Settings (207 GPUs, 131 CPUs, and RAM configurations from 256 MB to 256 GB) for fun.
- A performance page with live CPU, GPU, and memory totals, an anti-AFK option, and start-with-Windows support.

## Building

Requirements:

- Windows 10 version 1809 or later, or Windows 11
- .NET 10 SDK

Build:

```powershell
dotnet build KryptLauncher.csproj -c Release
```

Publish a self-contained copy:

```powershell
dotnet publish KryptLauncher.csproj -c Release -r win-x64 --self-contained true -o publish
```

## Data sources

Krypt downloads Roblox builds from Roblox's own CDN (`setup.rbxcdn.com`). Version numbers come from the setup-rbxcdn DeployHistory archive, current and past build hashes from the WEAO API, and the Real support flag from WEAO's Real status (falling back to Real's status page). Krypt is not affiliated with Roblox Corporation, Real, or WEAO.

## License

MIT. See [LICENSE](LICENSE).
