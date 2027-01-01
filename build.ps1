# Testleri çalıştırır ve kurulum gerektirmeyen sürümü dist klasörüne hazırlar.
# Örnek: .\build.ps1            (x64)
#        .\build.ps1 -Arch arm64 -SkipTests
param(
    [ValidateSet('x64', 'arm64')] [string]$Arch = 'x64',
    [string]$Output = (Join-Path $PSScriptRoot 'dist'),
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$local = Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'
$dotnet = if (Get-Command dotnet -ErrorAction SilentlyContinue) { 'dotnet' } elseif (Test-Path $local) { $local } else {
    throw '.NET 10 SDK bulunamadi: https://dotnet.microsoft.com/download'
}

if (-not $SkipTests) {
    & $dotnet test (Join-Path $PSScriptRoot 'tests\DinamikAda.Tests\DinamikAda.Tests.csproj') -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Testler basarisiz.' }
}

# .NET pakete dahil: kullanicinin ayrica bir sey kurmasi gerekmez.
& $dotnet publish (Join-Path $PSScriptRoot 'src\DinamikAda\DinamikAda.csproj') -c Release -r "win-$Arch" --self-contained true `
    -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:DebugType=none -o $Output --nologo
if ($LASTEXITCODE -ne 0) { throw 'Yayin derlemesi basarisiz.' }
Write-Host "Hazir: $(Join-Path $Output 'DinamikAda.exe')"
