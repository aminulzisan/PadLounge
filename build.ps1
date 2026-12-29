<#
    Builds PadLounge.exe and its tests. Nothing is downloaded: it uses the C# compiler from Visual Studio
    or the free Visual Studio Build Tools, and the .NET Framework 4.8 that is part of Windows.

    .\build.ps1          build dist\PadLounge.exe
    .\build.ps1 -Test    build, then run the tests
#>
param([switch]$Test, [switch]$TestsOnly)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

$csc = Get-ChildItem -ErrorAction SilentlyContinue -Path @(
    "$env:ProgramFiles\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\Roslyn\csc.exe"
    "${env:ProgramFiles(x86)}\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\Roslyn\csc.exe"
) | Sort-Object { $_.VersionInfo.FileVersionRaw } -Descending | Select-Object -First 1
if (-not $csc) { throw 'No C# compiler found. Install "Build Tools for Visual Studio 2022" with the ".NET desktop build tools" workload.' }

$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$refs = @('mscorlib', 'System', 'System.Core', 'System.Drawing', 'System.Management', 'System.Web.Extensions', 'System.Windows.Forms',
    'System.Xaml', 'System.Xml', 'System.Xml.Linq', 'Microsoft.CSharp', 'WPF\PresentationCore', 'WPF\PresentationFramework',
    'WPF\UIAutomationClient', 'WPF\UIAutomationTypes', 'WPF\WindowsBase') | ForEach-Object { "/r:$fw\$_.dll" }
$common = @('/nologo', '/nostdlib+', '/langversion:latest', '/platform:x64', '/optimize+', '/debug:portable', '/deterministic+', "/pathmap:$root=PadLounge",
    '/warn:4', '/nowarn:0649,0169,0414', '/utf8output', "/win32manifest:$root\src\app.manifest", "/recurse:$root\src\*.cs") + $refs

New-Item -ItemType Directory -Force "$root\build", "$root\dist" | Out-Null
$icon = "$root\assets\padlounge.ico"
$app = @('/target:winexe', "/out:$root\dist\PadLounge.exe", "/pdb:$root\build\PadLounge.pdb", '/main:PadLounge.Program')
if (Test-Path $icon) { $app += "/win32icon:$icon"; $app += "/resource:$icon,padlounge.ico" }
$tests = @('/target:exe', "/out:$root\build\PadLounge.Tests.exe", '/main:PadLounge.Tests.TestProgram', "/recurse:$root\tests\*.cs")

$jobs = @()
if (-not $TestsOnly) { $jobs += , @('PadLounge.exe', $app) }
$jobs += , @('Tests', $tests)
$running = foreach ($job in $jobs) {
    $rsp = "$root\build\$($job[0]).rsp"
    (($common + $job[1]) | ForEach-Object { if ($_ -match '\s') { $_ -replace '^(/[^:]+:)(.*)$', '$1"$2"' } else { $_ } }) | Set-Content -Encoding UTF8 $rsp
    $p = Start-Process -FilePath $csc.FullName -ArgumentList '/noconfig', "`"@$rsp`"" -NoNewWindow -PassThru -RedirectStandardOutput "$rsp.log"
    $null = $p.Handle      # keeps ExitCode readable after the process ends
    [pscustomobject]@{ Name = $job[0]; Process = $p; Log = "$rsp.log" }
}
$failed = $false
foreach ($r in $running) {
    $r.Process.WaitForExit()
    Get-Content $r.Log | Select-Object -Unique
    if ($r.Process.ExitCode -ne 0) { $failed = $true; Write-Host "$($r.Name): build failed" } else { Write-Host "$($r.Name): built" }
}
if ($failed) { exit 1 }
if ($Test) { & "$root\build\PadLounge.Tests.exe"; exit $LASTEXITCODE }
