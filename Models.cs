using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace EdgeDock
{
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
        private static readonly JavaScriptSerializer Serializer = new JavaScriptSerializer
        {
            MaxJsonLength = int.MaxValue
        };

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
            string cleaned = sb.ToString().Trim().TrimEnd('.');
            return string.IsNullOrWhiteSpace(cleaned) ? "General" : cleaned;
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

        public static string GetConfigPath()
        {
            string dir = Path.GetDirectoryName(typeof(ConfigStore).Assembly.Location);
            if (string.IsNullOrEmpty(dir)) dir = AppDomain.CurrentDomain.BaseDirectory;
            return Path.Combine(dir, "config.json");
        }

        public static DockConfig LoadOrCreate()
        {
            string path = GetConfigPath();
            if (File.Exists(path))
            {
                try
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    DockConfig loaded = Serializer.Deserialize<DockConfig>(json);
                    if (loaded != null && loaded.Categories != null && loaded.Categories.Count > 0)
                    {
                        if (string.IsNullOrWhiteSpace(loaded.DockTheme) ||
                            string.Equals(loaded.DockTheme, "water-flow", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(loaded.DockTheme, "air-clouds", StringComparison.OrdinalIgnoreCase))
                        {
                            loaded.DockTheme = "liquid-glass";
                        }
                        bool changed = SyncWithDockFolders(loaded);
                        if (changed)
                        {
                            try { Save(loaded); } catch { }
                        }
                        return loaded;
                    }
                }
                catch
                {
                    // Fall back to fresh seed if config is corrupted
                }
            }

            DockConfig seeded = CreateDefaultSeed();
            SyncWithDockFolders(seeded);
            Save(seeded);
            return seeded;
        }

        public static void Save(DockConfig config)
        {
            if (config == null) return;
            Normalize(config);
            string json = FormatJson(Serializer.Serialize(config));
            File.WriteAllText(GetConfigPath(), json, new UTF8Encoding(false));
        }

        public static List<DockItem> ResolveCategoryItems(DockCategory cat)
        {
            List<DockItem> result = new List<DockItem>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (cat.Items != null)
            {
                foreach (DockItem item in cat.Items)
                {
                    if (item == null || string.IsNullOrWhiteSpace(item.Path)) continue;
                    bool isSpecial = item.Path.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                        || item.Path.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                        || item.Path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);
                    if (!isSpecial && !File.Exists(item.Path) && !Directory.Exists(item.Path))
                    {
                        continue;
                    }
                    if (seen.Add(item.Path))
                    {
                        result.Add(item);
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(cat.FolderPath) && Directory.Exists(cat.FolderPath))
            {
                try
                {
                    foreach (string dir in Directory.GetDirectories(cat.FolderPath))
                    {
                        DirectoryInfo di = new DirectoryInfo(dir);
                        if ((di.Attributes & FileAttributes.Hidden) != 0 || (di.Attributes & FileAttributes.System) != 0)
                            continue;
                        if (seen.Add(dir))
                        {
                            result.Add(new DockItem { Name = di.Name, Path = dir });
                        }
                    }

                    foreach (string file in Directory.GetFiles(cat.FolderPath))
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
            if (Directory.Exists(path))
            {
                return new DirectoryInfo(path).Name;
            }
            string fileName = Path.GetFileName(path);
            if (string.IsNullOrEmpty(fileName)) return path;
            if (fileName.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                return fileName.Substring(0, fileName.Length - 4);
            }
            return Path.GetFileNameWithoutExtension(fileName);
        }

        private static void Normalize(DockConfig cfg)
        {
            if (cfg.Categories == null) cfg.Categories = new List<DockCategory>();
            foreach (DockCategory c in cfg.Categories)
            {
                if (c.Items == null) c.Items = new List<DockItem>();
                if (string.IsNullOrWhiteSpace(c.Id)) c.Id = Guid.NewGuid().ToString("N");
                if (string.IsNullOrWhiteSpace(c.Glyph)) c.Glyph = "\uE8F1";
                if (string.IsNullOrWhiteSpace(c.AccentHex)) c.AccentHex = "#5CE1E6";
            }
        }

        private static bool SyncWithDockFolders(DockConfig cfg)
        {
            Normalize(cfg);
            bool changed = false;
            string dockRoot = GetDockRootFolder();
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
                    bool isInsideRoot = cat.FolderPath.StartsWith(dockRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
                    if (isInsideRoot && !Directory.Exists(cat.FolderPath))
                    {
                        cfg.Categories.RemoveAt(i);
                        changed = true;
                        continue;
                    }
                }

                knownFolders.Add(cat.FolderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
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

                    string norm = dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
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

        private static void AddDesktopSeedItem(
            DockCategory cat,
            string name,
            string entryName,
            string primaryDir,
            string fallbackDir)
        {
            string p1 = Path.Combine(primaryDir, entryName);
            if (File.Exists(p1) || Directory.Exists(p1))
            {
                cat.Items.Add(new DockItem { Name = name, Path = p1 });
                return;
            }
            string p2 = Path.Combine(fallbackDir, entryName);
            if (File.Exists(p2) || Directory.Exists(p2))
            {
                cat.Items.Add(new DockItem { Name = name, Path = p2 });
            }
        }

        private static DockConfig CreateDefaultSeed()
        {
            string archive = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Dockly_Desktop");
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            DockConfig cfg = new DockConfig();

            DockCategory study = new DockCategory
            {
                Id = "study",
                Name = "Study",
                Glyph = "\uE736",
                AccentHex = "#38BDF8"
            };
            AddDesktopSeedItem(study, "Google Classroom", "Google Classroom.lnk", archive, desktop);
            string matlabLnk = @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\MATLAB R2025b\MATLAB R2025b.lnk";
            string matlabExe = @"C:\Program Files\MATLAB\R2025b\bin\matlab.exe";
            if (File.Exists(matlabLnk))
                study.Items.Add(new DockItem { Name = "MATLAB", Path = matlabLnk });
            else if (File.Exists(matlabExe))
                study.Items.Add(new DockItem { Name = "MATLAB", Path = matlabExe });
            AddDesktopSeedItem(study, "circuits", "circuits", archive, desktop);
            AddDesktopSeedItem(study, "D.E", "D.E", archive, desktop);
            AddDesktopSeedItem(study, "dynamics", "dynamics", archive, desktop);
            AddDesktopSeedItem(study, "C++", "C++", archive, desktop);
            AddDesktopSeedItem(study, "Electrical Material", "Electrical Material", archive, desktop);
            AddDesktopSeedItem(study, "computer app", "computer app", archive, desktop);
            AddDesktopSeedItem(study, "conversion", "conversion", archive, desktop);
            AddDesktopSeedItem(study, "matp", "matp", archive, desktop);
            AddDesktopSeedItem(study, "عبدالله احمد علي حماد", "عبدالله احمد علي حماد -91260396.pdf", archive, desktop);
            if (study.Items.Count > 0) cfg.Categories.Add(study);

            DockCategory ai = new DockCategory
            {
                Id = "ai-studio",
                Name = "AI & Studio",
                Glyph = "\uE99A",
                AccentHex = "#A78BFA"
            };
            AddDesktopSeedItem(ai, "Antigravity", "Antigravity.lnk", archive, desktop);
            AddDesktopSeedItem(ai, "Obsidian", "Obsidian.lnk", archive, desktop);
            AddDesktopSeedItem(ai, "VoiceStudio", "VoiceStudio.lnk", archive, desktop);
            AddDesktopSeedItem(ai, "BA Studio", "Launch_BA_Studio.bat", archive, desktop);
            AddDesktopSeedItem(ai, "gemi", "gemi", archive, desktop);
            if (ai.Items.Count > 0) cfg.Categories.Add(ai);

            DockCategory media = new DockCategory
            {
                Id = "media",
                Name = "Media",
                Glyph = "\uE714",
                AccentHex = "#34D399"
            };
            AddDesktopSeedItem(media, "dreams 15s", "dreams_15s_studio_1080p60.mp4", archive, desktop);
            AddDesktopSeedItem(media, "dreams emerald", "dont-tell-your-dreams-emerald.mp4", archive, desktop);
            AddDesktopSeedItem(media, "dreams motion", "dont-tell-your-dreams-motion.mp4", archive, desktop);
            if (media.Items.Count > 0) cfg.Categories.Add(media);

            DockCategory system = new DockCategory
            {
                Id = "system",
                Name = "System",
                Glyph = "\uE713",
                AccentHex = "#F59E0B"
            };
            AddDesktopSeedItem(system, "This PC", "This PC.lnk", archive, desktop);
            AddDesktopSeedItem(system, "uTorrent Web", "uTorrent Web.lnk", archive, desktop);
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
            int indent = 0;

            for (int i = 0; i < json.Length; i++)
            {
                char ch = json[i];
                if (ch == '"' && (i == 0 || json[i - 1] != '\\'))
                {
                    inQuotes = !inQuotes;
                    sb.Append(ch);
                }
                else if (!inQuotes)
                {
                    if (ch == '{' || ch == '[')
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
                else
                {
                    sb.Append(ch);
                }
            }
            return sb.ToString();
        }
    }
}
