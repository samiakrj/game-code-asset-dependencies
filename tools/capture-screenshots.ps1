# Captures the raw user-guide screenshots of CADEX, then writes hero-light.png and hero-dark.png to docs/images.
# Run from the repository root in Windows PowerShell 5.1. PowerShell 7 cannot become per-monitor DPI aware.
#   powershell -ExecutionPolicy Bypass -File tools/capture-screenshots.ps1 -Out <raw folder> [-Display DISPLAY2]
#   dotnet run tools/annotate-screenshots.cs -- <raw folder>
# Needs a Debug build of CADEX, Unity, and the demo project with three uncommitted changes (see CONTRIBUTING.md).
# -Display names a monitor at 100 % scale. Omit it when the main monitor is at 100 %.
# The script clicks and types in the CADEX window. Do not use the mouse or the keyboard while it runs.
# The -Click coordinates are pixels of the 1402x892 window frame, the same as in tools/screenshots.json.
param([Parameter(Mandatory = $true)][string]$Out, [string]$Display, [string]$Project = 'C:\Demo\SampleGame')
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$exe = Join-Path $repo 'src\DependencyExplorer.Desktop\bin\Debug\net10.0\CADEX.exe'
$settings = Join-Path $env:APPDATA 'CADEX\settings.json'
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Win {
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
  [DllImport("user32.dll")] public static extern void keybd_event(byte k, byte s, int f, int e);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(int f, int x, int y, int d, int e);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out R r);
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out R r, int s);
  public struct R { public int L, T, Rt, B; }
}
'@
[Win]::SetProcessDpiAwarenessContext([IntPtr]-4) | Out-Null   # Per-monitor v2: all coordinates are physical pixels.
New-Item -ItemType Directory -Force $Out, (Split-Path $settings) | Out-Null

function Get-Cadex { Get-Process CADEX -ErrorAction SilentlyContinue | Where-Object MainWindowHandle -ne 0 | Select-Object -First 1 }
function Get-Frame($p) { $r = New-Object Win+R; [Win]::DwmGetWindowAttribute($p.MainWindowHandle, 9, [ref]$r, 16) | Out-Null; $r }

# Starts CADEX with fixed settings and sets the visible window frame to 1402 x FrameH pixels.
function Start-Cadex([string]$Theme = 'Light', [int]$Height = 860, [int]$FrameH = 892, [switch]$NoProject) {
  Get-Process CADEX -ErrorAction SilentlyContinue | Stop-Process; Start-Sleep 1
  $json = @{ theme = $Theme; recentProjects = @($Project); windowWidth = 1400; windowHeight = $Height; windowMaximized = $false
    explorerWidth = 290; inspectorWidth = 380; explorerOpen = $true; inspectorOpen = $true } | ConvertTo-Json -Compress
  Set-Content $settings $json -NoNewline
  if ($NoProject) { Start-Process $exe } else { Start-Process $exe -ArgumentList "`"$Project`"" }
  $p = $null; for ($i = 0; $i -lt 60 -and -not $p; $i++) { Start-Sleep -Milliseconds 500; $p = Get-Cadex }
  if (-not $p) { throw 'CADEX did not start.' }
  Start-Sleep 8   # The app sets its own position while it starts. Move it after that.
  $x = 20; $y = 20
  if ($Display) {
    $screen = [System.Windows.Forms.Screen]::AllScreens | Where-Object { $_.DeviceName -like "*$Display" }
    if (-not $screen) { throw "No monitor $Display." }
    $x += $screen.WorkingArea.X; $y += $screen.WorkingArea.Y
  }
  [Win]::SetWindowPos($p.MainWindowHandle, [IntPtr]::Zero, $x, $y, 0, 0, 0x0005) | Out-Null; Start-Sleep 2
  # The window rect also has invisible borders. Add them to get the exact visible frame.
  $w = New-Object Win+R; [Win]::GetWindowRect($p.MainWindowHandle, [ref]$w) | Out-Null; $f = Get-Frame $p
  [Win]::SetWindowPos($p.MainWindowHandle, [IntPtr]::Zero, 0, 0, 1402 + ($w.Rt - $w.L) - ($f.Rt - $f.L), $FrameH + ($w.B - $w.T) - ($f.B - $f.T), 0x0006) | Out-Null
  Start-Sleep 2
}

# Clicks the frame-relative points, sends the keys, and saves the window frame to $Out\$Name (if a name is given).
function Save-Shot([string]$Name, [int[]]$Click = @(), [string]$Keys = '', [int]$Wait = 900) {
  $p = Get-Cadex
  [Win]::keybd_event(0x87, 0, 0, 0); [Win]::keybd_event(0x87, 0, 2, 0)   # A key press (F24) lets SetForegroundWindow work.
  [Win]::SetForegroundWindow($p.MainWindowHandle) | Out-Null; Start-Sleep -Milliseconds 400
  $r = Get-Frame $p
  for ($i = 0; $i -lt $Click.Count; $i += 2) {
    [Win]::SetCursorPos($r.L + $Click[$i], $r.T + $Click[$i + 1]) | Out-Null
    [Win]::mouse_event(2, 0, 0, 0, 0); [Win]::mouse_event(4, 0, 0, 0, 0); Start-Sleep -Milliseconds $Wait
  }
  foreach ($k in ($Keys -split '\|')) { if ($k) { [System.Windows.Forms.SendKeys]::SendWait($k); Start-Sleep -Milliseconds 600 } }
  [Win]::SetCursorPos($r.Rt + 40, $r.B - 5) | Out-Null   # No hover state in the image.
  Start-Sleep -Milliseconds 700
  if (-not $Name) { return }
  # Never save an image that can show another application.
  $fg = 0; [Win]::GetWindowThreadProcessId([Win]::GetForegroundWindow(), [ref]$fg) | Out-Null
  if ($fg -ne $p.Id) { throw "CADEX is not in front for $Name." }
  $bmp = New-Object System.Drawing.Bitmap ($r.Rt - $r.L), ($r.B - $r.T)
  [System.Drawing.Graphics]::FromImage($bmp).CopyFromScreen($r.L, $r.T, 0, 0, $bmp.Size)
  $bmp.Save((Join-Path $Out $Name)); $bmp.Dispose()
  "$Name $($r.Rt - $r.L)x$($r.B - $r.T)"
}

# Waits until the status bar says that the analysis ended.
function Wait-Analysis {
  $A = [System.Windows.Automation.AutomationElement]
  $text = [System.Windows.Automation.PropertyCondition]::new($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
  $deadline = (Get-Date).AddMinutes(5); $status = $null
  do {
    Start-Sleep 3
    try { $status = $A::FromHandle((Get-Cadex).MainWindowHandle).FindAll('Descendants', $text) | ForEach-Object { $_.Current.Name } |
        Where-Object { $_ -match '^Analysis (completed|failed|cancelled)|^The graphs are current' } | Select-Object -First 1 }
    catch { }   # UI Automation can fail while the window updates.
  } until ($status -or (Get-Date) -gt $deadline)
  if (-not $status) { throw 'The analysis did not end in 5 minutes.' }
  Start-Sleep 2
}

$backup = if (Test-Path $settings) { Get-Content $settings -Raw }
try {
  Start-Cadex -NoProject
  Start-Sleep 3   # Let the Windows popups of a new window go away.
  Save-Shot start.png
  Save-Shot -Click 465,365 -Wait 4000                         # Open the recent project.
  Save-Shot main-window.png -Click 64,710 -Wait 1500          # Player.prefab
  Save-Shot edge.png -Click 656,600 -Wait 1200                # Player.prefab -> Player.mat edge
  Save-Shot transitive.png -Click 1041,142,477,144 -Wait 1800 # Node tab, Transitive
  Copy-Item (Join-Path $Out transitive.png) (Join-Path $repo docs\images\hero-light.png)
  Save-Shot impact.png -Click 477,144,52,575,554,144 -Wait 1500   # Transitive off, Health.cs, Impact
  Save-Shot -Click 554,144,150,172 -Keys '^3|Weapon' -Wait 800    # Impact off, Code <-> Assets, search
  Save-Shot code-assets.png -Click 50,290 -Wait 1800          # Weapon
  Save-Shot code-edge.png -Click 656,660 -Wait 1500           # ReferencesAsset edge
  Save-Shot -Keys '^1|^3' -Wait 800; Start-Sleep 2            # A mode change clears the selection.
  Save-Shot diagnostics.png -Click 1158,142 -Wait 1200        # Diagnostics tab

  Start-Cadex
  Save-Shot -Click 523,92 -Wait 4000; Wait-Analysis           # Analyze
  Save-Shot git-sources.png -Click 185,246 -Wait 900          # Open the Git changes list.
  Save-Shot -Click 148,318 -Wait 2500                         # Uncommitted
  Save-Shot git-changes.png -Click 52,330 -Wait 1800          # Health.cs

  Start-Cadex
  Save-Shot -Click 64,710,29,51 -Wait 1200                    # Player.prefab, File
  Save-Shot -Click 76,116 -Wait 1500                          # Clean up project...
  Save-Shot cleanup.png -Click 490,474 -Wait 800              # Remove the exporter package
  Save-Shot -Click 819,577 -Wait 2500                         # Delete
  Save-Shot consent.png -Click 523,92 -Wait 3000              # Analyze
  Save-Shot -Click 795,484 -Wait 500; Wait-Analysis           # Install package
  Save-Shot analyzed.png -Wait 100

  Start-Cadex -Theme Dark
  Save-Shot hero-dark.png -Click 64,710,477,144 -Wait 1800
  Move-Item -Force (Join-Path $Out hero-dark.png) (Join-Path $repo docs\images\hero-dark.png)

  Start-Cadex -Height 760 -FrameH 792
  Save-Shot analyzing.png -Click 623,92 -Wait 2600            # Rebuild
  Wait-Analysis
}
finally {
  Get-Process CADEX -ErrorAction SilentlyContinue | Stop-Process
  if ($null -ne $backup) { Set-Content $settings $backup -NoNewline } else { Remove-Item $settings -ErrorAction SilentlyContinue }
  # The clean-up step installs the exporter of this branch again. Keep the committed copy of the demo project.
  git -C $Project checkout -- Packages
}
