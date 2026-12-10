# Krypt latest-version launcher.
# Publishes the workspace build to the Desktop folder when it is newer
# than the Desktop copy, then launches the Desktop copy.
$ErrorActionPreference = 'Stop'

$DesktopDir = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Krypt'
$DesktopExe = Join-Path $DesktopDir 'Krypt.exe'
$Workspace = Split-Path -Parent $PSScriptRoot
$Project = Join-Path $Workspace 'KryptLauncher.csproj'
$BinExe = Join-Path $Workspace 'bin\Release\net10.0-windows10.0.19041.0\win-x64\Krypt.exe'

function Get-ProductVersion([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return [version]'0.0.0' }
    $v = (Get-Item -LiteralPath $Path).VersionInfo.ProductVersion
    if ($v -and [version]::TryParse($v, [ref]$null)) { return [version]$v }
    return [version]'0.0.0'
}

$BinVersion = Get-ProductVersion $BinExe
$DesktopVersion = Get-ProductVersion $DesktopExe

$Running = @(Get-Process -Name 'Krypt' -ErrorAction SilentlyContinue |
    Where-Object { try { $_.Path -eq $DesktopExe } catch { $false } })

if ($BinVersion -gt $DesktopVersion) {
    foreach ($Process in $Running) {
        Stop-Process -Id $Process.Id -Force
    }
    if ($Running) { Start-Sleep -Seconds 2 }

    & dotnet publish $Project -c Release -r win-x64 --self-contained true -o $DesktopDir --nologo -v q
    if ($LASTEXITCODE -ne 0) {
        Start-Process -FilePath $BinExe
        exit 0
    }
    $DesktopVersion = Get-ProductVersion $DesktopExe
}
elseif ($Running) {
    # Already running the newest Desktop copy. Nothing to do.
    exit 0
}

Start-Process -FilePath $DesktopExe
