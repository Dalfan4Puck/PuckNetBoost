# Windows PowerShell 5.1 or PowerShell 7 on Windows. Package a single native test DLL.
param(
    [string]$GameDir = 'C:\Program Files (x86)\Steam\steamapps\common\Puck',
    [string]$PuckManaged,
    [string]$TraceDirectory
)
$ErrorActionPreference = 'Stop'
$GameDir = (Resolve-Path -LiteralPath $GameDir).Path
$gameManaged = Join-Path $GameDir 'Puck_Data\Managed'
if (!$PuckManaged) { $PuckManaged = $gameManaged }
$PuckManaged = (Resolve-Path -LiteralPath $PuckManaged).Path
$out = Join-Path $PSScriptRoot 'artifacts'
$build = Join-Path $out 'checks'
$dll = Join-Path $build 'bin\PuckNetBoost\debug\PuckNetBoost.dll'
$checks = Join-Path $build 'bin\Checks\debug\Checks.dll'
$zip = Join-Path $out 'PuckNetBoost-B1572.zip'

dotnet build "$PSScriptRoot\tests\Checks.csproj" -c Debug --artifacts-path $build "-p:GameDir=$GameDir" "-p:PuckManaged=$PuckManaged" -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE) { throw 'Build failed' }
dotnet $checks --projection
if ($LASTEXITCODE) { throw 'Unit tests failed' }
$hooks = @('-NonInteractive','-NoProfile','-File',"$PSScriptRoot\tests\CheckHooks.ps1",'-GameManaged',$gameManaged,'-PuckManaged',$PuckManaged,'-Dll',$dll,'-Benchmark')
if ($TraceDirectory) { $hooks += @('-TraceDirectory',(Resolve-Path -LiteralPath $TraceDirectory).Path) }
powershell.exe @hooks
if ($LASTEXITCODE) { throw 'Hook checks failed' }

Add-Type -AssemblyName System.IO.Compression.FileSystem
$entry = 'Plugins/PuckNetBoost/B1572/PuckNetBoost.dll'
$temp = Join-Path $out ([guid]::NewGuid().ToString() + '.zip')
$archive = [IO.Compression.ZipFile]::Open($temp, 'Create')
try { $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$dll,$entry) }
finally { $archive.Dispose() }
$archive = [IO.Compression.ZipFile]::OpenRead($temp)
try {
    if ($archive.Entries.Count -ne 1 -or $archive.Entries[0].FullName -cne $entry) { throw 'Bad plugin path' }
    $stream = $archive.Entries[0].Open()
    try { $hash = (Get-FileHash -Algorithm SHA256 -InputStream $stream).Hash }
    finally { $stream.Dispose() }
    if ($hash -ne (Get-FileHash -Algorithm SHA256 -LiteralPath $dll).Hash) { throw 'Packaged DLL differs' }
} finally { $archive.Dispose() }
Move-Item -LiteralPath $temp -Destination $zip -Force
Write-Output "Verified $entry SHA256 $hash"
Write-Output "Archive $zip SHA256 $((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash)"
