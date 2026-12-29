<#
  Tests, publishes and packages TouchFlow.
    .\build.ps1                 tests + app + installer
    .\build.ps1 -SkipInstaller  tests + app only
    .\build.ps1 -Work C:\tf     keep build output in a short folder (needed if this path is very long)
#>
param([switch]$SkipTests, [switch]$SkipInstaller, [string]$Work = "$PSScriptRoot\artifacts")
$ErrorActionPreference = 'Stop'

$dotnet = "$env:USERPROFILE\.dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) { $dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source }
if (-not $dotnet) { throw 'The .NET 10 SDK is required: https://dotnet.microsoft.com/download' }

$env:TOUCHFLOW_ARTIFACTS = $Work
$app = Join-Path $Work 'app'

if (-not $SkipTests) {
    & $dotnet test "$PSScriptRoot\tests\TouchFlow.Tests" --nologo -v q --filter 'Category!=Hardware'
    if ($LASTEXITCODE) { throw 'Tests failed' }
}

if (Test-Path $app) { Remove-Item $app -Recurse -Force }
& $dotnet publish "$PSScriptRoot\src\TouchFlow.UI" -c Release -r win-x64 --self-contained true --nologo -v q -p:DebugType=none -o $app
if ($LASTEXITCODE) { throw 'Publish failed' }
Write-Host "App: $app\TouchFlow.exe"

if (-not $SkipInstaller) {
    $iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe" |
        Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $iscc) { throw 'Inno Setup 6 is required for the installer: https://jrsoftware.org/isdl.php (or use -SkipInstaller)' }
    & $iscc /Q "/DAppFiles=$app" "/DOutDir=$PSScriptRoot\dist" "$PSScriptRoot\installer\TouchFlow.iss"
    if ($LASTEXITCODE) { throw 'Installer build failed' }
    Get-ChildItem "$PSScriptRoot\dist\*.exe" | ForEach-Object { Write-Host "Installer: $($_.FullName) ($([math]::Round($_.Length / 1MB)) MB)" }
}
