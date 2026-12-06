# Runs inside Windows Sandbox, started by clean-pc-test.ps1 (Windows PowerShell 5.1, as in a clean Windows).
# Does what a new user does (brief §14): download the setup from the release, install it, start the app, download a
# model, start it and ask one question. Each step goes into result.json in the results folder, with a screenshot, and
# done.json marks the end. The app runs with its normal data folder: the whole sandbox is thrown away afterwards.
#
# A dry run on the build PC, without installing: -Exe <dist\app\WinAIMagic.exe> -Data <empty folder> -Results <folder>.
param(
    [string]$Version = "",
    [string]$Setup = "",
    [string]$Model = "Ling-3.0-tiny Q4",
    [string]$Question = "What is the capital of France? Answer with one word.",
    [string]$Expect = "Paris",
    [string]$Results = "C:\wam-results",
    [string]$Exe = "",
    [string]$Data = "",
    [int]$DownloadMinutes = 60
)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
$A = [System.Windows.Automation.AutomationElement]
$CT = [System.Windows.Automation.ControlType]
$Scope = [System.Windows.Automation.TreeScope]
$walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
$Repo = "mfidder2026/WinAIMagic"
New-Item -ItemType Directory -Force $Results | Out-Null
$steps = New-Object System.Collections.ArrayList
$info = [ordered]@{ version = $Version; model = $Model; question = $Question; started = (Get-Date).ToString("s"); dryRun = [bool]$Exe }
$script:root = $null
$script:shot = 0

function Log($text) {
    $line = "{0:HH:mm:ss}  {1}" -f (Get-Date), $text
    Add-Content -Path (Join-Path $Results "log.txt") -Value $line -Encoding UTF8
    Write-Host $line
}

function Save([bool]$done = $false) {
    $o = [ordered]@{ info = $info; steps = $steps; done = $done }
    $o | ConvertTo-Json -Depth 6 | Set-Content -Path (Join-Path $Results "result.json") -Encoding UTF8
}

function Shot($name) {
    try {
        $script:shot++
        $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
        if ($script:root) {
            $r = $script:root.Current.BoundingRectangle
            if ($r.Width -gt 0 -and $r.Height -gt 0) { $b = New-Object System.Drawing.Rectangle([int]$r.X, [int]$r.Y, [int]$r.Width, [int]$r.Height) }
        }
        $bmp = New-Object System.Drawing.Bitmap($b.Width, $b.Height)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen($b.X, $b.Y, 0, 0, $bmp.Size)
        $g.Dispose()
        $bmp.Save((Join-Path $Results ("{0:00}-{1}.png" -f $script:shot, $name)), [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
    } catch { Log "screenshot $name failed: $($_.Exception.Message)" }
}

function Finish {
    $info.ended = (Get-Date).ToString("s")
    # the app's own logs, for what the steps do not show
    $appData = if ($Data) { $Data } else { Join-Path $env:LOCALAPPDATA "WinAIMagic" }
    Get-ChildItem $appData -Recurse -Include *.log, *.txt -File -ErrorAction SilentlyContinue | Where-Object { $_.Length -lt 20MB } |
        ForEach-Object { Copy-Item $_.FullName (Join-Path $Results ("app-" + $_.Name)) -ErrorAction SilentlyContinue }
    Save $true
    Set-Content -Path (Join-Path $Results "done.json") -Value "{}" -Encoding UTF8
    Log "done"
    exit
}

# A step: its detail is what the block returns; a throw marks it failed and ends the run.
function Step($name, [scriptblock]$body) {
    $t = [Diagnostics.Stopwatch]::StartNew()
    $s = [ordered]@{ step = $name; ok = $false; seconds = 0; detail = "" }
    [void]$steps.Add($s)
    Save
    Log "$name ..."
    try { $s.detail = [string](& $body); $s.ok = $true }
    catch { $s.detail = "FAILED: " + $_.Exception.Message }
    $s.seconds = [math]::Round($t.Elapsed.TotalSeconds, 1)
    Shot $name
    Save
    Log ("{0}: {1} in {2} s. {3}" -f $name, $(if ($s.ok) { "ok" } else { "FAILED" }), $s.seconds, $s.detail)
    if (-not $s.ok) { Finish }
}

function WaitFor([scriptblock]$cond, [int]$seconds, [string]$what) {
    $t = [Diagnostics.Stopwatch]::StartNew()
    while ($t.Elapsed.TotalSeconds -lt $seconds) {
        $r = & $cond
        if ($r) { return $r }
        Start-Sleep -Milliseconds 500
    }
    throw "no $what after $seconds s"
}

function Cond($name, $type) {
    New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $name)),
        (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, $type)))
}

function Find($name, $type, [int]$index = 0) {
    $all = $script:root.FindAll($Scope::Descendants, (Cond $name $type))
    if ($all.Count -gt $index) { return $all[$index] }
    return $null
}

function Press($el) { $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }

function Texts {
    $all = $script:root.FindAll($Scope::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, $CT::Text)))
    $list = New-Object System.Collections.Generic.List[string]
    foreach ($e in $all) { $list.Add($e.Current.Name) }
    return $list.ToArray()
}

# The first button with one of these names after a model card's title: the card's own (each card has one).
function CardButton($title, [string[]]$names) {
    $e = $walker.GetNextSibling($title)
    for ($k = 0; $e -and $k -lt 40; $k++) {
        if ($e.Current.ControlType -eq $CT::Button -and $names -contains $e.Current.Name) { return $e }
        foreach ($n in $names) {
            $inner = $e.FindFirst($Scope::Descendants, (Cond $n $CT::Button))
            if ($inner) { return $inner }
        }
        $e = $walker.GetNextSibling($e)
    }
    return $null
}

# The model's title on its own card: the name also shows on the card of the chosen model, which has other buttons.
function ModelCard {
    foreach ($t in $script:root.FindAll($Scope::Descendants, (Cond $Model $CT::Text))) {
        if (CardButton $t @("Download", "Start this model")) { return $t }
    }
    return $null
}

function CardText($title, [string]$pattern) {
    if (-not $title) { return "" }
    $e = $walker.GetNextSibling($title)
    for ($k = 0; $e -and $k -lt 40; $k++) {
        if ($e.Current.ControlType -eq $CT::Text -and $e.Current.Name -match $pattern) { return $e.Current.Name }
        $e = $walker.GetNextSibling($e)
    }
    return ""
}

$v = $Version
$installed = Join-Path $env:LOCALAPPDATA "Programs\WinAIMagic\WinAIMagic.exe"

if (-not $Exe) {
    $info.computer = (Get-CimInstance Win32_ComputerSystem | Select-Object -ExpandProperty Model)
    $info.ramGB = [math]::Round((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory / 1GB, 1)
    $info.windows = (Get-CimInstance Win32_OperatingSystem).Caption + " " + [Environment]::OSVersion.Version
    $file = Join-Path $env:TEMP "WinAIMagic-Setup-$v.exe"

    Step "download" {
        if ($Setup) { Copy-Item $Setup $file; return "the given setup: $Setup" }
        $url = "https://github.com/$Repo/releases/download/v$v/WinAIMagic-Setup-$v.exe"
        & curl.exe -L -f -s -S -o $file $url
        if ($LASTEXITCODE -ne 0) { throw "curl $LASTEXITCODE for $url" }
        & curl.exe -L -f -s -S -o "$file.sha256" "$url.sha256"
        if ($LASTEXITCODE -ne 0) { throw "curl $LASTEXITCODE for the .sha256" }
        $want = ((Get-Content "$file.sha256" -Raw).Trim() -split "\s+")[0].ToLower()
        $got = (Get-FileHash $file -Algorithm SHA256).Hash.ToLower()
        if ($want -ne $got) { throw "sha256 $got, the release says $want" }
        "{0:N0} MB, sha256 as the release says" -f ((Get-Item $file).Length / 1MB)
    }

    Step "install" {
        $p = Start-Process $file -ArgumentList "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/CURRENTUSER", "/LOG=`"$Results\setup.log`"" -PassThru -Wait
        if ($p.ExitCode -ne 0) { throw "the setup ended with $($p.ExitCode)" }
        if (-not (Test-Path $installed)) { throw "no $installed" }
        "into " + (Split-Path $installed)
    }
    $Exe = $installed
}

Step "start" {
    $arguments = @()
    if ($Data) { $arguments += "--data=`"$Data`"" }
    if ($arguments.Count) { $p = Start-Process $Exe -ArgumentList $arguments -PassThru } else { $p = Start-Process $Exe -PassThru }
    $handle = WaitFor { $p.Refresh(); if ($p.HasExited) { throw "the app ended with $($p.ExitCode)" }; if ($p.MainWindowHandle -ne 0) { $p.MainWindowHandle } } 120 "window"
    $script:root = $A::FromHandle($handle)
    try { $script:root.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Maximized) } catch { }
    $shown = WaitFor { Texts | Where-Object { $_ -match "^v\d+\.\d+" } | Select-Object -First 1 } 60 "version in the sidebar"
    $info.appVersion = $shown
    Start-Sleep 3
    "the window is there, $shown"
}

Step "system" {
    Press (WaitFor { Find "System" $CT::Button } 30 "System button")
    # the headline once the check is done; "keeping the app from working" alone does not stop the test, a missing part does
    $headline = WaitFor { Texts | Where-Object { $_ -match "keeping the app from working|only a model is still missing|needs is here" } | Select-Object -First 1 } 120 "the check's headline"
    Start-Sleep 2
    $all = Texts
    $info.systemPage = @($all | Where-Object { $_.Length -gt 12 })
    $bad = @($all | Where-Object { $_ -match "missing from the app|Reinstall|is not complete|is incomplete|Missing:" })
    if ($bad.Count) { throw ($headline + " | " + ($bad -join " | ")) }
    $headline
}

Step "download-model" {
    Press (WaitFor { Find "Models" $CT::Button } 30 "Models button")
    $title = WaitFor { ModelCard } 30 "card of $Model with Download"
    $button = CardButton $title @("Download", "Start this model")
    if ($button.Current.Name -eq "Start this model") { return "already downloaded" }
    Press $button
    $t = [Diagnostics.Stopwatch]::StartNew()
    $lastLog = 0
    while ($true) {
        Start-Sleep 5
        $title = ModelCard
        if ($title -and (CardButton $title @("Start this model"))) { break }
        if ($t.Elapsed.TotalMinutes -gt $DownloadMinutes) { throw "not downloaded after $DownloadMinutes min: " + (CardText $title " GB of ") }
        if ($t.Elapsed.TotalSeconds - $lastLog -ge 60) { $lastLog = $t.Elapsed.TotalSeconds; Log ("  " + (CardText $title " GB of |MB/s|failed|error")) }
    }
    $mb = 0
    $folder = if ($Data) { Join-Path $Data "models" } else { Join-Path $env:LOCALAPPDATA "WinAIMagic\models" }
    Get-ChildItem $folder -Recurse -File -ErrorAction SilentlyContinue | ForEach-Object { $mb += $_.Length / 1MB }
    "{0:N0} MB in {1:N1} min" -f $mb, $t.Elapsed.TotalMinutes
}

$short = $Model -replace " Q\d.*$", ""
Step "start-model" {
    $title = WaitFor { ModelCard } 30 "card of $Model"
    $button = CardButton $title @("Start this model")
    if (-not $button) { throw "no 'Start this model' on the card of $Model" }
    Press $button
    $state = WaitFor {
        $all = Texts
        $done = $all | Where-Object { $_ -like "$short active*" -or $_ -like "$short*: error*" } | Select-Object -First 1
        $done
    } 900 "$short active"
    if ($state -like "*error*") { throw $state }
    $state
}

Step "chat" {
    Press (WaitFor { Find "New conversation" $CT::Button } 30 "New conversation button")
    $box = WaitFor { Find "Message" $CT::Edit } 30 "message box"
    Start-Sleep 1
    $before = Texts
    $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Question)
    Start-Sleep 1
    Press (WaitFor { Find "Send" $CT::Button } 10 "Send button")
    $t = [Diagnostics.Stopwatch]::StartNew()
    # Stop shows while the model writes; a quick answer may be over before it is seen
    WaitFor { (Find "Stop" $CT::Button) -or @(Texts | Where-Object { $before -notcontains $_ -and $_ -ne $Question }).Count } 60 "answer starting" | Out-Null
    WaitFor { -not (Find "Stop" $CT::Button) } 600 "end of the answer" | Out-Null
    Start-Sleep 2
    $new = @(Texts | Where-Object { $before -notcontains $_ -and $_ -ne $Question -and $_.Trim() })
    $info.chatTexts = $new
    # the answer's footer: "23.7 tok/s   prompt 91 tok/s"
    $speed = ($new | Where-Object { $_ -match "\d+[.,]\d+ tok/s" } | Select-Object -First 1)
    $answer = ($new -join " | ")
    if ($answer -notmatch [regex]::Escape($Expect)) { throw "the answer does not hold '$Expect': $answer" }
    "answered in {0:N0} s ({1}): {2}" -f $t.Elapsed.TotalSeconds, $speed, $answer
}

Finish
