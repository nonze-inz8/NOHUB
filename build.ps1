param(
    [switch]$SkipRootCopy
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$version = '2.1.10'
$outDir = Join-Path $root "builds\v$version"

Write-Host "=== Publishing NOHub v$version (win-x64, single-file) ==="
dotnet publish (Join-Path $root 'src\NOHub\NOHub.csproj') -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -o $outDir
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$exeSrc = Join-Path $outDir 'NOHub.exe'
if ($SkipRootCopy) {
    Write-Host "=== BUILD OK (SkipRootCopy enabled; root NOHub.exe left untouched) ==="
} else {
    $exeDst = Join-Path $root 'NOHub.exe'
    try {
        Copy-Item -Path $exeSrc -Destination $exeDst -Force
        Write-Host "=== BUILD OK (copied to NOHub.exe) ==="
    } catch {
        Write-Warning "NOHub.exe is currently running/locked. Fresh build is ready at: $exeSrc"
    }
}
Get-Item $exeSrc | Select-Object FullName, Length, LastWriteTime | Format-Table -AutoSize
