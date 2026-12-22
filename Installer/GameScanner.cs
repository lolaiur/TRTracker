using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace TRTrackerInstaller
{
    internal sealed class ModSpec
    {
        public readonly string DllName;
        public readonly string DisplayName;
        public readonly string Hotkey;
        public readonly string Guid;
        public readonly string ShortDesc;
        public readonly int IconIndex;

        public ModSpec(string dllName, string displayName, string hotkey, string guid, string shortDesc, int iconIndex)
        {
            DllName = dllName;
            DisplayName = displayName;
            Hotkey = hotkey;
            Guid = guid;
            ShortDesc = shortDesc;
            IconIndex = iconIndex;
        }
    }

    internal enum ModInstallState
    {
        NotInstalled,
        UpToDate,
        UpdateAvailable,
        Modified
    }

    internal sealed class ModAuditEntry
    {
        public ModSpec Spec;
        public bool Selected;
        public bool Installed;
        public string InstalledVersion;
        public string InstalledSha256;
        public ModInstallState State;
    }

    internal sealed class GameInstallInfo
    {
        public string GameRoot; // Folder containing TravellersRest.exe (typically ...\Travellers Rest\Windows)
        public bool IsValidGameDir;
        public string GameVersion;
        public bool HasBepInEx;
        public bool BepInExIsX64;
        public string PluginsPath;
        public string BackupsPath;
        public bool HasBackups;
        public bool IsGameRunning;
        public ModAuditEntry[] Mods;
    }

    internal static class GameScanner
    {
        public static readonly ModSpec[] AllMods = new ModSpec[]
        {
            new ModSpec("TRTracker.dll",    "TRTracker",    "F1", "com.lolaiur.trtracker",    "Live tavern stats & profit", 0),
            new ModSpec("TRBarrels.dll",    "TRBarrels",    "F2", "com.lolaiur.trbarrels",    "Aging barrel progress",      1),
            new ModSpec("TRBar.dll",        "TRBar",        "F3", "com.lolaiur.trbar",        "Taps, stock & trends",       2),
            new ModSpec("TRStats.dll",      "TRStats",      "F4", "com.trstats.mod",          "Cheats & gameplay tweaks",   3),
            new ModSpec("TRAutoloader.dll", "TRAutoloader", "F5", "com.lolaiur.trautoloader", "Auto food & drink refill",   4)
        };

        private static readonly Regex VdfPathRegex = new Regex("\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex VersionRegex = new Regex("v?(0\\.\\d+\\.\\d+(?:\\.\\d+){1,2})", RegexOptions.Compiled);
        private static readonly Regex SemVerRegex = new Regex("(\\d+\\.\\d+\\.\\d+)", RegexOptions.Compiled);

        /// <summary>
        /// Normalizes a user-supplied or discovered path to the folder containing TravellersRest.exe.
        /// Accepts either "...\Travellers Rest" or "...\Travellers Rest\Windows".
        /// </summary>
        public static string NormalizeGameRoot(string candidate)
        {
            if (string.IsNullOrEmpty(candidate)) return null;
            try
            {
                string full = Path.GetFullPath(candidate.Trim().Trim('"'));
                if (File.Exists(Path.Combine(full, "TravellersRest.exe"))) return full;

                string winSub = Path.Combine(full, "Windows");
                if (File.Exists(Path.Combine(winSub, "TravellersRest.exe"))) return winSub;

                // If user picked BepInEx or TravellersRest_Data, walk up up to 2 levels.
                DirectoryInfo dir = new DirectoryInfo(full);
                for (int i = 0; i < 3 && dir != null; i++)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "TravellersRest.exe"))) return dir.FullName;
                    dir = dir.Parent;
                }
            }
            catch { }
            return null;
        }

        public static string AutoDetectGameDirectory()
        {
            List<string> candidates = new List<string>();

            // 1. Steam Registry + libraryfolders.vdf across all drives
            List<string> steamRoots = new List<string>();
            TryAddRegistrySteamPath(steamRoots, Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath");
            TryAddRegistrySteamPath(steamRoots, Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath");
            TryAddRegistrySteamPath(steamRoots, Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath");

            foreach (string steamRoot in steamRoots)
            {
                candidates.Add(Path.Combine(steamRoot, @"steamapps\common\Travellers Rest"));
                string vdf = Path.Combine(steamRoot, @"steamapps\libraryfolders.vdf");
                if (File.Exists(vdf))
                {
                    try
                    {
                        string text = File.ReadAllText(vdf);
                        MatchCollection matches = VdfPathRegex.Matches(text);
                        for (int i = 0; i < matches.Count; i++)
                        {
                            string libPath = matches[i].Groups[1].Value.Replace("\\\\", "\\");
                            candidates.Add(Path.Combine(libPath, @"steamapps\common\Travellers Rest"));
                        }
                    }
                    catch { }
                }
            }

            // 2. Common install locations across all ready fixed drives
            try
            {
                DriveInfo[] drives = DriveInfo.GetDrives();
                for (int i = 0; i < drives.Length; i++)
                {
                    DriveInfo d = drives[i];
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    string root = d.RootDirectory.FullName;
                    candidates.Add(Path.Combine(root, @"Games\Steam\steamapps\common\Travellers Rest"));
                    candidates.Add(Path.Combine(root, @"SteamLibrary\steamapps\common\Travellers Rest"));
                    candidates.Add(Path.Combine(root, @"Steam\steamapps\common\Travellers Rest"));
                    candidates.Add(Path.Combine(root, @"Program Files (x86)\Steam\steamapps\common\Travellers Rest"));
                    candidates.Add(Path.Combine(root, @"Program Files\Steam\steamapps\common\Travellers Rest"));
                    candidates.Add(Path.Combine(root, @"GOG Games\Travellers Rest"));
                }
            }
            catch { }

            foreach (string cand in candidates)
            {
                string norm = NormalizeGameRoot(cand);
                if (!string.IsNullOrEmpty(norm)) return norm;
            }
            return null;
        }

        private static void TryAddRegistrySteamPath(List<string> list, RegistryKey hive, string subKey, string valueName)
        {
            try
            {
                using (RegistryKey key = hive.OpenSubKey(subKey))
                {
                    if (key == null) return;
                    string val = key.GetValue(valueName) as string;
                    if (!string.IsNullOrEmpty(val))
                    {
                        val = val.Replace('/', '\\');
                        if (!list.Contains(val)) list.Add(val);
                    }
                }
            }
            catch { }
        }

        public static GameInstallInfo Inspect(string rawPath, Dictionary<string, byte[]> targetDlls, string targetVersion, bool[] previousSelection)
        {
            GameInstallInfo info = new GameInstallInfo();
            info.GameRoot = NormalizeGameRoot(rawPath) ?? rawPath;
            info.IsGameRunning = IsTravellersRestRunning();
            info.Mods = new ModAuditEntry[AllMods.Length];

            bool valid = !string.IsNullOrEmpty(info.GameRoot)
                && File.Exists(Path.Combine(info.GameRoot, "TravellersRest.exe"))
                && File.Exists(Path.Combine(info.GameRoot, @"TravellersRest_Data\Managed\Assembly-CSharp.dll"));
            info.IsValidGameDir = valid;

            if (valid)
            {
                info.GameVersion = DetectGameVersion(info.GameRoot);
                string bepRoot = Path.Combine(info.GameRoot, "BepInEx");
                string bepCore = Path.Combine(bepRoot, @"core\BepInEx.dll");
                string winhttp = Path.Combine(info.GameRoot, "winhttp.dll");
                info.HasBepInEx = File.Exists(bepCore) && File.Exists(winhttp);
                info.BepInExIsX64 = info.HasBepInEx && IsPe64Bit(winhttp);
                info.PluginsPath = Path.Combine(bepRoot, "plugins");
                info.BackupsPath = Path.Combine(bepRoot, "TRModBackups");
                info.HasBackups = FindLatestBackupDir(info.BackupsPath) != null;
            }
            else
            {
                info.GameVersion = "Not Found";
            }

            for (int i = 0; i < AllMods.Length; i++)
            {
                ModSpec spec = AllMods[i];
                ModAuditEntry entry = new ModAuditEntry();
                entry.Spec = spec;
                entry.Selected = (previousSelection != null && i < previousSelection.Length) ? previousSelection[i] : true;

                if (valid && !string.IsNullOrEmpty(info.PluginsPath))
                {
                    string dllPath = Path.Combine(info.PluginsPath, spec.DllName);
                    if (File.Exists(dllPath))
                    {
                        entry.Installed = true;
                        byte[] diskBytes = SafeReadBytes(dllPath);
                        entry.InstalledSha256 = diskBytes != null ? ComputeSha256(diskBytes) : null;
                        entry.InstalledVersion = diskBytes != null ? ReadPluginVersionFromBytes(diskBytes, spec.Guid) : null;

                        byte[] targetBytes;
                        string targetSha = (targetDlls != null && targetDlls.TryGetValue(spec.DllName, out targetBytes))
                            ? ComputeSha256(targetBytes)
                            : null;

                        if (!string.IsNullOrEmpty(targetSha) && string.Equals(entry.InstalledSha256, targetSha, StringComparison.OrdinalIgnoreCase))
                        {
                            entry.State = ModInstallState.UpToDate;
                        }
                        else if (!string.IsNullOrEmpty(entry.InstalledVersion) && !string.IsNullOrEmpty(targetVersion))
                        {
                            int cmp = CompareSemVer(entry.InstalledVersion, targetVersion);
                            if (cmp < 0) entry.State = ModInstallState.UpdateAvailable;
                            else if (cmp == 0) entry.State = ModInstallState.Modified;
                            else entry.State = ModInstallState.Modified;
                        }
                        else
                        {
                            entry.State = ModInstallState.UpdateAvailable;
                        }
                    }
                    else
                    {
                        entry.Installed = false;
                        entry.State = ModInstallState.NotInstalled;
                    }
                }
                else
                {
                    entry.Installed = false;
                    entry.State = ModInstallState.NotInstalled;
                }

                info.Mods[i] = entry;
            }

            return info;
        }

        public static bool IsTravellersRestRunning()
        {
            try
            {
                Process[] procs = Process.GetProcessesByName("TravellersRest");
                bool any = procs != null && procs.Length > 0;
                if (procs != null)
                {
                    for (int i = 0; i < procs.Length; i++) procs[i].Dispose();
                }
                return any;
            }
            catch { return false; }
        }

        public static string FindLatestBackupDir(string backupsRoot)
        {
            if (string.IsNullOrEmpty(backupsRoot) || !Directory.Exists(backupsRoot)) return null;
            try
            {
                DirectoryInfo root = new DirectoryInfo(backupsRoot);
                DirectoryInfo[] dirs = root.GetDirectories();
                DirectoryInfo newest = null;
                for (int i = 0; i < dirs.Length; i++)
                {
                    if (dirs[i].GetFiles("TR*.dll").Length == 0) continue;
                    if (newest == null || dirs[i].LastWriteTimeUtc > newest.LastWriteTimeUtc)
                    {
                        newest = dirs[i];
                    }
                }
                return newest != null ? newest.FullName : null;
            }
            catch { return null; }
        }

        private static string DetectGameVersion(string gameRoot)
        {
            // 1. Scan level1 asset first (always reflects freshly downloaded Steam builds even before launch).
            // Skip the default fallback literal 0.4.4.4 in VersionNumberManager.
            try
            {
                string level1 = Path.Combine(gameRoot, @"TravellersRest_Data\level1");
                if (File.Exists(level1))
                {
                    byte[] raw = File.ReadAllBytes(level1);
                    string ascii = Encoding.ASCII.GetString(raw);
                    MatchCollection matches = VersionRegex.Matches(ascii);
                    string lastNonDefault = null;
                    for (int i = 0; i < matches.Count; i++)
                    {
                        string v = matches[i].Groups[1].Value;
                        if (!string.Equals(v, "0.4.4.4", StringComparison.Ordinal))
                        {
                            lastNonDefault = v;
                        }
                    }
                    if (!string.IsNullOrEmpty(lastNonDefault)) return "v" + lastNonDefault;
                }
            }
            catch { }

            // 2. Fallback: check Player.log for runtime version ("Current game version: v0.7.7.7.0")
            try
            {
                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string playerLog = Path.Combine(userProfile, @"AppData\LocalLow\Louqou\TravellersRest\Player.log");
                if (File.Exists(playerLog))
                {
                    using (StreamReader sr = new StreamReader(new FileStream(playerLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
                    {
                        for (int i = 0; i < 120; i++)
                        {
                            string line = sr.ReadLine();
                            if (line == null) break;
                            int idx = line.IndexOf("Current game version:", StringComparison.OrdinalIgnoreCase);
                            if (idx >= 0)
                            {
                                Match m = VersionRegex.Match(line, idx);
                                if (m.Success) return "v" + m.Groups[1].Value;
                            }
                        }
                    }
                }
            }
            catch { }

            return "Detected";
        }

        private static bool IsPe64Bit(string dllPath)
        {
            try
            {
                using (FileStream fs = new FileStream(dllPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (BinaryReader br = new BinaryReader(fs))
                {
                    if (fs.Length < 0x40) return true;
                    fs.Seek(0x3C, SeekOrigin.Begin);
                    int peOffset = br.ReadInt32();
                    if (peOffset <= 0 || peOffset + 6 > fs.Length) return true;
                    fs.Seek(peOffset + 4, SeekOrigin.Begin);
                    ushort machine = br.ReadUInt16();
                    return machine == 0x8664; // IMAGE_FILE_MACHINE_AMD64
                }
            }
            catch { return true; }
        }

        /// <summary>
        /// Reads the [BepInPlugin(guid, name, version)] version string directly from a plugin DLL's
        /// metadata blob without loading the assembly into the AppDomain (zero file locks).
        /// </summary>
        public static string ReadPluginVersionFromBytes(byte[] bytes, string guid)
        {
            if (bytes == null || bytes.Length == 0 || string.IsNullOrEmpty(guid)) return null;
            try
            {
                byte[] needle = Encoding.UTF8.GetBytes(guid);
                for (int i = 0; i <= bytes.Length - needle.Length - 8; i++)
                {
                    bool match = true;
                    for (int j = 0; j < needle.Length; j++)
                    {
                        if (bytes[i + j] != needle[j])
                        {
                            match = false;
                            break;
                        }
                    }
                    if (!match) continue;

                    // Inside ECMA-335 custom attribute blob: <len><guid><len><name><len><version>
                    int pos = i + needle.Length;
                    if (pos >= bytes.Length) continue;
                    int nameLen = bytes[pos++];
                    if (nameLen <= 0 || nameLen > 64 || pos + nameLen >= bytes.Length) continue;
                    pos += nameLen;
                    int verLen = bytes[pos++];
                    if (verLen >= 3 && verLen <= 20 && pos + verLen <= bytes.Length)
                    {
                        string ver = Encoding.UTF8.GetString(bytes, pos, verLen);
                        Match m = SemVerRegex.Match(ver);
                        if (m.Success) return m.Groups[1].Value;
                    }
                }
            }
            catch { }
            return null;
        }

        public static byte[] SafeReadBytes(string path)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    byte[] data = new byte[fs.Length];
                    int read = 0;
                    while (read < data.Length)
                    {
                        int n = fs.Read(data, read, data.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    return data;
                }
            }
            catch { return null; }
        }

        public static string ComputeSha256(byte[] data)
        {
            if (data == null) return string.Empty;
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(data);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        public static int CompareSemVer(string a, string b)
        {
            int[] pa = ParseVersionParts(a);
            int[] pb = ParseVersionParts(b);
            for (int i = 0; i < 3; i++)
            {
                if (pa[i] != pb[i]) return pa[i] < pb[i] ? -1 : 1;
            }
            return 0;
        }

        private static int[] ParseVersionParts(string ver)
        {
            int[] res = new int[3];
            if (string.IsNullOrEmpty(ver)) return res;
            string clean = ver.Trim();
            if (clean.StartsWith("v", StringComparison.OrdinalIgnoreCase)) clean = clean.Substring(1);
            string[] parts = clean.Split('.');
            for (int i = 0; i < 3 && i < parts.Length; i++)
            {
                int val;
                if (int.TryParse(parts[i], out val)) res[i] = val;
            }
            return res;
        }
    }
}
