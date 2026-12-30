param([switch]$TestBuild, [string]$TestFolder)
$ErrorActionPreference = 'Stop'
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $fx 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {throw 'Requires Windows and .NET Framework 4.8 (x64).'}
$refs = @('mscorlib.dll','System.dll','System.Core.dll','System.Xml.dll','System.Xml.Linq.dll','System.Xaml.dll','System.Drawing.dll','System.Windows.Forms.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll')
$opts = @('/nologo','/noconfig','/nostdlib+','/optimize+','/platform:x64','/codepage:65001','/warn:4')
foreach ($library in $refs) {$opts+='/reference:'+(Join-Path $fx $library)}
$opts+='/resource:'+(Join-Path $PSScriptRoot 'art\C盘空间清理.svg')+',Pet.svg'
$inputs = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -File -Filter '*.cs' | Select-Object -ExpandProperty FullName)
if ($TestBuild) {
    if(-not $TestFolder) {throw 'Pass a dedicated test directory.'}
    $testPath=(Resolve-Path -LiteralPath $TestFolder).Path
    $inputs+=Join-Path $testPath 'Tests.cs'
    $opts+=@('/target:exe','/define:TEST','/main:CDrivePet.Tests',('/out:'+(Join-Path $testPath 'Checks.exe')))
} else {
    $opts+=@('/target:winexe','/main:CDrivePet.Program')
    $opts+='/win32icon:'+(Join-Path $PSScriptRoot 'art\Pet.ico')
    $opts+='/win32manifest:'+(Join-Path $PSScriptRoot 'src\app.manifest')
    $opts+='/out:'+(Join-Path $PSScriptRoot 'CDrivePet.exe')
}
& $compiler @opts @inputs
if ($LASTEXITCODE -ne 0){throw 'Build failed.'}
Write-Host 'Build OK.'

