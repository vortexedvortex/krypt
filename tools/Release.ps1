param([switch]$NoGh)

$ErrorActionPreference = 'Stop'

$Root = Split-Path -Parent $PSScriptRoot
$Project = Join-Path $Root 'KryptLauncher.csproj'
$Dist = Join-Path $Root 'releases-dist'
$Pub = Join-Path $Dist 'publish'

[xml]$Csproj = Get-Content -LiteralPath $Project
$Version = ($Csproj.Project.PropertyGroup.InformationalVersion | Select-Object -First 1)
if (-not $Version) { $Version = ($Csproj.Project.PropertyGroup.Version | Select-Object -First 1) }
if (-not $Version) { throw "No Version in csproj" }

$NumericVersion = ($Csproj.Project.PropertyGroup.FileVersion | Select-Object -First 1)
if (-not $NumericVersion) { $NumericVersion = ($Csproj.Project.PropertyGroup.Version | Select-Object -First 1) }
if ($NumericVersion -notmatch '^\d+\.\d+\.\d+\.\d+$') { $NumericVersion = "$NumericVersion.0" }

$Iscc = $null
foreach ($Candidate in @(
    $env:INNO_SETUP_DIR,
    (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6'),
    (Join-Path $env:ProgramFiles 'Inno Setup 6'),
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6'),
    (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 7'),
    (Join-Path $env:ProgramFiles 'Inno Setup 7'),
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 7')
)) {
    if ($Candidate) {
        $Path = Join-Path $Candidate 'ISCC.exe'
        if (Test-Path -LiteralPath $Path) { $Iscc = $Path; break }
    }
}
if (-not $Iscc) {
    $Cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($Cmd) { $Iscc = $Cmd.Source }
}
if (-not $Iscc) {
    throw "Inno Setup (ISCC.exe) not found. Install it from https://jrsoftware.org/isdl.php (or run: winget install JRSoftware.InnoSetup) and run this again."
}

New-Item -ItemType Directory -Path $Dist -Force | Out-Null
if (Test-Path -LiteralPath $Pub) { Remove-Item -LiteralPath $Pub -Recurse -Force }

Write-Host "Publishing Krypt v$Version (self-contained)..."
dotnet publish $Project -c Release -r win-x64 --self-contained true -o $Pub --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "Publish failed" }

Write-Host "Publishing the launcher next to it..."
$PubLauncher = Join-Path $Dist 'publish-launcher'
if (Test-Path -LiteralPath $PubLauncher) { Remove-Item -LiteralPath $PubLauncher -Recurse -Force }
dotnet publish (Join-Path $Root 'launcher\KryptBootstrapper.csproj') -c Release -r win-x64 --self-contained true -o $PubLauncher --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "Launcher publish failed" }
Copy-Item -Path (Join-Path $PubLauncher '*') -Destination $Pub -Recurse -Force
Remove-Item -LiteralPath $PubLauncher -Recurse -Force

$Installer = Join-Path $Dist 'Krypt-Setup.exe'
if (Test-Path -LiteralPath $Installer) { Remove-Item -LiteralPath $Installer -Force }

Write-Host "Building the installer..."
$Iss = Join-Path $PSScriptRoot 'installer.iss'
& $Iscc "/DMyAppVersion=$Version" "/DMyAppNumericVersion=$NumericVersion" "/DSourceDir=$Pub" "/DOutputDir=$Dist" $Iss | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Installer build failed" }
if (-not (Test-Path -LiteralPath $Installer)) { throw "Installer was not created at $Installer" }

$Zip = Join-Path $Dist "Krypt-v$Version.zip"
if (Test-Path -LiteralPath $Zip) { Remove-Item -LiteralPath $Zip -Force }
Compress-Archive -Path (Join-Path $Pub '*') -DestinationPath $Zip -Force
Remove-Item -LiteralPath $Pub -Recurse -Force

Write-Host "Built: $Installer"
Write-Host "Built: $Zip"

if ($NoGh) {
    Write-Host "Upload it manually: GitHub repo > Releases > Draft a new release > tag v$Version > attach Krypt-Setup.exe and Krypt-v$Version.zip."
    exit 0
}

if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
    Write-Host "GitHub CLI (gh) is not installed. Install it with: winget install GitHub.cli"
    Write-Host "Then run: gh auth login"
    Write-Host "Or upload the files manually on the Releases page. Tag must be v$Version."
    exit 0
}

Write-Host "Creating GitHub release v$Version..."
Push-Location $Root
try {
    gh release create "v$Version" $Installer $Zip --title "Krypt $Version" --generate-notes
    if ($LASTEXITCODE -ne 0) { throw "gh release create failed. If v$Version already exists, delete it on GitHub first or bump the version." }
}
finally {
    Pop-Location
}

Write-Host "Done. Krypt will offer v$Version from Settings > Updates."
