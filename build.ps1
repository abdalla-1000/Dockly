$ErrorActionPreference = "Stop"
if (Get-Process -Name "Dockly" -ErrorAction SilentlyContinue) {
    throw "Dockly.exe is currently running. Please close Dockly before building."
}
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$fw = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319"
$csc = Join-Path $fw "csc.exe"
if (-not (Test-Path -LiteralPath $csc)) {
    throw "csc.exe not found at: $csc"
}
$wpf = Join-Path $fw "WPF"
$outExe = Join-Path $dir "Dockly.exe"
$hlslPath = Join-Path $dir "WaterDroplet.hlsl"
$psPath = Join-Path $dir "WaterDroplet.ps"

# 1. Compile HLSL ps_2_0 pixel shader using built-in Windows d3dcompiler_47.dll
if (-not ("HlslCompiler" -as [type])) {
    Add-Type -TypeDefinition @"
using System;
using System.IO;
using System.Runtime.InteropServices;

public static class HlslCompiler
{
    [ComImport]
    [Guid("8BA5FB08-5195-40e2-AC58-0D989C3A0102")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ID3DBlob
    {
        [PreserveSig] IntPtr GetBufferPointer();
        [PreserveSig] IntPtr GetBufferSize();
    }

    [DllImport("d3dcompiler_47.dll", CharSet = CharSet.Ansi)]
    private static extern int D3DCompile(
        byte[] pSrcData, IntPtr SrcDataSize, string pSourceName,
        IntPtr pDefines, IntPtr pInclude, string pEntrypoint, string pTarget,
        uint Flags1, uint Flags2, out ID3DBlob ppCode, out ID3DBlob ppErrorMsgs);

    public static void Compile(string hlslFile, string psOutFile, string profile)
    {
        byte[] src = File.ReadAllBytes(hlslFile);
        ID3DBlob code;
        ID3DBlob err;
        int hr = D3DCompile(src, (IntPtr)src.Length, hlslFile, IntPtr.Zero, IntPtr.Zero,
            "main", profile, (1u << 15), 0, out code, out err);
        if (hr != 0 || code == null)
        {
            string msg = "HR=" + hr;
            if (err != null)
            {
                IntPtr ep = err.GetBufferPointer();
                int es = (int)err.GetBufferSize();
                if (ep != IntPtr.Zero && es > 0) msg += " | " + Marshal.PtrToStringAnsi(ep, es);
                Marshal.ReleaseComObject(err);
            }
            throw new InvalidOperationException("HLSL compile failed: " + msg);
        }

        try
        {
            IntPtr ptr = code.GetBufferPointer();
            int len = (int)code.GetBufferSize();
            byte[] bytecode = new byte[len];
            Marshal.Copy(ptr, bytecode, 0, len);
            File.WriteAllBytes(psOutFile, bytecode);
        }
        finally
        {
            Marshal.ReleaseComObject(code);
            if (err != null) Marshal.ReleaseComObject(err);
        }
    }
}
"@
}

[HlslCompiler]::Compile($hlslPath, $psPath, "ps_2_0")
Write-Output "Compiled shader: $psPath"

# 2. Compile WPF C# executable
$sources = @(
    (Join-Path $dir "AssemblyInfo.cs"),
    (Join-Path $dir "Models.cs"),
    (Join-Path $dir "IconExtractor.cs"),
    (Join-Path $dir "LiquidGlassSurface.cs"),
    (Join-Path $dir "AddItemDialog.cs"),
    (Join-Path $dir "StartupManager.cs"),
    (Join-Path $dir "ContextMenuRegistrar.cs"),
    (Join-Path $dir "ControlCenterWindow.cs"),
    (Join-Path $dir "MainWindow.cs"),
    (Join-Path $dir "Program.cs")
)

$refs = @(
    "$wpf\PresentationFramework.dll",
    "$wpf\PresentationCore.dll",
    "$wpf\WindowsBase.dll",
    "$fw\System.Xaml.dll",
    "$fw\System.dll",
    "$fw\System.Core.dll",
    "$fw\System.Drawing.dll",
    "$fw\System.Windows.Forms.dll",
    "$fw\System.Web.Extensions.dll",
    "$fw\Microsoft.CSharp.dll"
)

$icoPath = Join-Path $dir "app.ico"
$manifestPath = Join-Path $dir "app.manifest"
$argList = @(
    "/nologo",
    "/target:winexe",
    "/platform:x64",
    "/utf8output",
    "/optimize+",
    "/highentropyva+",
    "/out:$outExe"
)
if (Test-Path -LiteralPath $icoPath) { $argList += "/win32icon:$icoPath" }
if (Test-Path -LiteralPath $manifestPath) { $argList += "/win32manifest:$manifestPath" }
foreach ($r in $refs) {
    $argList += "/reference:$r"
}
$argList += $sources

& $csc @argList
if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed with exit code $LASTEXITCODE"
}

Write-Output "Built: $outExe"

$shareDir = Join-Path $dir "Dockly-Shareable"
if (Test-Path -LiteralPath $shareDir) {
    Remove-Item -LiteralPath $shareDir -Recurse -Force
}
$stageDir = Join-Path $shareDir "Dockly"
New-Item -ItemType Directory -Force -Path $stageDir | Out-Null

Copy-Item -LiteralPath $outExe -Destination (Join-Path $stageDir "Dockly.exe") -Force
$exeConfigPath = Join-Path $dir "Dockly.exe.config"
if (-not (Test-Path -LiteralPath $exeConfigPath)) {
    throw "Missing Dockly.exe.config at: $exeConfigPath"
}
Copy-Item -LiteralPath $exeConfigPath -Destination (Join-Path $stageDir "Dockly.exe.config") -Force
Copy-Item -LiteralPath $psPath -Destination (Join-Path $stageDir "WaterDroplet.ps") -Force
$srcLicense = Join-Path $dir "LICENSE"
if (Test-Path -LiteralPath $srcLicense) {
    Copy-Item -LiteralPath $srcLicense -Destination (Join-Path $stageDir "LICENSE") -Force
}
$srcIcons = Join-Path $dir "icons"
$dstIcons = Join-Path $stageDir "icons"
if (Test-Path -LiteralPath $srcIcons) {
    New-Item -ItemType Directory -Force -Path $dstIcons | Out-Null
    Get-ChildItem -LiteralPath $srcIcons -File | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $dstIcons $_.Name) -Force
    }
}
$srcThemes = Join-Path $dir "themes"
$dstThemes = Join-Path $stageDir "themes"
if (Test-Path -LiteralPath $srcThemes) {
    Copy-Item -LiteralPath $srcThemes -Destination $dstThemes -Recurse -Force
}

$readmeTxt = @'
Dockly v1.0.0-beta (Public Beta) - Liquid Glass Edge Dock for Windows 10 / 11
=============================================================================

Thank you for trying the Dockly Public Beta!
If you run into any bugs or have feedback, please open an issue on GitHub:
https://github.com/abdalla-1000/Dockly/issues

Quick Start:
1. Extract this entire Dockly\ folder to a permanent location (for example, C:\Dockly\)
   before your first run so Windows startup and Explorer integration paths stay valid.
2. Double-click Dockly.exe to launch.
   - Windows SmartScreen note: Because this public beta binary is not code-signed,
     Windows Defender SmartScreen may show a warning on first launch. Click
     "More info" -> "Run anyway" (or clone the source repository from
     https://github.com/abdalla-1000/Dockly.git and run:
     powershell -ExecutionPolicy Bypass -File .\build.ps1).
3. Move your cursor to the middle-right edge of your screen to reveal the dock.
4. Double-click or right-click the Dockly icon in the Windows System Tray to open
   the Control Center, toggle "Fast Startup with Windows", toggle Explorer
   right-click integration, or exit cleanly.

Features:
- Live folder sync: Drop folders or shortcuts into %USERPROFILE%\Dockly_Desktop
  and Dockly updates categories automatically. If Dockly is run from a read-only
  directory (such as Program Files), settings fall back to %LOCALAPPDATA%\Dockly.
- Explorer right-click integration:
  * "Send to Dockly" (moves an item into a category)
  * "Make a shortcut in Dockly" (creates a .lnk shortcut without moving files)
- Long-press (260ms) any category or item on the dock to drag and reorder.
- 5 switchable themes: Glass, Frost, Stone, Crystal, and Brass.

Uninstall / Clean Removal:
- Run the following command in PowerShell inside this folder to stop Dockly.exe
  and remove its Scheduled Tasks, Run registry values, and Explorer context
  menu entries before deleting the folder:
  powershell -ExecutionPolicy Bypass -File .\uninstall.ps1
- Your synced shortcuts and folders in %USERPROFILE%\Dockly_Desktop are preserved
  on uninstall so no personal files are deleted. State fallback data (if any)
  lives in %LOCALAPPDATA%\Dockly.
'@
[System.IO.File]::WriteAllText((Join-Path $stageDir "README.txt"), $readmeTxt, [System.Text.UTF8Encoding]::new($false))

$uninstallPs1 = @'
$ErrorActionPreference = "Stop"
$failed = @()

Write-Output "Stopping Dockly..."
$procs = Get-Process -Name "Dockly","EdgeDock" -ErrorAction SilentlyContinue
if ($procs) {
    try {
        $procs | Stop-Process -Force -ErrorAction Stop
        Start-Sleep -Milliseconds 500
        Write-Output "Stopped running Dockly processes."
    }
    catch {
        $failed += "Stop process Dockly/EdgeDock: $($_.Exception.Message)"
    }
}

foreach ($taskName in @("Dockly_FastStart", "EdgeDock_FastStart")) {
    $task = Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
    if ($task) {
        try {
            Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction Stop
            Write-Output "Removed Scheduled Task: $taskName"
        }
        catch {
            $failed += "Remove Scheduled Task '$taskName': $($_.Exception.Message)"
        }
    }
}

$runKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
if (Test-Path -LiteralPath $runKey) {
    try {
        $runKeyObj = Get-Item -LiteralPath $runKey -ErrorAction Stop
        $existingValues = $runKeyObj.GetValueNames()
        foreach ($valName in @("Dockly", "EdgeDock")) {
            if ($existingValues -contains $valName) {
                try {
                    Remove-ItemProperty -LiteralPath $runKey -Name $valName -ErrorAction Stop
                    Write-Output "Removed Run registry entry: $valName"
                }
                catch {
                    $failed += "Remove Run value '$valName': $($_.Exception.Message)"
                }
            }
        }
    }
    catch {
        $failed += "Inspect Run registry key: $($_.Exception.Message)"
    }
}

$ctxKeys = @(
    "HKCU:\Software\Classes\*\shell\EdgeDockAdd",
    "HKCU:\Software\Classes\Directory\shell\EdgeDockAdd",
    "HKCU:\Software\Classes\lnkfile\shell\EdgeDockAdd",
    "HKCU:\Software\Classes\*\shell\EdgeDockSend",
    "HKCU:\Software\Classes\Directory\shell\EdgeDockSend",
    "HKCU:\Software\Classes\lnkfile\shell\EdgeDockSend",
    "HKCU:\Software\Classes\EdgeDockAddMenu",
    "HKCU:\Software\Classes\EdgeDockSendMenu"
)
foreach ($k in $ctxKeys) {
    if (Test-Path -LiteralPath $k) {
        try {
            Remove-Item -LiteralPath $k -Recurse -Force -ErrorAction Stop
            Write-Output "Removed context menu key: $k"
        }
        catch {
            $failed += "Remove registry key '$k': $($_.Exception.Message)"
        }
    }
}

if ($failed.Count -gt 0) {
    Write-Warning "Uninstall completed with $($failed.Count) error(s):"
    foreach ($msg in $failed) {
        Write-Warning "  - $msg"
    }
    exit 1
}

Write-Output "Dockly stopped and Windows integration cleaned up cleanly."
Write-Output "Your personal synced items in $env:USERPROFILE\Dockly_Desktop were preserved."
'@
[System.IO.File]::WriteAllText((Join-Path $stageDir "uninstall.ps1"), $uninstallPs1, [System.Text.UTF8Encoding]::new($false))

Write-Output "Synced to: $stageDir"

$zipPath = Join-Path $dir "Dockly-Shareable.zip"
if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
Compress-Archive -LiteralPath $stageDir -DestinationPath $zipPath -Force
Write-Output "Packaged: $zipPath"
