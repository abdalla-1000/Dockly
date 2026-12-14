using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace EdgeDock
{
    public static class LaunchGuard
    {
        public static bool TryValidateLaunchTarget(string rawPath, out string normalizedTarget, out string workingDirectory)
        {
            normalizedTarget = null;
            workingDirectory = null;

            if (string.IsNullOrWhiteSpace(rawPath)) return false;
            string trimmed = rawPath.Trim().Trim('"').Trim();
            if (string.IsNullOrWhiteSpace(trimmed)) return false;
            for (int i = 0; i < trimmed.Length; i++)
            {
                if (char.IsControl(trimmed[i])) return false;
            }

            if (trimmed.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return false;
            if (IconExtractor.IsUncPath(trimmed)) return false;

            if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                Uri parsed;
                if (Uri.TryCreate(trimmed, UriKind.Absolute, out parsed) &&
                    (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps) &&
                    !string.IsNullOrWhiteSpace(parsed.Host))
                {
                    normalizedTarget = parsed.AbsoluteUri;
                    return true;
                }
                return false;
            }

            if (trimmed.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
            {
                if (trimmed.IndexOfAny(new char[] { ' ', '\t', '\r', '\n', '"' }) >= 0) return false;
                normalizedTarget = trimmed;
                return true;
            }

            if (trimmed.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            {
                string knownFolder = trimmed.Substring("shell:".Length);
                if (string.IsNullOrEmpty(knownFolder)) return false;
                for (int i = 0; i < knownFolder.Length; i++)
                {
                    char c = knownFolder[i];
                    if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                          (c >= '0' && c <= '9') || c == '_' || c == '-'))
                    {
                        return false;
                    }
                }
                normalizedTarget = "shell:" + knownFolder;
                return true;
            }

            try
            {
                if (!Path.IsPathRooted(trimmed)) return false;
                if (trimmed.Length > 2 && trimmed.IndexOf(':', 2) >= 0) return false;

                string full = Path.GetFullPath(trimmed);
                if (IconExtractor.IsUncPath(full)) return false;

                if (File.Exists(full))
                {
                    normalizedTarget = full;
                    string parent = Path.GetDirectoryName(full);
                    if (!string.IsNullOrEmpty(parent)) workingDirectory = parent;
                    return true;
                }
                if (Directory.Exists(full))
                {
                    normalizedTarget = full;
                    workingDirectory = full;
                    return true;
                }
            }
            catch
            {
                return false;
            }

            return false;
        }

        public static bool TryLaunch(string rawPath, out string errorMessage)
        {
            errorMessage = null;
            string normalized;
            string workDir;
            if (!TryValidateLaunchTarget(rawPath, out normalized, out workDir))
            {
                errorMessage = "Blocked unsafe or missing launch target.";
                return false;
            }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(normalized)
                {
                    UseShellExecute = true
                };
                if (!string.IsNullOrEmpty(workDir))
                {
                    psi.WorkingDirectory = workDir;
                }
                using (Process p = Process.Start(psi)) { }
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }
    }
    public class DockConfig
    {
        public string DockTheme { get; set; }
        public List<DockCategory> Categories { get; set; }

        public DockConfig()
        {
            DockTheme = "liquid-glass";
            Categories = new List<DockCategory>();
        }
    }

    public class DockCategory
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Glyph { get; set; }
        public string AccentHex { get; set; }
        public string CustomIconPath { get; set; }
        public string FolderPath { get; set; }
        public string DirectActionPath { get; set; }
        public List<DockItem> Items { get; set; }

        public DockCategory()
        {
            Items = new List<DockItem>();
        }
    }

    public class DockItem
    {
        public string Name { get; set; }
        public string Path { get; set; }
        public string CustomIconPath { get; set; }
    }

    public static class ConfigStore
    {
        private const string ConfigMutexName = @"Local\Dockly_ConfigStore_Mutex_v1";
        private static readonly object StateDirLock = new object();
        private static string _cachedStateDir;

        private static readonly string[] ReservedDeviceNames = new string[]
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        private static JavaScriptSerializer CreateSerializer()
        {
            return new JavaScriptSerializer
            {
                MaxJsonLength = 4 * 1024 * 1024
            };
        }

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath(ref Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

        public static string GetDockRootFolder()
        {
            string root = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Dockly_Desktop");
            try { Directory.CreateDirectory(root); } catch { }
            return root;
        }

        public static string SanitizeFolderName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "General";
            char[] invalid = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder(name.Length);
            foreach (char ch in name.Trim())
            {
                bool bad = false;
                for (int i = 0; i < invalid.Length; i++)
                {
                    if (ch == invalid[i]) { bad = true; break; }
                }
                sb.Append(bad ? '_' : ch);
            }
            string cleaned = sb.ToString().Trim().TrimEnd('.').Trim();
            if (string.IsNullOrWhiteSpace(cleaned)) return "General";

            int dot = cleaned.IndexOf('.');
            string basePart = dot >= 0 ? cleaned.Substring(0, dot).TrimEnd() : cleaned;
            for (int i = 0; i < ReservedDeviceNames.Length; i++)
            {
                if (string.Equals(basePart, ReservedDeviceNames[i], StringComparison.OrdinalIgnoreCase))
                {
                    cleaned = "_" + cleaned;
                    break;
                }
            }
            return cleaned;
        }

        public static string GetCategoryFolder(DockCategory cat)
        {
            if (cat == null) return GetDockRootFolder();
            if (!string.IsNullOrWhiteSpace(cat.FolderPath))
            {
                try { Directory.CreateDirectory(cat.FolderPath); } catch { }
                return cat.FolderPath;
            }
            string fallback = Path.Combine(GetDockRootFolder(), SanitizeFolderName(cat.Name ?? cat.Id));
            try { Directory.CreateDirectory(fallback); } catch { }
            return fallback;
        }

        public static string GetStateDirectory()
        {
            lock (StateDirLock)
            {
                if (!string.IsNullOrEmpty(_cachedStateDir)) return _cachedStateDir;

                string exeDir = Path.GetDirectoryName(typeof(ConfigStore).Assembly.Location);
                if (string.IsNullOrEmpty(exeDir)) exeDir = AppDomain.CurrentDomain.BaseDirectory;
                if (!string.IsNullOrEmpty(exeDir))
                {
                    try
                    {
                        string probe = Path.Combine(exeDir, ".dockly_write_probe_" + Guid.NewGuid().ToString("N") + ".tmp");
                        File.WriteAllText(probe, "1");
                        File.Delete(probe);
                        _cachedStateDir = exeDir;
                        return _cachedStateDir;
                    }
                    catch
                    {
                    }
                }

                string localDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Dockly");
                try { Directory.CreateDirectory(localDir); } catch { }
                _cachedStateDir = localDir;
                return _cachedStateDir;
            }
        }

        public static string GetConfigPath()
        {
            return Path.Combine(GetStateDirectory(), "config.json");
        }

        private static bool IsValidThemeId(string themeId)
        {
            return string.Equals(themeId, "liquid-glass", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(themeId, "ice-frost", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(themeId, "stone-roots", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(themeId, "raw-crystal", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(themeId, "astrolabe", StringComparison.OrdinalIgnoreCase);
        }

        private static DockConfig TryReadConfigFile(string filePath, out bool wasCorrupt, out bool wasLocked)
        {
            wasCorrupt = false;
            wasLocked = false;
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return null;

            bool hadIoError = false;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    string json = File.ReadAllText(filePath, Encoding.UTF8);
                    DockConfig loaded = CreateSerializer().Deserialize<DockConfig>(json);
                    if (loaded != null && loaded.Categories != null)
                    {
                        return loaded;
                    }
                    wasCorrupt = true;
                    return null;
                }
                catch (IOException)
                {
                    hadIoError = true;
                    if (attempt < 2) Thread.Sleep(40);
                }
                catch
                {
                    wasCorrupt = true;
                    return null;
                }
            }
            if (hadIoError) wasLocked = true;
            return null;
        }

        public static DockConfig LoadOrCreate()
        {
            string path = GetConfigPath();
            string bakPath = path + ".bak";
            bool acquired = false;
            using (Mutex mutex = new Mutex(false, ConfigMutexName))
            {
                try
                {
                    try { acquired = mutex.WaitOne(3000); }
                    catch (AbandonedMutexException) { acquired = true; }

                    bool primaryCorrupt;
                    bool primaryLocked;
                    DockConfig loaded = TryReadConfigFile(path, out primaryCorrupt, out primaryLocked);

                    if (loaded == null && primaryLocked)
                    {
                        bool bakCorrupt;
                        bool bakLocked;
                        DockConfig fromBak = TryReadConfigFile(bakPath, out bakCorrupt, out bakLocked);
                        if (fromBak != null && fromBak.Categories != null)
                        {
                            if (string.IsNullOrWhiteSpace(fromBak.DockTheme) || !IsValidThemeId(fromBak.DockTheme))
                            {
                                fromBak.DockTheme = "liquid-glass";
                            }
                            SyncWithDockFolders(fromBak);
                            return fromBak;
                        }

                        DockConfig fallback = CreateDefaultSeed();
                        SyncWithDockFolders(fallback);
                        return fallback;
                    }

                    if (!acquired)
                    {
                        if (loaded == null && File.Exists(bakPath))
                        {
                            bool bakCorrupt;
                            bool bakLocked;
                            loaded = TryReadConfigFile(bakPath, out bakCorrupt, out bakLocked);
                        }
                        if (loaded != null && loaded.Categories != null)
                        {
                            if (string.IsNullOrWhiteSpace(loaded.DockTheme) || !IsValidThemeId(loaded.DockTheme))
                            {
                                loaded.DockTheme = "liquid-glass";
                            }
                            SyncWithDockFolders(loaded);
                            return loaded;
                        }
                        DockConfig memSeed = CreateDefaultSeed();
                        SyncWithDockFolders(memSeed);
                        return memSeed;
                    }

                    if (loaded == null && primaryCorrupt)
                    {
                        try { File.Copy(path, path + ".corrupt.bak", true); } catch { }
                        bool bakCorrupt;
                        bool bakLocked;
                        loaded = TryReadConfigFile(bakPath, out bakCorrupt, out bakLocked);
                    }
                    else if (loaded == null && !File.Exists(path) && File.Exists(bakPath))
                    {
                        bool bakCorrupt;
                        bool bakLocked;
                        loaded = TryReadConfigFile(bakPath, out bakCorrupt, out bakLocked);
                    }

                    if (loaded != null && loaded.Categories != null)
                    {
                        if (string.IsNullOrWhiteSpace(loaded.DockTheme) || !IsValidThemeId(loaded.DockTheme))
                        {
                            loaded.DockTheme = "liquid-glass";
                        }
                        bool changed = SyncWithDockFolders(loaded);
                        if (changed)
                        {
                            try { SaveInternal(loaded); } catch { }
                        }
                        return loaded;
                    }

                    DockConfig seeded = CreateDefaultSeed();
                    SyncWithDockFolders(seeded);
                    SaveInternal(seeded);
                    return seeded;
                }
                finally
                {
                    if (acquired)
                    {
                        try { mutex.ReleaseMutex(); } catch { }
                    }
                }
            }
        }

        public static void Save(DockConfig config)
        {
            if (config == null) return;
            bool acquired = false;
            using (Mutex mutex = new Mutex(false, ConfigMutexName))
            {
                try
                {
                    try { acquired = mutex.WaitOne(3000); }
                    catch (AbandonedMutexException) { acquired = true; }
                    if (!acquired)
                    {
                        throw new IOException("Timed out waiting for Dockly configuration lock.");
                    }
                    SaveInternal(config);
                }
                finally
                {
                    if (acquired)
                    {
                        try { mutex.ReleaseMutex(); } catch { }
                    }
                }
            }
        }

        private static void SaveInternal(DockConfig config)
        {
            Normalize(config);
            string path = GetConfigPath();
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                try { Directory.CreateDirectory(dir); } catch { }
            }

            string json = FormatJson(CreateSerializer().Serialize(config));
            string tmpPath = path + ".tmp." + Guid.NewGuid().ToString("N");
            string bakPath = path + ".bak";
            try
            {
                using (FileStream fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                using (StreamWriter sw = new StreamWriter(fs, new UTF8Encoding(false)))
                {
                    sw.Write(json);
                    sw.Flush();
                    fs.Flush(true);
                }

                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(tmpPath, path, bakPath, true);
                    }
                    catch
                    {
                        File.Copy(tmpPath, path, true);
                    }
                }
                else
                {
                    File.Move(tmpPath, path);
                }
            }
            finally
            {
                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            }
        }

        public static List<DockItem> ResolveCategoryItems(DockCategory cat)
        {
            List<DockItem> result = new List<DockItem>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (cat.Items != null)
            {
                foreach (DockItem item in cat.Items)
                {
                    try
                    {
                        if (item == null || string.IsNullOrWhiteSpace(item.Path)) continue;
                        bool isSpecial = item.Path.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                            || item.Path.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                            || item.Path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
                            || item.Path.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase);
                        if (!isSpecial && !File.Exists(item.Path) && !Directory.Exists(item.Path))
                        {
                            continue;
                        }
                        if (seen.Add(item.Path))
                        {
                            result.Add(item);
                        }
                    }
                    catch
                    {
                        continue;
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(cat.FolderPath) && Directory.Exists(cat.FolderPath))
            {
                try
                {
                    foreach (string dir in Directory.GetDirectories(cat.FolderPath))
                    {
                        try
                        {
                            DirectoryInfo di = new DirectoryInfo(dir);
                            if ((di.Attributes & FileAttributes.Hidden) != 0 || (di.Attributes & FileAttributes.System) != 0)
                                continue;
                            if (seen.Add(dir))
                            {
                                result.Add(new DockItem { Name = di.Name, Path = dir });
                            }
                        }
                        catch
                        {
                            continue;
                        }
                    }

                    foreach (string file in Directory.GetFiles(cat.FolderPath))
                    {
                        try
                        {
                            FileInfo fi = new FileInfo(file);
                            if ((fi.Attributes & FileAttributes.Hidden) != 0 || (fi.Attributes & FileAttributes.System) != 0)
                                continue;
                            if (string.Equals(fi.Extension, ".ini", StringComparison.OrdinalIgnoreCase))
                                continue;
                            if (seen.Add(file))
                            {
                                result.Add(new DockItem
                                {
                                    Name = CleanDisplayName(fi.FullName),
                                    Path = fi.FullName
                                });
                            }
                        }
                        catch
                        {
                            continue;
                        }
                    }
                }
                catch
                {
                    // Ignore unreadable directories
                }
            }

            return result;
        }

        public static string CleanDisplayName(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            string trimmed = path.Trim().Trim('"');
            string withoutSlash = trimmed.TrimEnd('\\', '/');
            if (withoutSlash.Length == 2 && char.IsLetter(withoutSlash[0]) && withoutSlash[1] == ':')
            {
                return "Drive " + char.ToUpperInvariant(withoutSlash[0]);
            }
            try
            {
                if (Directory.Exists(trimmed))
                {
                    string dirName = new DirectoryInfo(trimmed).Name;
                    return string.IsNullOrWhiteSpace(dirName) ? trimmed : dirName.TrimEnd('\\', '/');
                }
            }
            catch { }
            string fileName = Path.GetFileName(trimmed);
            if (string.IsNullOrEmpty(fileName)) return trimmed;
            if (fileName.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                return fileName.Substring(0, fileName.Length - 4);
            }
            return Path.GetFileNameWithoutExtension(fileName);
        }

        private static void Normalize(DockConfig cfg)
        {
            if (cfg.Categories == null) cfg.Categories = new List<DockCategory>();
            for (int i = cfg.Categories.Count - 1; i >= 0; i--)
            {
                if (cfg.Categories[i] == null) cfg.Categories.RemoveAt(i);
            }
            foreach (DockCategory c in cfg.Categories)
            {
                if (c.Items == null) c.Items = new List<DockItem>();
                for (int k = c.Items.Count - 1; k >= 0; k--)
                {
                    if (c.Items[k] == null) c.Items.RemoveAt(k);
                }
                if (string.IsNullOrWhiteSpace(c.Id)) c.Id = Guid.NewGuid().ToString("N");
                if (string.IsNullOrWhiteSpace(c.Glyph)) c.Glyph = "\uE8F1";
                if (string.IsNullOrWhiteSpace(c.AccentHex)) c.AccentHex = "#5CE1E6";
            }
        }

        private static string NormalizeDirectoryPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return string.Empty;
            try
            {
                return Path.GetFullPath(path.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch
            {
                return path.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
        }

        private static bool SyncWithDockFolders(DockConfig cfg)
        {
            Normalize(cfg);
            bool changed = false;
            string dockRoot = NormalizeDirectoryPath(GetDockRootFolder());
            string dockRootPrefix = dockRoot + Path.DirectorySeparatorChar;
            HashSet<string> knownFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = cfg.Categories.Count - 1; i >= 0; i--)
            {
                DockCategory cat = cfg.Categories[i];
                if (!string.IsNullOrWhiteSpace(cat.DirectActionPath)) continue;

                if (string.IsNullOrWhiteSpace(cat.FolderPath))
                {
                    string assigned = Path.Combine(dockRoot, SanitizeFolderName(cat.Name ?? cat.Id));
                    try { Directory.CreateDirectory(assigned); } catch { }
                    cat.FolderPath = assigned;
                    changed = true;
                }
                else
                {
                    string fullCatPath = NormalizeDirectoryPath(cat.FolderPath);
                    bool isInsideRoot = fullCatPath.StartsWith(dockRootPrefix, StringComparison.OrdinalIgnoreCase);
                    if (isInsideRoot && !Directory.Exists(fullCatPath) && (cat.Items == null || cat.Items.Count == 0))
                    {
                        cfg.Categories.RemoveAt(i);
                        changed = true;
                        continue;
                    }
                }

                knownFolders.Add(NormalizeDirectoryPath(cat.FolderPath));
            }

            try
            {
                string[] subdirs = Directory.GetDirectories(dockRoot);
                int insertAt = cfg.Categories.Count;
                for (int i = 0; i < cfg.Categories.Count; i++)
                {
                    if (string.Equals(cfg.Categories[i].Id, "recycle-bin", StringComparison.OrdinalIgnoreCase))
                    {
                        insertAt = i;
                        break;
                    }
                }

                foreach (string dir in subdirs)
                {
                    DirectoryInfo di = new DirectoryInfo(dir);
                    if ((di.Attributes & FileAttributes.Hidden) != 0 || (di.Attributes & FileAttributes.System) != 0)
                        continue;

                    string norm = NormalizeDirectoryPath(dir);
                    if (knownFolders.Contains(norm)) continue;

                    string id = MakeSlug(di.Name);
                    int suffix = 2;
                    while (CategoryIdExists(cfg, id))
                    {
                        id = MakeSlug(di.Name) + "-" + suffix;
                        suffix++;
                    }

                    cfg.Categories.Insert(insertAt, new DockCategory
                    {
                        Id = id,
                        Name = di.Name,
                        Glyph = "\uE8B7",
                        AccentHex = "#38BDF8",
                        FolderPath = norm
                    });
                    insertAt++;
                    knownFolders.Add(norm);
                    changed = true;
                }
            }
            catch
            {
                // Ignore directory scan errors
            }

            return changed;
        }

        private static bool CategoryIdExists(DockConfig cfg, string id)
        {
            foreach (DockCategory c in cfg.Categories)
            {
                if (c != null && string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static string MakeSlug(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "folder";
            StringBuilder sb = new StringBuilder();
            foreach (char ch in name.ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(ch)) sb.Append(ch);
                else if (sb.Length > 0 && sb[sb.Length - 1] != '-') sb.Append('-');
            }
            string s = sb.ToString().Trim('-');
            return string.IsNullOrWhiteSpace(s) ? Guid.NewGuid().ToString("N").Substring(0, 8) : s;
        }

        private static void AddSeedItemIfExists(DockCategory cat, string name, string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            if (File.Exists(path) || Directory.Exists(path))
            {
                cat.Items.Add(new DockItem { Name = name, Path = path });
            }
        }

        private static string GetDownloadsFolderPath(string userProfile)
        {
            IntPtr ptr = IntPtr.Zero;
            try
            {
                Guid downloadsGuid = new Guid("374DE290-123F-4565-9164-39C4925E467B");
                if (SHGetKnownFolderPath(ref downloadsGuid, 0, IntPtr.Zero, out ptr) == 0 && ptr != IntPtr.Zero)
                {
                    string path = Marshal.PtrToStringUni(ptr);
                    if (!string.IsNullOrWhiteSpace(path)) return path;
                }
            }
            catch
            {
            }
            finally
            {
                if (ptr != IntPtr.Zero) Marshal.FreeCoTaskMem(ptr);
            }
            return Path.Combine(userProfile, "Downloads");
        }

        private static DockConfig CreateDefaultSeed()
        {
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string downloads = GetDownloadsFolderPath(userProfile);
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string sysDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            DockConfig cfg = new DockConfig();

            DockCategory folders = new DockCategory
            {
                Id = "folder",
                Name = "Folders",
                Glyph = "\uE8B7",
                AccentHex = "#38BDF8"
            };
            folders.Items.Add(new DockItem { Name = "This PC", Path = "shell:MyComputerFolder" });
            if (!string.IsNullOrWhiteSpace(desktop) && Directory.Exists(desktop))
                AddSeedItemIfExists(folders, "Desktop", desktop);
            else
                folders.Items.Add(new DockItem { Name = "Desktop", Path = "shell:Desktop" });

            if (!string.IsNullOrWhiteSpace(documents) && Directory.Exists(documents))
                AddSeedItemIfExists(folders, "Documents", documents);
            else
                folders.Items.Add(new DockItem { Name = "Documents", Path = "shell:Personal" });

            if (Directory.Exists(downloads))
                AddSeedItemIfExists(folders, "Downloads", downloads);
            else
                folders.Items.Add(new DockItem { Name = "Downloads", Path = "shell:Downloads" });
            if (folders.Items.Count > 0) cfg.Categories.Add(folders);

            DockCategory apps = new DockCategory
            {
                Id = "apps",
                Name = "Apps",
                Glyph = "\uE71D",
                AccentHex = "#A78BFA"
            };
            AddSeedItemIfExists(apps, "File Explorer", Path.Combine(winDir, "explorer.exe"));
            string wtPath = Path.Combine(localAppData, @"Microsoft\WindowsApps\wt.exe");
            if (File.Exists(wtPath))
                apps.Items.Add(new DockItem { Name = "Terminal", Path = wtPath });
            else
                AddSeedItemIfExists(apps, "Terminal", Path.Combine(sysDir, @"WindowsPowerShell\v1.0\powershell.exe"));
            AddSeedItemIfExists(apps, "Notepad", Path.Combine(sysDir, "notepad.exe"));
            AddSeedItemIfExists(apps, "Calculator", Path.Combine(sysDir, "calc.exe"));
            if (apps.Items.Count > 0) cfg.Categories.Add(apps);

            DockCategory system = new DockCategory
            {
                Id = "system",
                Name = "System",
                Glyph = "\uE713",
                AccentHex = "#F59E0B"
            };
            system.Items.Add(new DockItem { Name = "Settings", Path = "ms-settings:" });
            AddSeedItemIfExists(system, "Task Manager", Path.Combine(sysDir, "taskmgr.exe"));
            if (system.Items.Count > 0) cfg.Categories.Add(system);

            DockCategory trash = new DockCategory
            {
                Id = "recycle-bin",
                Name = "Recycle Bin",
                Glyph = "\uE74D",
                AccentHex = "#FB7185",
                DirectActionPath = "shell:RecycleBinFolder"
            };
            cfg.Categories.Add(trash);

            return cfg;
        }

        private static string FormatJson(string json)
        {
            StringBuilder sb = new StringBuilder();
            bool inQuotes = false;
            bool escaped = false;
            int indent = 0;

            for (int i = 0; i < json.Length; i++)
            {
                char ch = json[i];
                if (inQuotes)
                {
                    sb.Append(ch);
                    if (escaped)
                    {
                        escaped = false;
                    }
                    else if (ch == '\\')
                    {
                        escaped = true;
                    }
                    else if (ch == '"')
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    if (ch == '"')
                    {
                        inQuotes = true;
                        sb.Append(ch);
                    }
                    else if (ch == '{' || ch == '[')
                    {
                        sb.Append(ch);
                        sb.Append(Environment.NewLine);
                        indent++;
                        sb.Append(' ', indent * 2);
                    }
                    else if (ch == '}' || ch == ']')
                    {
                        sb.Append(Environment.NewLine);
                        indent = Math.Max(0, indent - 1);
                        sb.Append(' ', indent * 2);
                        sb.Append(ch);
                    }
                    else if (ch == ',')
                    {
                        sb.Append(ch);
                        sb.Append(Environment.NewLine);
                        sb.Append(' ', indent * 2);
                    }
                    else if (ch == ':')
                    {
                        sb.Append(": ");
                    }
                    else if (!char.IsWhiteSpace(ch))
                    {
                        sb.Append(ch);
                    }
                }
            }
            return sb.ToString();
        }
    }
}
