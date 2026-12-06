# Tests a release on a clean Windows 11 in Windows Sandbox (brief §14): install, download a model, chat, with nothing
# installed by hand. in-sandbox.ps1 does the steps inside; the results come back in dist\sandbox-<version>-<time>.
#
#   powershell -ExecutionPolicy Bypass -File scripts\sandbox\clean-pc-test.ps1 [-Version 1.14.19] [-Setup <setup.exe>]
#
# -Setup tests a setup that is not published yet (the NVIDIA pack is not tested: the sandbox has no NVIDIA card).
# Needs Windows Sandbox, a Windows feature the owner turns on. The script changes nothing on this PC: everything in the
# sandbox is thrown away when it closes. The sandbox gets no graphics card (vGPU off), so the app computes on the
# processor, and no clipboard, microphone or camera.
param(
    [string]$Version = "",
    [string]$Setup = "",
    [string]$Model = "Ling-3.0-tiny Q4",
    [int]$MemoryMB = 12288,
    [int]$Minutes = 120,
    [switch]$Keep
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if (-not $Version) { $Version = [regex]::Match((Get-Content "$root\Directory.Build.props" -Raw), "<Version>([^<]+)</Version>").Groups[1].Value }
$sandbox = Get-Command WindowsSandbox.exe -ErrorAction SilentlyContinue
if (-not $sandbox) {
    throw "Windows Sandbox is not turned on. As administrator: Enable-WindowsOptionalFeature -Online -FeatureName Containers-DisposableClientVM -All, then restart."
}
if (Get-Process WindowsSandboxRemoteSession, WindowsSandboxClient -ErrorAction SilentlyContinue) { throw "a sandbox is already open: Windows runs one at a time" }

$results = Join-Path $root ("dist\sandbox-{0}-{1:yyyyMMdd-HHmmss}" -f $Version, (Get-Date))
New-Item -ItemType Directory -Force $results | Out-Null
$arguments = "-Version $Version -Model `"$Model`""
if ($Setup) {
    Copy-Item $Setup (Join-Path $results "setup-under-test.exe")
    $arguments += " -Setup C:\wam-results\setup-under-test.exe"
}
$wsb = Join-Path $results "clean-pc.wsb"
@"
<Configuration>
  <vGPU>Disable</vGPU>
  <Networking>Default</Networking>
  <MemoryInMB>$MemoryMB</MemoryInMB>
  <ClipboardRedirection>Disable</ClipboardRedirection>
  <AudioInput>Disable</AudioInput>
  <VideoInput>Disable</VideoInput>
  <PrinterRedirection>Disable</PrinterRedirection>
  <MappedFolders>
    <MappedFolder><HostFolder>$PSScriptRoot</HostFolder><SandboxFolder>C:\wam-test</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$results</HostFolder><SandboxFolder>C:\wam-results</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>
  </MappedFolders>
  <LogonCommand><Command>powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\wam-test\in-sandbox.ps1 $arguments</Command></LogonCommand>
</Configuration>
"@ | Set-Content -Path $wsb -Encoding UTF8

"results: $results"
Start-Process $sandbox.Source -ArgumentList "`"$wsb`""
$t = [Diagnostics.Stopwatch]::StartNew()
$seen = 0
while (-not (Test-Path (Join-Path $results "done.json"))) {
    if ($t.Elapsed.TotalMinutes -gt $Minutes) { "no end after $Minutes min"; break }
    Start-Sleep 10
    $log = Join-Path $results "log.txt"
    if (Test-Path $log) {
        $lines = @(Get-Content $log -Encoding UTF8)
        if ($lines.Count -gt $seen) { $lines[$seen..($lines.Count - 1)]; $seen = $lines.Count }
    }
    if ($t.Elapsed.TotalMinutes -gt 3 -and -not (Get-Process WindowsSandboxRemoteSession, WindowsSandboxClient -ErrorAction SilentlyContinue)) { "the sandbox was closed"; break }
}

$file = Join-Path $results "result.json"
if (Test-Path $file) {
    $r = Get-Content $file -Raw -Encoding UTF8 | ConvertFrom-Json
    ""
    foreach ($s in $r.steps) { "{0,-15} {1,-6} {2,7} s  {3}" -f $s.step, $(if ($s.ok) { "ok" } else { "FAILED" }), $s.seconds, $s.detail }
}
if (-not $Keep) { Get-Process WindowsSandboxRemoteSession, WindowsSandboxClient -ErrorAction SilentlyContinue | Stop-Process -Force }
