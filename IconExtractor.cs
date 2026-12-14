using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace EdgeDock
{
    public static class IconExtractor
    {
        private static readonly ConcurrentDictionary<string, BitmapSource> Cache =
            new ConcurrentDictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);
        private static readonly object ImageListLock = new object();

        public static void ClearCache()
        {
            Cache.Clear();
        }

        private const uint SHGFI_SYSICONINDEX = 0x000004000;
        private const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
        private const uint SHGFI_PIDL = 0x000000008;
        private const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;
        private const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;
        private const int SHIL_EXTRALARGE = 0x2; // 48x48
        private const int SHIL_JUMBO = 0x4;      // 256x256
        private const int ILD_TRANSPARENT = 0x00000001;

        private static readonly Guid IID_IImageList = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        [ComImport]
        [Guid("46EB5926-582E-4017-9FDF-E8998DAA0950")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IImageList
        {
            [PreserveSig] int Add(IntPtr hbmImage, IntPtr hbmMask, ref int pi);
            [PreserveSig] int ReplaceIcon(int i, IntPtr hicon, ref int pi);
            [PreserveSig] int SetOverlayImage(int iImage, int iOverlay);
            [PreserveSig] int Replace(int i, IntPtr hbmImage, IntPtr hbmMask);
            [PreserveSig] int AddMasked(IntPtr hbmImage, int crMask, ref int pi);
            [PreserveSig] int Draw(IntPtr pimldp);
            [PreserveSig] int Remove(int i);
            [PreserveSig] int GetIcon(int i, int flags, ref IntPtr picon);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfo(
            string pszPath,
            uint dwFileAttributes,
            ref SHFILEINFO psfi,
            uint cbFileInfo,
            uint uFlags);

        [DllImport("shell32.dll", EntryPoint = "#727")]
        private static extern int SHGetImageList(int iImageList, ref Guid riid, out IImageList ppv);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern uint ExtractIconEx(
            string lpszFile,
            int nIconIndex,
            IntPtr[] phiconLarge,
            IntPtr[] phiconSmall,
            uint nIcons);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHParseDisplayName(
            string pszName,
            IntPtr pbc,
            out IntPtr ppidl,
            uint sfgaoIn,
            out uint psfgaoOut);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfo(
            IntPtr pidl,
            uint dwFileAttributes,
            ref SHFILEINFO psfi,
            uint cbFileInfo,
            uint uFlags);

        public static bool IsWebUrl(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            return path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                   path.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsUncPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            string cleaned = path.Trim().Trim('"').Trim();
            if (cleaned.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                string rest = cleaned.Substring(5).Replace('/', '\\');
                if (rest.StartsWith(@"\\", StringComparison.Ordinal))
                {
                    if (rest.Length >= 5 && rest[2] == '\\' && char.IsLetter(rest[3]) && rest[4] == ':')
                    {
                        return false;
                    }
                    return true;
                }
            }
            string normalized = cleaned.Replace('/', '\\');
            return normalized.StartsWith(@"\\", StringComparison.Ordinal);
        }

        public static BitmapSource GetIcon(string path, string customIconPath)
        {
            if (IsUncPath(customIconPath)) customIconPath = null;
            if (IsUncPath(path)) return null;

            string lookupKey = (customIconPath ?? string.Empty).Trim() + "|" + (path ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(customIconPath) && string.IsNullOrWhiteSpace(path)) return null;

            BitmapSource cached;
            if (Cache.TryGetValue(lookupKey, out cached))
            {
                return cached;
            }

            BitmapSource result = null;

            if (!string.IsNullOrWhiteSpace(customIconPath) && File.Exists(customIconPath))
            {
                result = LoadFromImageOrIconFile(customIconPath, 0);
            }

            if (result == null)
            {
                if (string.IsNullOrWhiteSpace(path) || IsWebUrl(path))
                {
                    return null;
                }

                if (path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                {
                    result = TryExtractShellNamespaceIcon(path);
                }
                else
                {
                    string resolved = ResolveTargetPath(path);
                    if (string.IsNullOrWhiteSpace(resolved) || IsUncPath(resolved)) return null;

                    if (resolved.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(resolved))
                    {
                        bool blockedByUnc;
                        result = TryExtractShortcutIcon(resolved, out blockedByUnc);
                        if (blockedByUnc) return null;
                    }

                    if (result == null && Directory.Exists(resolved))
                    {
                        result = TryExtractFolderCustomIcon(resolved);
                        if (result == null)
                        {
                            string baseDir = Path.GetDirectoryName(typeof(IconExtractor).Assembly.Location);
                            if (string.IsNullOrEmpty(baseDir)) baseDir = AppDomain.CurrentDomain.BaseDirectory;
                            string folderIcon = Path.Combine(baseDir, "icons", "folder.png");
                            if (File.Exists(folderIcon))
                            {
                                result = LoadFromImageOrIconFile(folderIcon, 0);
                            }
                        }
                    }

                    if (result == null)
                    {
                        result = TryExtractShellIcon(resolved);
                    }

                    if (result == null && File.Exists(resolved))
                    {
                        result = TryExtractAssociated(resolved);
                    }
                }
            }

            if (result != null)
            {
                if (!result.IsFrozen) result.Freeze();
                if (Cache.Count >= 512 && !Cache.ContainsKey(lookupKey))
                {
                    Cache.Clear();
                }
                Cache[lookupKey] = result;
            }

            return result;
        }

        private static void ParseIconResourceSpec(string rawSpec, out string filePath, out int iconIndex)
        {
            filePath = null;
            iconIndex = 0;
            if (string.IsNullOrWhiteSpace(rawSpec)) return;

            string trimmed = rawSpec.Trim();
            int comma = trimmed.LastIndexOf(',');
            if (comma > 0)
            {
                int parsed;
                if (int.TryParse(trimmed.Substring(comma + 1).Trim(), out parsed))
                {
                    iconIndex = parsed;
                    filePath = trimmed.Substring(0, comma).Trim().Trim('"');
                    return;
                }
            }
            filePath = trimmed.Trim('"');
        }

        private static BitmapSource TryExtractShortcutIcon(string lnkPath, out bool blockedByUnc)
        {
            blockedByUnc = false;
            if (IsUncPath(lnkPath))
            {
                blockedByUnc = true;
                return null;
            }
            object shellObj = null;
            object shortcutObj = null;
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return null;
                shellObj = Activator.CreateInstance(shellType);
                dynamic shell = shellObj;
                shortcutObj = shell.CreateShortcut(lnkPath);
                dynamic shortcut = shortcutObj;
                string iconLoc = shortcut.IconLocation as string;
                string rawTarget = shortcut.TargetPath as string;
                string target = !string.IsNullOrWhiteSpace(rawTarget)
                    ? Environment.ExpandEnvironmentVariables(rawTarget.Trim().Trim('"'))
                    : null;

                string iconFile = null;
                int iconIndex = 0;

                if (!string.IsNullOrWhiteSpace(iconLoc))
                {
                    string parsedIconFile;
                    ParseIconResourceSpec(iconLoc, out parsedIconFile, out iconIndex);
                    if (!string.IsNullOrWhiteSpace(parsedIconFile))
                    {
                        iconFile = Environment.ExpandEnvironmentVariables(parsedIconFile);
                    }
                }

                if (!string.IsNullOrWhiteSpace(iconFile) && IsUncPath(iconFile))
                {
                    blockedByUnc = true;
                    return null;
                }
                if (!string.IsNullOrWhiteSpace(target) && IsUncPath(target))
                {
                    blockedByUnc = true;
                    return null;
                }

                if (!string.IsNullOrWhiteSpace(iconFile) && File.Exists(iconFile))
                {
                    BitmapSource img = LoadFromImageOrIconFile(iconFile, iconIndex);
                    if (img != null) return img;
                }

                // Extract target icon directly first so .lnk shortcuts have NO shortcut arrow overlay
                if (!string.IsNullOrWhiteSpace(target))
                {
                    if (Directory.Exists(target))
                    {
                        BitmapSource customFolder = TryExtractFolderCustomIcon(target);
                        if (customFolder != null) return customFolder;

                        string baseDir = Path.GetDirectoryName(typeof(IconExtractor).Assembly.Location);
                        if (string.IsNullOrEmpty(baseDir)) baseDir = AppDomain.CurrentDomain.BaseDirectory;
                        string folderIcon = Path.Combine(baseDir, "icons", "folder.png");
                        if (File.Exists(folderIcon))
                        {
                            BitmapSource fallbackFolder = LoadFromImageOrIconFile(folderIcon, 0);
                            if (fallbackFolder != null) return fallbackFolder;
                        }
                        BitmapSource targetFolderShell = TryExtractShellIcon(target);
                        if (targetFolderShell != null) return targetFolderShell;
                    }
                    else if (File.Exists(target))
                    {
                        BitmapSource targetShell = TryExtractShellIcon(target);
                        if (targetShell != null) return targetShell;
                    }
                }

                BitmapSource lnkShell = TryExtractShellIcon(lnkPath);
                if (lnkShell != null) return lnkShell;
            }
            catch
            {
                // Ignore COM errors and fall through
            }
            finally
            {
                if (shortcutObj != null && Marshal.IsComObject(shortcutObj))
                {
                    try { Marshal.FinalReleaseComObject(shortcutObj); } catch { }
                }
                if (shellObj != null && Marshal.IsComObject(shellObj))
                {
                    try { Marshal.FinalReleaseComObject(shellObj); } catch { }
                }
            }
            return null;
        }

        public static BitmapSource TryExtractFolderCustomIcon(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath) ||
                IsUncPath(folderPath) ||
                !Directory.Exists(folderPath)) return null;
            try
            {
                string iniPath = Path.Combine(folderPath, "desktop.ini");
                FileInfo iniInfo = new FileInfo(iniPath);
                if (!iniInfo.Exists || iniInfo.Length > 65536) return null;

                string[] lines = File.ReadAllLines(iniPath);
                string iconResource = null;
                string iconFile = null;
                int iconIndex = 0;

                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.StartsWith("IconResource=", StringComparison.OrdinalIgnoreCase))
                    {
                        iconResource = line.Substring("IconResource=".Length).Trim();
                    }
                    else if (line.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase))
                    {
                        iconFile = line.Substring("IconFile=".Length).Trim();
                    }
                    else if (line.StartsWith("IconIndex=", StringComparison.OrdinalIgnoreCase))
                    {
                        int parsedIdx;
                        if (int.TryParse(line.Substring("IconIndex=".Length).Trim(), out parsedIdx))
                        {
                            iconIndex = parsedIdx;
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(iconResource))
                {
                    int parsedIndex;
                    string parsedFile;
                    ParseIconResourceSpec(iconResource, out parsedFile, out parsedIndex);
                    iconFile = parsedFile;
                    iconIndex = parsedIndex;
                }

                if (string.IsNullOrWhiteSpace(iconFile)) return null;
                iconFile = Environment.ExpandEnvironmentVariables(iconFile.Trim().Trim('"'));
                if (IsUncPath(iconFile))
                {
                    return null;
                }
                if (!Path.IsPathRooted(iconFile))
                {
                    iconFile = Path.Combine(folderPath, iconFile);
                    if (IsUncPath(iconFile))
                    {
                        return null;
                    }
                }

                if (File.Exists(iconFile))
                {
                    return LoadFromImageOrIconFile(iconFile, iconIndex);
                }
            }
            catch
            {
            }
            return null;
        }

        public static void ApplyFolderCustomIcon(string folderPath, string sourceIconPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath) || string.IsNullOrWhiteSpace(sourceIconPath)) return;
            if (IsUncPath(folderPath) || IsUncPath(sourceIconPath)) return;
            if (!Directory.Exists(folderPath) || !File.Exists(sourceIconPath)) return;

            try
            {
                string icoDest = Path.Combine(folderPath, ".folder_icon.ico");
                string ext = Path.GetExtension(sourceIconPath).ToLowerInvariant();
                if (ext == ".ico")
                {
                    if (!string.Equals(Path.GetFullPath(sourceIconPath), Path.GetFullPath(icoDest), StringComparison.OrdinalIgnoreCase))
                    {
                        if (File.Exists(icoDest)) File.SetAttributes(icoDest, FileAttributes.Normal);
                        File.Copy(sourceIconPath, icoDest, true);
                    }
                }
                else
                {
                    using (Bitmap src = new Bitmap(sourceIconPath))
                    using (Bitmap resized = new Bitmap(256, 256, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                    using (Graphics g = Graphics.FromImage(resized))
                    {
                        g.Clear(Color.Transparent);
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                        g.DrawImage(src, 0, 0, 256, 256);

                        byte[] pngBytes;
                        using (MemoryStream ms = new MemoryStream())
                        {
                            resized.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                            pngBytes = ms.ToArray();
                        }

                        if (File.Exists(icoDest)) File.SetAttributes(icoDest, FileAttributes.Normal);
                        using (FileStream fs = new FileStream(icoDest, FileMode.Create, FileAccess.Write))
                        using (BinaryWriter bw = new BinaryWriter(fs))
                        {
                            bw.Write((ushort)0);
                            bw.Write((ushort)1);
                            bw.Write((ushort)1);
                            bw.Write((byte)0);
                            bw.Write((byte)0);
                            bw.Write((byte)0);
                            bw.Write((byte)0);
                            bw.Write((ushort)1);
                            bw.Write((ushort)32);
                            bw.Write((uint)pngBytes.Length);
                            bw.Write((uint)22);
                            bw.Write(pngBytes);
                        }
                    }
                }

                File.SetAttributes(icoDest, FileAttributes.Hidden | FileAttributes.System);

                string iniPath = Path.Combine(folderPath, "desktop.ini");
                if (File.Exists(iniPath)) File.SetAttributes(iniPath, FileAttributes.Normal);
                File.WriteAllText(iniPath,
                    "[.ShellClassInfo]\r\nIconResource=.folder_icon.ico,0\r\n",
                    System.Text.Encoding.Unicode);
                File.SetAttributes(iniPath, FileAttributes.Hidden | FileAttributes.System);

                DirectoryInfo di = new DirectoryInfo(folderPath);
                di.Attributes |= FileAttributes.ReadOnly;
            }
            catch
            {
            }
        }

        private static BitmapSource LoadFromImageOrIconFile(string filePath, int iconIndex)
        {
            try
            {
                string ext = Path.GetExtension(filePath).ToLowerInvariant();
                if (ext == ".ico" || ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp")
                {
                    using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        BitmapDecoder decoder = BitmapDecoder.Create(
                            fs,
                            BitmapCreateOptions.PreservePixelFormat,
                            BitmapCacheOption.OnLoad);

                        if (decoder.Frames != null && decoder.Frames.Count > 0)
                        {
                            BitmapFrame best = decoder.Frames[0];
                            foreach (BitmapFrame f in decoder.Frames)
                            {
                                if (f.PixelWidth >= best.PixelWidth && f.PixelWidth <= 256)
                                {
                                    best = f;
                                }
                            }
                            BitmapSource frozen = best;
                            if (!frozen.IsFrozen) frozen.Freeze();
                            return frozen;
                        }
                    }
                }
                else
                {
                    IntPtr[] large = new IntPtr[1];
                    uint count = ExtractIconEx(filePath, iconIndex, large, null, 1);
                    if (count > 0 && large[0] != IntPtr.Zero)
                    {
                        try
                        {
                            BitmapSource src = Imaging.CreateBitmapSourceFromHIcon(
                                large[0],
                                Int32Rect.Empty,
                                BitmapSizeOptions.FromEmptyOptions());
                            src.Freeze();
                            return src;
                        }
                        finally
                        {
                            DestroyIcon(large[0]);
                        }
                    }
                }
            }
            catch
            {
                // Fall back to shell extraction
            }
            return null;
        }

        private static string ResolveTargetPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return path;
            string trimmed = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
            if (IsUncPath(trimmed)) return string.Empty;

            if (trimmed.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
            {
                string sysSettings = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                    @"ImmersiveControlPanel\SystemSettings.exe");
                if (File.Exists(sysSettings)) return sysSettings;
            }

            if (File.Exists(trimmed) || Directory.Exists(trimmed)) return trimmed;

            if (trimmed.IndexOf('\\') < 0 && trimmed.IndexOf('/') < 0)
            {
                string[] searchDirs = new string[]
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.System),
                    Environment.GetFolderPath(Environment.SpecialFolder.Windows)
                };
                foreach (string d in searchDirs)
                {
                    if (string.IsNullOrEmpty(d)) continue;
                    string candidate = Path.Combine(d, trimmed);
                    if (File.Exists(candidate)) return candidate;
                }
                string pathEnv = Environment.GetEnvironmentVariable("PATH");
                if (!string.IsNullOrEmpty(pathEnv))
                {
                    string[] dirs = pathEnv.Split(';');
                    foreach (string d in dirs)
                    {
                        if (string.IsNullOrWhiteSpace(d)) continue;
                        string trimmedDir = Environment.ExpandEnvironmentVariables(d.Trim().Trim('"'));
                        if (IsUncPath(trimmedDir)) continue;
                        try
                        {
                            string candidate = Path.Combine(trimmedDir, trimmed);
                            if (IsUncPath(candidate)) continue;
                            if (File.Exists(candidate)) return candidate;
                        }
                        catch { }
                    }
                }
            }
            return trimmed;
        }

        private static BitmapSource TryExtractShellNamespaceIcon(string shellPath)
        {
            IntPtr pidl = IntPtr.Zero;
            try
            {
                uint sfgao;
                int hr = SHParseDisplayName(shellPath, IntPtr.Zero, out pidl, 0, out sfgao);
                if (hr != 0 || pidl == IntPtr.Zero) return null;

                SHFILEINFO shfi = new SHFILEINFO();
                IntPtr res = SHGetFileInfo(pidl, 0, ref shfi, (uint)Marshal.SizeOf(typeof(SHFILEINFO)), SHGFI_PIDL | SHGFI_SYSICONINDEX);
                if (res == IntPtr.Zero) return null;

                return ExtractFromImageListIndex(shfi.iIcon);
            }
            catch
            {
                return null;
            }
            finally
            {
                if (pidl != IntPtr.Zero) Marshal.FreeCoTaskMem(pidl);
            }
        }

        private static BitmapSource ExtractFromImageListIndex(int iIcon)
        {
            int[] sizes = new int[] { SHIL_EXTRALARGE, SHIL_JUMBO };
            foreach (int sizeFlag in sizes)
            {
                IntPtr hIcon = IntPtr.Zero;
                int hrIcon = -1;
                lock (ImageListLock)
                {
                    IImageList imgList;
                    Guid iid = IID_IImageList;
                    int hr = SHGetImageList(sizeFlag, ref iid, out imgList);
                    if (hr == 0 && imgList != null)
                    {
                        hrIcon = imgList.GetIcon(iIcon, ILD_TRANSPARENT, ref hIcon);
                    }
                }
                if (hrIcon == 0 && hIcon != IntPtr.Zero)
                {
                    try
                    {
                        BitmapSource src = Imaging.CreateBitmapSourceFromHIcon(
                            hIcon,
                            Int32Rect.Empty,
                            BitmapSizeOptions.FromEmptyOptions());
                        src.Freeze();
                        return src;
                    }
                    finally
                    {
                        DestroyIcon(hIcon);
                    }
                }
            }
            return null;
        }

        private static BitmapSource TryExtractShellIcon(string path)
        {
            try
            {
                bool isDir = Directory.Exists(path);
                bool exists = isDir || File.Exists(path);

                SHFILEINFO shfi = new SHFILEINFO();
                uint flags = SHGFI_SYSICONINDEX;
                uint attrs = isDir ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL;
                if (!exists)
                {
                    flags |= SHGFI_USEFILEATTRIBUTES;
                }

                IntPtr res = SHGetFileInfo(path, attrs, ref shfi, (uint)Marshal.SizeOf(typeof(SHFILEINFO)), flags);
                if (res == IntPtr.Zero) return null;

                return ExtractFromImageListIndex(shfi.iIcon);
            }
            catch
            {
                // Ignore shell errors
            }
            return null;
        }

        private static BitmapSource TryExtractAssociated(string path)
        {
            try
            {
                using (Icon icon = Icon.ExtractAssociatedIcon(path))
                {
                    if (icon == null) return null;
                    BitmapSource src = Imaging.CreateBitmapSourceFromHIcon(
                        icon.Handle,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    return src;
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
