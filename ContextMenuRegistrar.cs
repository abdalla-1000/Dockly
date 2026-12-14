using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace EdgeDock
{
    public static class ContextMenuRegistrar
    {
        public const string SubMenuKeyName = "EdgeDockAddMenu";
        public const string ShellVerbKeyName = "EdgeDockAdd";
        public const string SendSubMenuKeyName = "EdgeDockSendMenu";
        public const string SendShellVerbKeyName = "EdgeDockSend";
        private const string TransferMutexName = @"Local\Dockly_Transfer_Mutex_v1";

        private static readonly string[] TargetClasses = new string[]
        {
            "*",
            "Directory",
            "lnkfile"
        };

        public static bool IsEnabled()
        {
            try
            {
                string[] verbs = new string[] { ShellVerbKeyName, SendShellVerbKeyName };
                for (int v = 0; v < verbs.Length; v++)
                {
                    for (int i = 0; i < TargetClasses.Length; i++)
                    {
                        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
                            @"Software\Classes\" + TargetClasses[i] + @"\shell\" + verbs[v], false))
                        {
                            if (key == null) return false;
                        }
                    }
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string _lastSyncSignature;

        public static void Sync(DockConfig config, string exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath)) return;

            DockConfig effectiveConfig = config != null ? config : ConfigStore.LoadOrCreate();
            string sig = BuildSyncSignature(effectiveConfig, exePath);
            if (IsEnabled() && string.Equals(sig, _lastSyncSignature, StringComparison.Ordinal))
            {
                return;
            }

            string icoPath = EnsureContextIcon(exePath);

            SyncVerbTree(effectiveConfig, exePath, icoPath, SendShellVerbKeyName, SendSubMenuKeyName, "Send to Dockly", "--move-to-category");
            SyncVerbTree(effectiveConfig, exePath, icoPath, ShellVerbKeyName, SubMenuKeyName, "Make a shortcut in Dockly", "--shortcut-to-category");
            _lastSyncSignature = sig;
        }

        private static string BuildSyncSignature(DockConfig config, string exePath)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(exePath ?? string.Empty);
            if (config != null && config.Categories != null)
            {
                for (int i = 0; i < config.Categories.Count; i++)
                {
                    DockCategory cat = config.Categories[i];
                    if (cat == null || !string.IsNullOrWhiteSpace(cat.DirectActionPath)) continue;
                    sb.Append('|').Append(cat.Id ?? string.Empty).Append(':').Append(cat.Name ?? string.Empty);
                }
            }
            return sb.ToString();
        }

        private static void SyncVerbTree(
            DockConfig effectiveConfig,
            string exePath,
            string icoPath,
            string verbKeyName,
            string subMenuKeyName,
            string menuTitle,
            string commandFlag)
        {
            for (int i = 0; i < TargetClasses.Length; i++)
            {
                string target = TargetClasses[i];
                string verbPath = @"Software\Classes\" + target + @"\shell\" + verbKeyName;
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(verbPath))
                {
                    if (key != null)
                    {
                        key.SetValue("MUIVerb", menuTitle, RegistryValueKind.String);
                        key.SetValue("Icon", icoPath, RegistryValueKind.String);
                        key.SetValue("ExtendedSubCommandsKey", subMenuKeyName, RegistryValueKind.String);
                    }
                }
            }

            string subMenuRoot = @"Software\Classes\" + subMenuKeyName;
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(subMenuRoot, false);
            }
            catch
            {
            }

            using (RegistryKey shellKey = Registry.CurrentUser.CreateSubKey(subMenuRoot + @"\shell"))
            {
                if (shellKey == null || effectiveConfig == null || effectiveConfig.Categories == null) return;

                int order = 0;
                for (int i = 0; i < effectiveConfig.Categories.Count; i++)
                {
                    DockCategory cat = effectiveConfig.Categories[i];
                    if (cat == null) continue;
                    if (!string.IsNullOrWhiteSpace(cat.DirectActionPath)) continue;

                    string catId = string.IsNullOrWhiteSpace(cat.Id) ? ("cat" + i) : cat.Id;
                    string safeId = GetCategoryToken(catId);
                    string subKeyName = order.ToString("D2") + "_" + safeId;
                    order++;

                    using (RegistryKey catKey = shellKey.CreateSubKey(subKeyName))
                    {
                        if (catKey == null) continue;
                        string displayName = string.IsNullOrWhiteSpace(cat.Name) ? catId : cat.Name;
                        catKey.SetValue("MUIVerb", displayName, RegistryValueKind.String);
                        catKey.SetValue("Icon", icoPath, RegistryValueKind.String);

                        using (RegistryKey cmdKey = catKey.CreateSubKey("command"))
                        {
                            if (cmdKey != null)
                            {
                                string cleanExePath = (exePath ?? string.Empty).Replace("\"", string.Empty);
                                string command = "\"" + cleanExePath + "\" " + commandFlag + " \"" + safeId + "\" \"%1\"";
                                cmdKey.SetValue(string.Empty, command, RegistryValueKind.String);
                            }
                        }
                    }
                }
            }
        }

        public static void Remove()
        {
            string[] verbs = new string[] { ShellVerbKeyName, SendShellVerbKeyName };
            for (int v = 0; v < verbs.Length; v++)
            {
                for (int i = 0; i < TargetClasses.Length; i++)
                {
                    string verbPath = @"Software\Classes\" + TargetClasses[i] + @"\shell\" + verbs[v];
                    try
                    {
                        Registry.CurrentUser.DeleteSubKeyTree(verbPath, false);
                    }
                    catch
                    {
                    }
                }
            }

            string[] subMenus = new string[] { SubMenuKeyName, SendSubMenuKeyName };
            for (int s = 0; s < subMenus.Length; s++)
            {
                try
                {
                    Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\" + subMenus[s], false);
                }
                catch
                {
                }
            }
            _lastSyncSignature = null;
        }

        public static bool HandleMoveToCategoryCommand(
            string categoryId,
            string targetPath,
            string reloadEventName,
            out string addedName,
            out string categoryName)
        {
            return HandleTransferToCategoryCommand(categoryId, targetPath, reloadEventName, true, out addedName, out categoryName);
        }

        public static bool HandleShortcutToCategoryCommand(
            string categoryId,
            string targetPath,
            string reloadEventName,
            out string addedName,
            out string categoryName)
        {
            return HandleTransferToCategoryCommand(categoryId, targetPath, reloadEventName, false, out addedName, out categoryName);
        }

        public static bool HandleAddToCategoryCommand(
            string categoryId,
            string targetPath,
            string reloadEventName,
            out string addedName,
            out string categoryName)
        {
            return HandleTransferToCategoryCommand(categoryId, targetPath, reloadEventName, false, out addedName, out categoryName);
        }

        private static bool HandleTransferToCategoryCommand(
            string categoryId,
            string targetPath,
            string reloadEventName,
            bool moveOriginal,
            out string addedName,
            out string categoryName)
        {
            addedName = string.Empty;
            categoryName = string.Empty;

            if (string.IsNullOrWhiteSpace(categoryId) || string.IsNullOrWhiteSpace(targetPath))
            {
                return false;
            }

            string normalizedPath = targetPath.Trim().Trim('"').Trim();
            if (string.IsNullOrEmpty(normalizedPath))
            {
                return false;
            }
            if (normalizedPath.Length == 2 && char.IsLetter(normalizedPath[0]) && normalizedPath[1] == ':')
            {
                normalizedPath += "\\";
            }

            DockConfig config = ConfigStore.LoadOrCreate();
            if (config == null || config.Categories == null)
            {
                return false;
            }

            DockCategory matched = null;
            for (int i = 0; i < config.Categories.Count; i++)
            {
                DockCategory cat = config.Categories[i];
                if (cat != null &&
                    (string.Equals(cat.Id, categoryId, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(GetCategoryToken(cat.Id), categoryId, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(SanitizeKeyName(cat.Id), categoryId, StringComparison.OrdinalIgnoreCase)))
                {
                    matched = cat;
                    break;
                }
            }

            if (matched == null || !string.IsNullOrWhiteSpace(matched.DirectActionPath))
            {
                return false;
            }

            categoryName = string.IsNullOrWhiteSpace(matched.Name) ? matched.Id : matched.Name;
            string destFolder = ConfigStore.GetCategoryFolder(matched);
            bool isDir = Directory.Exists(normalizedPath);
            bool isFile = !isDir && File.Exists(normalizedPath);
            if (!isDir && !isFile)
            {
                return false;
            }

            addedName = ConfigStore.CleanDisplayName(normalizedPath);
            if (string.IsNullOrEmpty(addedName))
            {
                addedName = normalizedPath;
            }

            bool lockAcquired = false;
            using (Mutex transferMutex = new Mutex(false, TransferMutexName))
            {
                try
                {
                    try { lockAcquired = transferMutex.WaitOne(5000); }
                    catch (AbandonedMutexException) { lockAcquired = true; }
                    if (!lockAcquired) return false;

                    if (moveOriginal)
                    {
                        string itemName = isDir
                            ? new DirectoryInfo(normalizedPath).Name
                            : Path.GetFileName(normalizedPath);
                        string destPath = GetUniqueDestinationPath(destFolder, itemName, isDir);

                        if (!string.Equals(
                            Path.GetFullPath(normalizedPath).TrimEnd('\\'),
                            Path.GetFullPath(destPath).TrimEnd('\\'),
                            StringComparison.OrdinalIgnoreCase))
                        {
                            if (isDir)
                            {
                                MoveDirectorySafe(normalizedPath, destPath);
                            }
                            else
                            {
                                MoveFileSafe(normalizedPath, destPath);
                            }
                        }
                    }
                    else
                    {
                        if (isFile && normalizedPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                        {
                            string destLnk = GetUniqueDestinationPath(destFolder, Path.GetFileName(normalizedPath), false);
                            File.Copy(normalizedPath, destLnk, false);
                        }
                        else
                        {
                            string linkFileName = ConfigStore.SanitizeFolderName(addedName) + ".lnk";
                            string destLnk = GetUniqueDestinationPath(destFolder, linkFileName, false);
                            CreateWindowsShortcut(normalizedPath, destLnk);
                        }
                    }

                    try
                    {
                        string configDir = ConfigStore.GetStateDirectory();
                        if (!string.IsNullOrEmpty(configDir))
                        {
                            string markerPath = Path.Combine(configDir, ".last_added.txt");
                            File.WriteAllText(markerPath, addedName + "|" + categoryName, new UTF8Encoding(false));
                        }
                    }
                    catch
                    {
                    }
                }
                catch
                {
                    return false;
                }
                finally
                {
                    if (lockAcquired)
                    {
                        try { transferMutex.ReleaseMutex(); } catch { }
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(reloadEventName))
            {
                try
                {
                    using (EventWaitHandle evt = EventWaitHandle.OpenExisting(reloadEventName))
                    {
                        evt.Set();
                    }
                }
                catch (WaitHandleCannotBeOpenedException)
                {
                }
                catch
                {
                }
            }

            return true;
        }

        private static string GetUniqueDestinationPath(string folder, string fileName, bool isDir)
        {
            string candidate = Path.Combine(folder, fileName);
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
            {
                return candidate;
            }

            string baseName = isDir ? fileName : Path.GetFileNameWithoutExtension(fileName);
            string ext = isDir ? string.Empty : Path.GetExtension(fileName);
            int n = 2;
            while (true)
            {
                string next = Path.Combine(folder, baseName + " (" + n + ")" + ext);
                if (!File.Exists(next) && !Directory.Exists(next))
                {
                    return next;
                }
                n++;
            }
        }

        private static void MoveFileSafe(string src, string dest)
        {
            string srcRoot = Path.GetPathRoot(Path.GetFullPath(src));
            string dstRoot = Path.GetPathRoot(Path.GetFullPath(dest));
            if (string.Equals(srcRoot, dstRoot, StringComparison.OrdinalIgnoreCase))
            {
                File.Move(src, dest);
            }
            else
            {
                File.Copy(src, dest, false);
                try
                {
                    File.Delete(src);
                }
                catch
                {
                    try { if (File.Exists(dest)) File.Delete(dest); } catch { }
                    throw;
                }
            }
        }

        private static void MoveDirectorySafe(string src, string dest)
        {
            string fullSrc = Path.GetFullPath(src).TrimEnd('\\', '/');
            string fullDest = Path.GetFullPath(dest).TrimEnd('\\', '/');
            string srcRoot = Path.GetPathRoot(fullSrc);
            string dstRoot = Path.GetPathRoot(fullDest);

            if (!string.IsNullOrEmpty(srcRoot) &&
                string.Equals(fullSrc, srcRoot.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Cannot move a drive root.");
            }
            if (fullDest.StartsWith(fullSrc + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Cannot move a directory into itself.");
            }

            if (string.Equals(srcRoot, dstRoot, StringComparison.OrdinalIgnoreCase))
            {
                Directory.Move(src, dest);
            }
            else
            {
                try
                {
                    CopyDirectoryRecursive(src, dest);
                }
                catch
                {
                    try { if (Directory.Exists(dest)) Directory.Delete(dest, true); } catch { }
                    throw;
                }
                ClearReadOnlyAttributes(src);
                Directory.Delete(src, true);
            }
        }

        private static void ClearReadOnlyAttributes(string dirPath)
        {
            try
            {
                foreach (string file in Directory.GetFiles(dirPath))
                {
                    try
                    {
                        FileAttributes attrs = File.GetAttributes(file);
                        if ((attrs & FileAttributes.ReadOnly) != 0)
                        {
                            File.SetAttributes(file, attrs & ~FileAttributes.ReadOnly);
                        }
                    }
                    catch { }
                }
                foreach (string sub in Directory.GetDirectories(dirPath))
                {
                    ClearReadOnlyAttributes(sub);
                }
                try
                {
                    FileAttributes dirAttrs = File.GetAttributes(dirPath);
                    if ((dirAttrs & FileAttributes.ReadOnly) != 0)
                    {
                        File.SetAttributes(dirPath, dirAttrs & ~FileAttributes.ReadOnly);
                    }
                }
                catch { }
            }
            catch { }
        }

        private static void CopyDirectoryRecursive(string srcDir, string destDir)
        {
            Directory.CreateDirectory(destDir);
            foreach (string file in Directory.GetFiles(srcDir))
            {
                FileAttributes attrs = File.GetAttributes(file);
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                {
                    throw new IOException("Cannot safely move reparse point file across volumes: " + file);
                }
                File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), false);
            }
            foreach (string sub in Directory.GetDirectories(srcDir))
            {
                FileAttributes attrs = File.GetAttributes(sub);
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                {
                    throw new IOException("Cannot safely move reparse point folder across volumes: " + sub);
                }
                CopyDirectoryRecursive(sub, Path.Combine(destDir, Path.GetFileName(sub)));
            }
        }

        private static void CreateWindowsShortcut(string targetPath, string lnkPath)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null)
            {
                throw new InvalidOperationException("WScript.Shell not available.");
            }
            object shellObj = null;
            object shortcutObj = null;
            try
            {
                shellObj = Activator.CreateInstance(shellType);
                dynamic shell = shellObj;
                shortcutObj = shell.CreateShortcut(lnkPath);
                dynamic shortcut = shortcutObj;
                shortcut.TargetPath = targetPath;
                if (File.Exists(targetPath))
                {
                    string parent = Path.GetDirectoryName(targetPath);
                    if (!string.IsNullOrEmpty(parent))
                    {
                        shortcut.WorkingDirectory = parent;
                    }
                }
                else if (Directory.Exists(targetPath))
                {
                    shortcut.WorkingDirectory = targetPath;
                }
                shortcut.Save();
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
        }

        private static string EnsureContextIcon(string exePath)
        {
            string appDir = Path.GetDirectoryName(exePath);
            if (string.IsNullOrEmpty(appDir))
            {
                appDir = AppDomain.CurrentDomain.BaseDirectory;
            }

            string iconsDir = Path.Combine(appDir, "icons");
            try
            {
                Directory.CreateDirectory(iconsDir);
                string probe = Path.Combine(iconsDir, ".ico_probe_" + Guid.NewGuid().ToString("N") + ".tmp");
                File.WriteAllText(probe, "1");
                File.Delete(probe);
            }
            catch
            {
                iconsDir = Path.Combine(ConfigStore.GetStateDirectory(), "icons");
                try { Directory.CreateDirectory(iconsDir); } catch { }
            }

            string icoPath = Path.Combine(iconsDir, "context_dock.ico");
            if (File.Exists(icoPath))
            {
                try
                {
                    FileInfo info = new FileInfo(icoPath);
                    if (info.Length > 22) return icoPath;
                }
                catch
                {
                }
            }

            try
            {
                using (Bitmap bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Transparent);

                    using (GraphicsPath bgPath = CreateRoundedRect(2, 2, 28, 28, 7))
                    using (SolidBrush bgBrush = new SolidBrush(Color.FromArgb(255, 23, 26, 33)))
                    using (Pen borderPen = new Pen(Color.FromArgb(255, 59, 130, 246), 2f))
                    {
                        g.FillPath(bgBrush, bgPath);
                        g.DrawPath(borderPen, bgPath);
                    }

                    using (GraphicsPath dockBar = CreateRoundedRect(20, 7, 5, 18, 2.5f))
                    using (SolidBrush accentBrush = new SolidBrush(Color.FromArgb(255, 59, 130, 246)))
                    {
                        g.FillPath(accentBrush, dockBar);
                    }

                    using (SolidBrush dotBrush = new SolidBrush(Color.FromArgb(230, 230, 232, 238)))
                    {
                        g.FillEllipse(dotBrush, 8, 9, 5, 5);
                        g.FillEllipse(dotBrush, 8, 18, 5, 5);
                    }

                    byte[] pngBytes;
                    using (MemoryStream pngStream = new MemoryStream())
                    {
                        bmp.Save(pngStream, ImageFormat.Png);
                        pngBytes = pngStream.ToArray();
                    }

                    string tmpIco = icoPath + ".tmp." + Guid.NewGuid().ToString("N");
                    try
                    {
                        using (FileStream fs = new FileStream(tmpIco, FileMode.Create, FileAccess.Write, FileShare.None))
                        using (BinaryWriter bw = new BinaryWriter(fs))
                        {
                            // ICONDIR (6 bytes)
                            bw.Write((ushort)0); // Reserved
                            bw.Write((ushort)1); // Type: ICO
                            bw.Write((ushort)1); // Image count

                            // ICONDIRENTRY (16 bytes)
                            bw.Write((byte)32);              // Width
                            bw.Write((byte)32);              // Height
                            bw.Write((byte)0);               // Color count
                            bw.Write((byte)0);               // Reserved
                            bw.Write((ushort)1);             // Planes
                            bw.Write((ushort)32);            // Bit count
                            bw.Write((uint)pngBytes.Length); // Payload size
                            bw.Write((uint)22);              // Offset (6 + 16)

                            // PNG payload
                            bw.Write(pngBytes);
                        }
                        if (File.Exists(icoPath)) File.Replace(tmpIco, icoPath, null, true);
                        else File.Move(tmpIco, icoPath);
                    }
                    finally
                    {
                        try { if (File.Exists(tmpIco)) File.Delete(tmpIco); } catch { }
                    }
                }
            }
            catch
            {
            }

            return icoPath;
        }

        private static GraphicsPath CreateRoundedRect(float x, float y, float width, float height, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2f;
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + width - d, y, d, d, 270, 90);
            path.AddArc(x + width - d, y + height - d, d, d, 0, 90);
            path.AddArc(x, y + height - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static string GetCategoryToken(string rawId)
        {
            string input = rawId ?? string.Empty;
            string prefix = SanitizeKeyName(input);
            if (prefix.Length > 24) prefix = prefix.Substring(0, 24);

            string hashHex = "00000000";
            try
            {
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(input));
                    StringBuilder hb = new StringBuilder(8);
                    for (int i = 0; i < 4 && i < hash.Length; i++)
                    {
                        hb.Append(hash[i].ToString("x2"));
                    }
                    hashHex = hb.ToString();
                }
            }
            catch
            {
            }
            return prefix + "_" + hashHex;
        }

        private static string SanitizeKeyName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "cat";
            StringBuilder sb = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char ch = raw[i];
                if ((ch >= 'a' && ch <= 'z') ||
                    (ch >= 'A' && ch <= 'Z') ||
                    (ch >= '0' && ch <= '9') ||
                    ch == '-' || ch == '_')
                {
                    sb.Append(ch);
                }
                else
                {
                    sb.Append('_');
                }
            }
            return sb.Length > 0 ? sb.ToString() : "cat";
        }
    }
}
