param(
    [string]$Icon = "icon3_equalizer.ico"
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$srcDir = Join-Path $root 'src'
$distDir = Join-Path $root 'dist'
$csPath = Join-Path $srcDir 'EchoWidget.cs'
$icoPath = Join-Path $srcDir "icons\$Icon"

if (-not (Test-Path -LiteralPath $csPath)) {
    throw "Source not found: $csPath"
}
if (-not (Test-Path -LiteralPath $icoPath)) {
    throw "Icon not found: $icoPath"
}

$csc = Get-ChildItem "$env:WINDIR\Microsoft.NET\Framework64\v4*\csc.exe" -ErrorAction SilentlyContinue |
       Sort-Object FullName -Descending | Select-Object -First 1
if (-not $csc) {
    $csc = Get-ChildItem "$env:WINDIR\Microsoft.NET\Framework\v4*\csc.exe" -ErrorAction SilentlyContinue |
           Sort-Object FullName -Descending | Select-Object -First 1
}
if (-not $csc) {
    throw "Could not find .NET Framework 4.x csc.exe"
}

$fwDir = Split-Path -Parent $csc.FullName
$wpfDir = Join-Path $fwDir 'WPF'
$facadeDir = Join-Path $fwDir 'Facades'
$winmdDir = Join-Path $env:WINDIR 'System32\WinMetadata'

function Resolve-Ref([string[]]$Candidates) {
    foreach ($c in $Candidates) {
        if (Test-Path -LiteralPath $c) { return $c }
    }
    return $null
}

$refs = @(
    (Resolve-Ref @((Join-Path $wpfDir 'PresentationFramework.dll'))),
    (Resolve-Ref @((Join-Path $wpfDir 'PresentationCore.dll'))),
    (Resolve-Ref @((Join-Path $wpfDir 'WindowsBase.dll'))),
    (Resolve-Ref @((Join-Path $fwDir 'System.Xaml.dll'))),
    (Resolve-Ref @((Join-Path $fwDir 'System.Xml.dll'))),
    (Resolve-Ref @((Join-Path $fwDir 'System.Core.dll'))),
    (Resolve-Ref @((Join-Path $fwDir 'System.Windows.Forms.dll'))),
    (Resolve-Ref @((Join-Path $fwDir 'System.Drawing.dll'))),
    (Resolve-Ref @((Join-Path $fwDir 'System.Runtime.Serialization.dll'))),
    (Resolve-Ref @((Join-Path $fwDir 'System.Runtime.WindowsRuntime.dll'))),
    (Resolve-Ref @((Join-Path $fwDir 'System.Runtime.dll'), (Join-Path $facadeDir 'System.Runtime.dll'))),
    (Resolve-Ref @((Join-Path $fwDir 'System.Threading.Tasks.dll'), (Join-Path $facadeDir 'System.Threading.Tasks.dll'))),
    (Resolve-Ref @((Join-Path $fwDir 'System.Runtime.InteropServices.WindowsRuntime.dll'), (Join-Path $facadeDir 'System.Runtime.InteropServices.WindowsRuntime.dll'))),
    (Resolve-Ref @((Join-Path $winmdDir 'Windows.Foundation.winmd'))),
    (Resolve-Ref @((Join-Path $winmdDir 'Windows.Media.winmd'))),
    (Resolve-Ref @((Join-Path $winmdDir 'Windows.Storage.winmd')))
)

if ($refs -contains $null) {
    throw "One or more required .NET Framework / WinRT references were not found in $fwDir or $winmdDir"
}

New-Item -ItemType Directory -Force $distDir | Out-Null
$exePath = Join-Path $distDir 'EchoWidget.exe'
$zipPath = Join-Path $distDir 'EchoWidget.zip'
$sumPath = Join-Path $distDir 'SHA256SUMS.txt'

$cscArgs = @(
    '/nologo',
    '/target:winexe',
    '/optimize+',
    '/utf8output',
    '/langversion:5',
    "/win32icon:$icoPath",
    "/out:$exePath"
)
foreach ($r in $refs) {
    $cscArgs += "/r:$r"
}
$cscArgs += $csPath

& $csc.FullName @cscArgs
if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed with exit code $LASTEXITCODE"
}

if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Create)
try {
    [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $exePath, 'EchoWidget.exe', [IO.Compression.CompressionLevel]::Optimal) | Out-Null
} finally {
    $zip.Dispose()
}

$exeHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $exePath).Hash.ToLowerInvariant()
$zipHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $zipPath).Hash.ToLowerInvariant()
@(
    "$exeHash  EchoWidget.exe"
    "$zipHash  EchoWidget.zip"
) | Set-Content -LiteralPath $sumPath -Encoding ASCII

Write-Host "Build complete:"
Write-Host "  $exePath ($((Get-Item $exePath).Length) bytes)"
Write-Host "  $zipPath ($((Get-Item $zipPath).Length) bytes)"
Write-Host "  SHA-256 EchoWidget.exe: $exeHash"
Write-Host "  SHA-256 EchoWidget.zip: $zipHash"
