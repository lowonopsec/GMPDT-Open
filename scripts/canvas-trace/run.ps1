# Run from the repository root in PowerShell 7 on a disposable Windows desktop.
param([string]$Revision = 'HEAD')
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$work = Join-Path ([IO.Path]::GetTempPath()) ("canvas-" + [guid]::NewGuid())
New-Item -ItemType Directory $work | Out-Null
Get-CimInstance Win32_VideoController | Format-List Name,DriverVersion,CurrentHorizontalResolution,CurrentVerticalResolution,CurrentRefreshRate
Get-CimInstance Win32_Processor | Select-Object -ExpandProperty Name
git archive $Revision -o "$work/source.tar"
tar xf "$work/source.tar" -C $work
python scripts/canvas-trace/instrument.py $work
dotnet build "$work/src/Gmpdt.Desktop" -c Release -p:NuGetLockFilePath=packages.candidate.lock.json -p:EnableMagickCodecs=false
$exe = "$work/src/Gmpdt.Desktop/bin/Release/net10.0/GMPDT.Linux.exe"
$child = Start-Process $exe -ArgumentList '--no-plugins' -WorkingDirectory (Get-Location).Path -PassThru
if (!$child.WaitForExit(240000)) { $child.Kill(); throw 'Trace timeout' }
if (Test-Path frames.jsonl) { Get-Content frames.jsonl | ForEach-Object { Write-Host "FRAME $Revision $_" } }
if ($child.ExitCode) {
    if (Test-Path trace-error.txt) { Get-Content trace-error.txt }
    throw "Trace exited with $($child.ExitCode)"
}
Get-Content frames.jsonl | ForEach-Object { ConvertFrom-Json $_ } | Group-Object action | ForEach-Object {
    $stats = $_.Group | Measure-Object total -Average -Maximum
    Write-Host "$($_.Name) count=$($stats.Count) mean=$($stats.Average) max=$($stats.Maximum)"
}
