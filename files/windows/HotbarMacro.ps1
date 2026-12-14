# Decrade's Hotbar Macro for Windows.
# Started by "Start on Windows.bat" or the desktop shortcut. Compiles HotbarEngine.cs once (kept in %APPDATA%),
# serves the window from a small web server only this PC can reach, and opens it in Microsoft Edge.
# Closing that window closes the macro.
# Rebuilt from Syspalk's Boosting Assistance Macro 1.4 (GNU LGPL 2.1).
param([switch]$SelfTest)

$ErrorActionPreference = 'Stop'
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path          # ...\files\windows
$Files = Split-Path -Parent $Here                                 # ...\files
$Root = Split-Path -Parent $Files                                 # the folder the user unzipped
$AppName = "Decrade's Hotbar Macro"
$DataDir = Join-Path $env:APPDATA $AppName
New-Item -ItemType Directory -Force -Path $DataDir | Out-Null
$StartupLog = Join-Path $DataDir 'startup.log'

Add-Type -AssemblyName System.Windows.Forms

function Write-StartupLog([string]$msg) {
  try { Add-Content -Path $StartupLog -Value ('[' + (Get-Date -Format 's') + '] ' + $msg) } catch { }
}

function Show-Problem([string]$msg) {
  Write-StartupLog $msg
  [System.Windows.Forms.MessageBox]::Show($msg + "`n`nDetails were saved in:`n" + $StartupLog, $AppName, 'OK', 'Error') | Out-Null
}

# ---------------------------------------------------------------- the engine (compiled once, then loaded from %APPDATA%)
function Load-Engine {
  if ('DecradeHotbar.Engine' -as [type]) { return }
  $csPath = Join-Path $Here 'HotbarEngine.cs'
  $src = [IO.File]::ReadAllText($csPath)
  $sha = [Security.Cryptography.SHA256]::Create()
  $hash = ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($src))) -replace '-', '').Substring(0, 16)
  $dll = Join-Path $DataDir ("engine-" + $hash + ".dll")
  $refs = @('System.Drawing', 'System.Web.Extensions', 'System.Core')
  if (-not (Test-Path $dll)) {
    Get-ChildItem -Path $DataDir -Filter 'engine-*.dll' -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
    try {
      Add-Type -TypeDefinition $src -Language CSharp -ReferencedAssemblies $refs -OutputAssembly $dll -OutputType Library -IgnoreWarnings
    } catch {
      Write-StartupLog ('Saving the compiled engine failed, compiling in memory: ' + $_.Exception.Message)
      if (Test-Path $dll) { Remove-Item $dll -Force -ErrorAction SilentlyContinue }
      Add-Type -TypeDefinition $src -Language CSharp -ReferencedAssemblies $refs -IgnoreWarnings
      return
    }
  }
  if (-not ('DecradeHotbar.Engine' -as [type])) { Add-Type -Path $dll }
}

# ---------------------------------------------------------------- reading the chat with Windows' own text recognition
$script:ocrEngine = $null
$script:asTaskGeneric = $null

function Init-Ocr {
  try {
    Add-Type -AssemblyName System.Runtime.WindowsRuntime
    $null = [Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]
    $null = [Windows.Storage.FileAccessMode, Windows.Storage, ContentType = WindowsRuntime]
    $null = [Windows.Storage.Streams.IRandomAccessStream, Windows.Storage.Streams, ContentType = WindowsRuntime]
    $null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType = WindowsRuntime]
    $null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Graphics, ContentType = WindowsRuntime]
    $null = [Windows.Graphics.Imaging.SoftwareBitmap, Windows.Graphics, ContentType = WindowsRuntime]
    $null = [Windows.Globalization.Language, Windows.Globalization, ContentType = WindowsRuntime]
    $script:asTaskGeneric = [System.WindowsRuntimeSystemExtensions].GetMethods() |
      Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' } |
      Select-Object -First 1
    $script:ocrEngine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
    if ($null -eq $script:ocrEngine) {
      $script:ocrEngine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage((New-Object Windows.Globalization.Language 'en-US'))
    }
    return ($null -ne $script:ocrEngine -and $null -ne $script:asTaskGeneric)
  } catch {
    Write-StartupLog ('Text recognition is not available: ' + $_.Exception.Message)
    return $false
  }
}

function Await($operation, [Type]$resultType) {
  $task = $script:asTaskGeneric.MakeGenericMethod($resultType).Invoke($null, @($operation))
  $null = $task.Wait(-1)
  return $task.Result
}

function Invoke-Ocr([string]$path) {
  $file = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($path)) ([Windows.Storage.StorageFile])
  $stream = Await ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
  try {
    $decoder = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
    $bitmap = Await ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
    $result = Await ($script:ocrEngine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])
    return (($result.Lines | ForEach-Object { $_.Text }) -join "`n")
  } finally {
    $stream.Dispose()
  }
}

# ---------------------------------------------------------------- the window
function Find-Edge {
  $candidates = @()
  try {
    $reg = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe' -ErrorAction Stop).'(default)'
    if ($reg) { $candidates += $reg }
  } catch { }
  foreach ($base in @(${env:ProgramFiles(x86)}, $env:ProgramFiles, $env:LOCALAPPDATA)) {
    if ($base) { $candidates += (Join-Path $base 'Microsoft\Edge\Application\msedge.exe') }
  }
  foreach ($c in $candidates) { if ($c -and (Test-Path $c)) { return $c } }
  return $null
}

function Open-Window([string]$url) {
  $edge = Find-Edge
  if ($edge) {
    $edgeProfile = Join-Path $env:LOCALAPPDATA ($AppName + '\edge')
    $edgeArgs = @(
      ('--app=' + $url),
      ('--user-data-dir="' + $edgeProfile + '"'),
      '--window-size=840,720',
      '--no-first-run',
      '--no-default-browser-check',
      '--disable-background-timer-throttling',
      '--disable-renderer-backgrounding',
      '--disable-backgrounding-occluded-windows',
      '--disable-features=CalculateNativeWinOcclusion,IntensiveWakeUpThrottling'
    )
    return (Start-Process -FilePath $edge -ArgumentList $edgeArgs -PassThru)
  }
  Write-StartupLog 'Microsoft Edge not found, opening the default browser'
  Start-Process $url | Out-Null
  return $null
}

# ---------------------------------------------------------------- desktop shortcut, like the original macro made
function Ensure-Shortcut {
  try {
    $desktop = [Environment]::GetFolderPath('Desktop')
    $lnkPath = Join-Path $desktop ($AppName + '.lnk')
    $target = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $wanted = '-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + $PSCommandPath + '"'
    $shell = New-Object -ComObject WScript.Shell
    $lnk = $shell.CreateShortcut($lnkPath)
    if ($lnk.TargetPath -ne $target -or $lnk.Arguments -ne $wanted) {
      $lnk.TargetPath = $target
      $lnk.Arguments = $wanted
      $lnk.WorkingDirectory = $Root
      $lnk.IconLocation = (Join-Path $Files 'icon.ico') + ',0'
      $lnk.WindowStyle = 7
      $lnk.Description = $AppName
      $lnk.Save()
    }
  } catch {
    Write-StartupLog ('Could not make the desktop shortcut: ' + $_.Exception.Message)
  }
}

# ---------------------------------------------------------------- main
$mutex = $null
$instancePath = Join-Path $DataDir 'instance.json'
try {
  Get-ChildItem -Path $Files -Recurse -File -ErrorAction SilentlyContinue | Unblock-File -ErrorAction SilentlyContinue

  if ($SelfTest) {
    Load-Engine
    [DecradeHotbar.Engine]::SelfTest($Files) | Write-Output
    return
  }

  # one copy at a time: a second start just opens another window on the running one
  $created = $false
  $mutex = New-Object System.Threading.Mutex($true, 'Local\DecradeHotbarMacro', [ref]$created)
  if (-not $created) {
    $mutex.Dispose(); $mutex = $null
    if (Test-Path $instancePath) {
      $inst = Get-Content -Path $instancePath -Raw | ConvertFrom-Json
      $null = Open-Window $inst.url
    }
    return
  }

  Load-Engine
  $engine = New-Object DecradeHotbar.Engine($Files, $DataDir)
  $engine.OcrAvailable = [bool](Init-Ocr | Select-Object -Last 1)
  $url = $engine.Start()
  (@{ url = $url; pid = $PID } | ConvertTo-Json) | Set-Content -Path $instancePath -Encoding UTF8
  Ensure-Shortcut

  $edgeProc = Open-Window $url
  $opened = Get-Date
  while (-not $engine.ShouldQuit()) {
    $req = $engine.NextOcr()
    if ($null -ne $req) {
      try { $req.Result = Invoke-Ocr $req.Path } catch { $req.Error = $_.Exception.Message }
      $req.Done = $true
      continue
    }
    if ($null -ne $edgeProc -and $edgeProc.HasExited) {
      if (((Get-Date) - $opened).TotalSeconds -gt 8) { break }       # the window was closed
      $edgeProc = $null                                               # Edge handed the window to another Edge process
      $engine.UseHeartbeat()
    }
    Start-Sleep -Milliseconds 25
  }

  $engine.Shutdown()
  if ($null -ne $edgeProc -and -not $edgeProc.HasExited) {
    try { $null = $edgeProc.CloseMainWindow(); if (-not $edgeProc.WaitForExit(2000)) { $edgeProc.Kill() } } catch { }
  }
} catch {
  Show-Problem ("$AppName couldn't start.`n`n" + $_.Exception.Message)
} finally {
  if ($null -ne $mutex) {
    try { Remove-Item -Path $instancePath -Force -ErrorAction SilentlyContinue } catch { }
    try { $mutex.ReleaseMutex() } catch { }
    $mutex.Dispose()
  }
}
