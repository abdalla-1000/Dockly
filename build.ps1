$ErrorActionPreference = "Stop"
if (Get-Process -Name "Dockly" -ErrorAction SilentlyContinue) {
    throw "Dockly.exe is currently running. Please close Dockly before building."
}
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$fw = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$csc = Join-Path $fw "csc.exe"
$wpf = Join-Path $fw "WPF"
$outExe = Join-Path $dir "Dockly.exe"
$hlslPath = Join-Path $dir "WaterDroplet.hlsl"
$psPath = Join-Path $dir "WaterDroplet.ps"

# 1. Compile HLSL ps_2_0 pixel shader using built-in Windows d3dcompiler_47.dll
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

[HlslCompiler]::Compile($hlslPath, $psPath, "ps_2_0")
Write-Output "Compiled shader: $psPath"

# 2. Compile WPF C# executable
$sources = @(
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
if (Test-Path $icoPath) { $argList += "/win32icon:$icoPath" }
if (Test-Path $manifestPath) { $argList += "/win32manifest:$manifestPath" }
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
New-Item -ItemType Directory -Force -Path $shareDir | Out-Null

$staleFiles = @("config.json", ".context_menu_initialized", ".startup_initialized", ".wallpaper_applied", ".last_added.txt")
foreach ($sf in $staleFiles) {
    $sfPath = Join-Path $shareDir $sf
    if (Test-Path $sfPath) { Remove-Item -Force $sfPath }
}
$staleItemsDir = Join-Path $shareDir "icons\items"
if (Test-Path $staleItemsDir) { Remove-Item -Recurse -Force $staleItemsDir }

Copy-Item -Force $outExe (Join-Path $shareDir "Dockly.exe")
Copy-Item -Force $psPath (Join-Path $shareDir "WaterDroplet.ps")
$srcLicense = Join-Path $dir "LICENSE"
if (Test-Path $srcLicense) {
    Copy-Item -Force $srcLicense (Join-Path $shareDir "LICENSE")
}
$srcIcons = Join-Path $dir "icons"
$dstIcons = Join-Path $shareDir "icons"
if (Test-Path $dstIcons) { Remove-Item -Recurse -Force $dstIcons }
if (Test-Path $srcIcons) {
    New-Item -ItemType Directory -Force -Path $dstIcons | Out-Null
    Get-ChildItem -Path $srcIcons -File | Copy-Item -Force -Destination $dstIcons
}
$srcThemes = Join-Path $dir "themes"
$dstThemes = Join-Path $shareDir "themes"
if (Test-Path $dstThemes) { Remove-Item -Recurse -Force $dstThemes }
if (Test-Path $srcThemes) {
    Copy-Item -Recurse -Force $srcThemes $shareDir
}

$readmeTxt = @'
Dockly v1.0.0-beta (Public Beta) - Liquid Glass Edge Dock for Windows 11
========================================================================

Thank you for trying the Dockly Public Beta!
If you run into any bugs or have feedback, please open an issue on GitHub:
https://github.com/abdalla-1000/Dockly/issues

Quick Start:
1. Extract this entire folder to a permanent location (for example, C:\Dockly\)
   before your first run so Windows startup and Explorer integration paths stay valid.
2. Double-click Dockly.exe to launch.
   - Windows SmartScreen note: Because this public beta binary is not code-signed,
     Windows Defender SmartScreen may show a warning on first launch. Click
     "More info" -> "Run anyway" (or build from source using:
     powershell -ExecutionPolicy Bypass -File .\build.ps1).
3. Move your cursor to the middle-right edge of your screen to reveal the dock.
4. Double-click or right-click the Dockly icon in the Windows System Tray to open
   the Control Center, toggle "Fast Startup with Windows", toggle Explorer
   right-click integration, or exit cleanly.

Features:
- Live folder sync: Drop folders or shortcuts into %USERPROFILE%\Dockly_Desktop
  and Dockly updates categories automatically.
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
'@
[System.IO.File]::WriteAllText((Join-Path $shareDir "README.txt"), $readmeTxt, [System.Text.UTF8Encoding]::new($false))

$uninstallPs1 = @'
$ErrorActionPreference = "SilentlyContinue"

Write-Output "Stopping Dockly..."
Get-Process -Name "Dockly","EdgeDock" -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

foreach ($taskName in @("Dockly_FastStart", "EdgeDock_FastStart")) {
    if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) {
        Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
        Write-Output "Removed Scheduled Task: $taskName"
    }
}

$runKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
if (Test-Path $runKey) {
    foreach ($valName in @("Dockly", "EdgeDock")) {
        if ($null -ne (Get-ItemProperty -Path $runKey -Name $valName -ErrorAction SilentlyContinue)) {
            Remove-ItemProperty -Path $runKey -Name $valName -ErrorAction SilentlyContinue
            Write-Output "Removed Run registry entry: $valName"
        }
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
        Remove-Item -LiteralPath $k -Recurse -Force -ErrorAction SilentlyContinue
        Write-Output "Removed context menu key: $k"
    }
}

Write-Output "Dockly stopped and Windows integration cleaned up."
'@
[System.IO.File]::WriteAllText((Join-Path $shareDir "uninstall.ps1"), $uninstallPs1, [System.Text.UTF8Encoding]::new($false))

Write-Output "Synced to: $shareDir"

$zipPath = Join-Path $dir "Dockly-Shareable.zip"
if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
Compress-Archive -Path (Join-Path $shareDir "*") -DestinationPath $zipPath -Force
Write-Output "Packaged: $zipPath"
