$ErrorActionPreference = "Stop"
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$fw = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$csc = Join-Path $fw "csc.exe"
$wpf = Join-Path $fw "WPF"
$outExe = Join-Path $dir "Dockly.exe"
$hlslPath = Join-Path $dir "WaterDroplet.hlsl"
$psPath = Join-Path $dir "WaterDroplet.ps"

# 1. Compile HLSL ps_3_0 pixel shader using built-in Windows d3dcompiler_47.dll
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
$argList = @(
    "/nologo",
    "/target:winexe",
    "/platform:x64",
    "/utf8output",
    "/optimize+",
    "/out:$outExe"
)
if (Test-Path $icoPath) { $argList += "/win32icon:$icoPath" }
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
if (Test-Path $shareDir) {
    Copy-Item -Force $outExe (Join-Path $shareDir "Dockly.exe")
    Copy-Item -Force $psPath (Join-Path $shareDir "WaterDroplet.ps")
    $srcIcons = Join-Path $dir "icons"
    $dstIcons = Join-Path $shareDir "icons"
    if (Test-Path $srcIcons) {
        New-Item -ItemType Directory -Force -Path $dstIcons | Out-Null
        Copy-Item -Force (Join-Path $srcIcons "*") $dstIcons
    }
    $srcThemes = Join-Path $dir "themes"
    $dstThemes = Join-Path $shareDir "themes"
    if (Test-Path $srcThemes) {
        Copy-Item -Recurse -Force $srcThemes $shareDir
    }
    Write-Output "Synced to: $shareDir"
}
