using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Web.Script.Serialization;

namespace TRTrackerInstaller
{
    internal sealed class RemoteReleaseInfo
    {
        public bool Checked;
        public bool OnlineOk;
        public string TagName;
        public string Version;
        public string ZipDownloadUrl;
        public string HtmlUrl;
        public bool IsNewerThanBundled;
        public string NewerInstallerTag;
        public string NewerInstallerVersion;
        public string NewerInstallerExeUrl;
        public string NewerInstallerSha256;
        public string ErrorMessage;
    }

    internal static class ReleaseManager
    {
        public const string RepoSlug = "lolaiur/TRTracker";
        public const string ReleasesApiUrl = "https://api.github.com/repos/lolaiur/TRTracker/releases?per_page=20";
        public const string BepInExVersion = "5.4.23.4";
        public const string BepInExZipUrl = "https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.4/BepInEx_win_x64_5.4.23.4.zip";

        private static readonly HttpClient Client = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            try
            {
                // Ensure TLS 1.2+ on .NET Framework 4.x so GitHub HTTPS always connects cleanly.
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)3072;
            }
            catch { }

            HttpClient c = new HttpClient();
            c.Timeout = TimeSpan.FromSeconds(25);
            c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "TRTracker-Installer/" + InstallerVersion.InstallerAppVersion);
            c.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/vnd.github+json");
            return c;
        }

        /// <summary>
        /// Loads all 5 plugin DLLs embedded inside this installer .exe (offline-capable).
        /// </summary>
        public static Dictionary<string, byte[]> LoadEmbeddedDlls()
        {
            Dictionary<string, byte[]> map = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            Assembly asm = Assembly.GetExecutingAssembly();
            for (int i = 0; i < GameScanner.AllMods.Length; i++)
            {
                string dllName = GameScanner.AllMods[i].DllName;
                using (Stream s = asm.GetManifestResourceStream(dllName))
                {
                    if (s == null) continue;
                    byte[] buf = new byte[s.Length];
                    int read = 0;
                    while (read < buf.Length)
                    {
                        int n = s.Read(buf, read, buf.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    map[dllName] = buf;
                }
            }
            return map;
        }

        /// <summary>
        /// Queries GitHub Releases API for the latest published TRTracker mod file release
        /// (filtering out separate installer-v* releases so both release tracks stay independent).
        /// Safe to call from a background thread.
        /// </summary>
        public static RemoteReleaseInfo CheckLatestRelease()
        {
            RemoteReleaseInfo info = new RemoteReleaseInfo();
            info.Checked = true;
            try
            {
                HttpResponseMessage resp = Client.GetAsync(ReleasesApiUrl).GetAwaiter().GetResult();
                if (!resp.IsSuccessStatusCode)
                {
                    info.OnlineOk = false;
                    info.ErrorMessage = "HTTP " + (int)resp.StatusCode;
                    return info;
                }

                string json = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                JavaScriptSerializer ser = new JavaScriptSerializer();
                object[] releases = ser.Deserialize<object[]>(json);
                if (releases == null)
                {
                    info.OnlineOk = false;
                    info.ErrorMessage = "Invalid JSON";
                    return info;
                }

                string bestModVer = null;
                string bestInstVer = InstallerVersion.InstallerAppVersion;

                for (int r = 0; r < releases.Length; r++)
                {
                    Dictionary<string, object> rel = releases[r] as Dictionary<string, object>;
                    if (rel == null) continue;
                    if (GetBool(rel, "draft") || GetBool(rel, "prerelease")) continue;

                    string tag = GetString(rel, "tag_name");
                    if (string.IsNullOrEmpty(tag)) continue;

                    // Track separate installer-vX.Y.Z releases independently for in-app self-update
                    if (tag.StartsWith("installer-", StringComparison.OrdinalIgnoreCase))
                    {
                        string instVer = tag.Substring("installer-".Length).TrimStart('v', 'V');
                        string exeUrl = FindAssetUrlByExtension(rel, ".exe");
                        if (!string.IsNullOrEmpty(exeUrl) && GameScanner.CompareSemVer(instVer, bestInstVer) > 0)
                        {
                            bestInstVer = instVer;
                            info.NewerInstallerTag = tag;
                            info.NewerInstallerVersion = instVer;
                            info.NewerInstallerExeUrl = exeUrl;
                            info.NewerInstallerSha256 = ParseSha256FromReleaseBody(GetString(rel, "body"), ".exe");
                        }
                        continue;
                    }

                    // Mod file release must expose a .zip asset
                    string zipUrl = FindAssetUrlByExtension(rel, ".zip");
                    if (string.IsNullOrEmpty(zipUrl)) continue;

                    string modVer = tag.TrimStart('v', 'V');
                    if (bestModVer == null || GameScanner.CompareSemVer(modVer, bestModVer) > 0)
                    {
                        bestModVer = modVer;
                        info.TagName = tag;
                        info.Version = modVer;
                        info.ZipDownloadUrl = zipUrl;
                        info.HtmlUrl = GetString(rel, "html_url");
                    }
                }

                if (bestModVer == null)
                {
                    info.OnlineOk = false;
                    info.ErrorMessage = "No mod ZIP release found";
                    return info;
                }

                info.OnlineOk = true;
                info.IsNewerThanBundled = GameScanner.CompareSemVer(info.Version, InstallerVersion.Current) > 0;
            }
            catch (Exception ex)
            {
                info.OnlineOk = false;
                info.ErrorMessage = ex.Message;
            }
            return info;
        }

        private static string FindAssetUrlByExtension(Dictionary<string, object> rel, string ext)
        {
            object assetsObj;
            if (rel != null && rel.TryGetValue("assets", out assetsObj) && assetsObj is object[])
            {
                object[] assets = (object[])assetsObj;
                for (int i = 0; i < assets.Length; i++)
                {
                    Dictionary<string, object> a = assets[i] as Dictionary<string, object>;
                    if (a == null) continue;
                    string name = GetString(a, "name");
                    if (!string.IsNullOrEmpty(name) && name.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                    {
                        return GetString(a, "browser_download_url");
                    }
                }
            }
            return string.Empty;
        }

        private static bool GetBool(Dictionary<string, object> dict, string key)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val is bool) return (bool)val;
            return false;
        }

        private static string ParseSha256FromReleaseBody(string body, string ext)
        {
            if (string.IsNullOrEmpty(body)) return string.Empty;
            string[] lines = body.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length < 68 || !line.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) continue;
                string candidate = line.Substring(0, 64);
                bool allHex = true;
                for (int c = 0; c < 64; c++)
                {
                    char ch = candidate[c];
                    bool hex = (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f') || (ch >= 'A' && ch <= 'F');
                    if (!hex) { allHex = false; break; }
                }
                if (allHex && char.IsWhiteSpace(line[64])) return candidate.ToLowerInvariant();
            }
            return string.Empty;
        }

        private static bool IsTrustedGitHubHttpsUrl(string rawUrl, out Uri validUri)
        {
            validUri = null;
            if (string.IsNullOrEmpty(rawUrl)) return false;
            Uri u;
            if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out u)) return false;
            if (!string.Equals(u.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
            string host = u.Host ?? string.Empty;
            if (string.Equals(host, "github.com", StringComparison.OrdinalIgnoreCase)
                || host.EndsWith(".github.com", StringComparison.OrdinalIgnoreCase)
                || host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase))
            {
                validUri = u;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Downloads a newer installer-v* .exe from GitHub Releases, verifies its PE header,
        /// SHA-256 checksum (from release notes), and .NET assembly metadata, and stages it next
        /// to the running executable as &lt;CurrentExe&gt;.update.exe ready for atomic in-place swap.
        /// </summary>
        public static string StageInstallerSelfUpdate(RemoteReleaseInfo remote, string currentExePath, Action<float, string> onProgress)
        {
            if (remote == null || string.IsNullOrEmpty(remote.NewerInstallerExeUrl))
            {
                throw new InvalidOperationException("No newer installer release URL available.");
            }
            Uri trustedUri;
            if (!IsTrustedGitHubHttpsUrl(remote.NewerInstallerExeUrl, out trustedUri))
            {
                throw new InvalidOperationException("Blocked untrusted installer update URL.");
            }
            if (string.IsNullOrEmpty(currentExePath) || !File.Exists(currentExePath))
            {
                throw new InvalidOperationException("Cannot locate running installer executable.");
            }

            string verLabel = !string.IsNullOrEmpty(remote.NewerInstallerVersion) ? remote.NewerInstallerVersion : remote.NewerInstallerTag;
            byte[] exeBytes = DownloadBytesWithProgress(trustedUri.AbsoluteUri, "Downloading installer v" + verLabel + "...", onProgress);

            if (onProgress != null) onProgress(0.86f, "Verifying installer integrity...");
            if (exeBytes == null || exeBytes.Length < 100000 || exeBytes[0] != 0x4D || exeBytes[1] != 0x5A)
            {
                throw new InvalidDataException("Downloaded file is not a valid Windows executable.");
            }

            string actualHash = GameScanner.ComputeSha256(exeBytes);
            if (!string.IsNullOrEmpty(remote.NewerInstallerSha256)
                && !string.Equals(actualHash, remote.NewerInstallerSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Installer SHA-256 checksum mismatch.");
            }

            string fullCurrent = Path.GetFullPath(currentExePath);
            string stagedPath = fullCurrent + ".update.exe";
            File.WriteAllBytes(stagedPath, exeBytes);

            string diskHash = GameScanner.ComputeSha256(File.ReadAllBytes(stagedPath));
            if (!string.Equals(actualHash, diskHash, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(stagedPath); } catch { }
                throw new IOException("Disk write verification failed for staged installer.");
            }

            try
            {
                AssemblyName asmName = AssemblyName.GetAssemblyName(stagedPath);
                if (asmName == null)
                {
                    throw new BadImageFormatException("Invalid .NET metadata.");
                }
            }
            catch
            {
                try { File.Delete(stagedPath); } catch { }
                throw;
            }

            if (onProgress != null) onProgress(1.0f, "Installer v" + verLabel + " verified! Restarting...");
            return stagedPath;
        }

        /// <summary>
        /// Downloads a TRTracker release ZIP from GitHub and extracts the 5 DLLs into memory.
        /// </summary>
        public static Dictionary<string, byte[]> DownloadModZip(string zipUrl, Action<float, string> onProgress)
        {
            byte[] zipBytes = DownloadBytesWithProgress(zipUrl, "Downloading release ZIP...", onProgress);
            Dictionary<string, byte[]> result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

            using (MemoryStream ms = new MemoryStream(zipBytes))
            using (ZipArchive archive = new ZipArchive(ms, ZipArchiveMode.Read))
            {
                for (int i = 0; i < archive.Entries.Count; i++)
                {
                    ZipArchiveEntry entry = archive.Entries[i];
                    if (string.IsNullOrEmpty(entry.Name) || !entry.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    using (Stream es = entry.Open())
                    using (MemoryStream outMs = new MemoryStream())
                    {
                        es.CopyTo(outMs);
                        result[entry.Name] = outMs.ToArray();
                    }
                }
            }

            if (result.Count == 0)
            {
                throw new InvalidOperationException("Release archive contained no plugin DLLs.");
            }
            return result;
        }

        /// <summary>
        /// Downloads and installs BepInEx 5.4.23.4 x64 into the game's Windows folder safely.
        /// </summary>
        public static void InstallBepInEx(string gameRoot, Action<float, string> onProgress)
        {
            if (string.IsNullOrEmpty(gameRoot) || !Directory.Exists(gameRoot))
            {
                throw new InvalidOperationException("Game directory not found.");
            }
            if (GameScanner.IsTravellersRestRunning())
            {
                throw new InvalidOperationException("Close Travellers Rest before installing BepInEx.");
            }

            byte[] zipBytes = DownloadBytesWithProgress(BepInExZipUrl, "Downloading BepInEx " + BepInExVersion + " x64...", onProgress);
            if (onProgress != null) onProgress(0.82f, "Extracting BepInEx x64...");

            string normalizedRoot = Path.GetFullPath(gameRoot);
            if (!normalizedRoot.EndsWith(Path.DirectorySeparatorChar.ToString()))
            {
                normalizedRoot += Path.DirectorySeparatorChar;
            }

            using (MemoryStream ms = new MemoryStream(zipBytes))
            using (ZipArchive archive = new ZipArchive(ms, ZipArchiveMode.Read))
            {
                int total = Math.Max(1, archive.Entries.Count);
                for (int i = 0; i < archive.Entries.Count; i++)
                {
                    ZipArchiveEntry entry = archive.Entries[i];
                    string targetPath = Path.GetFullPath(Path.Combine(gameRoot, entry.FullName));
                    // Guard against zip-slip path traversal
                    if (!targetPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException("Blocked unsafe archive path: " + entry.FullName);
                    }

                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        Directory.CreateDirectory(targetPath);
                    }
                    else
                    {
                        string parent = Path.GetDirectoryName(targetPath);
                        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                        using (Stream es = entry.Open())
                        using (FileStream fs = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None))
                        {
                            es.CopyTo(fs);
                        }
                    }

                    if (onProgress != null)
                    {
                        onProgress(0.82f + (0.16f * (i + 1) / total), "Extracting " + entry.Name);
                    }
                }
            }

            Directory.CreateDirectory(Path.Combine(gameRoot, @"BepInEx\plugins"));
            if (onProgress != null) onProgress(1.0f, "BepInEx " + BepInExVersion + " x64 installed!");
        }

        /// <summary>
        /// Backs up existing TR*.dll files, writes selected mods, and verifies SHA-256 checksums.
        /// </summary>
        public static int InstallSelectedMods(GameInstallInfo info, Dictionary<string, byte[]> dlls, Action<float, string> onProgress)
        {
            if (info == null || !info.IsValidGameDir)
            {
                throw new InvalidOperationException("Select a valid Travellers Rest folder first.");
            }
            if (!info.HasBepInEx)
            {
                throw new InvalidOperationException("BepInEx x64 is missing. Click GET BEPINEX first.");
            }
            if (GameScanner.IsTravellersRestRunning())
            {
                throw new InvalidOperationException("Close Travellers Rest before installing mods.");
            }

            Directory.CreateDirectory(info.PluginsPath);
            CreateBackupIfAnyExist(info.PluginsPath, info.BackupsPath);

            List<ModAuditEntry> toInstall = new List<ModAuditEntry>();
            for (int i = 0; i < info.Mods.Length; i++)
            {
                if (info.Mods[i].Selected) toInstall.Add(info.Mods[i]);
            }
            if (toInstall.Count == 0)
            {
                throw new InvalidOperationException("Select at least one mod to install.");
            }

            int installed = 0;
            for (int i = 0; i < toInstall.Count; i++)
            {
                ModSpec spec = toInstall[i].Spec;
                byte[] payload;
                if (!dlls.TryGetValue(spec.DllName, out payload) || payload == null || payload.Length == 0)
                {
                    throw new InvalidOperationException("Payload missing " + spec.DllName);
                }

                if (onProgress != null)
                {
                    onProgress((float)i / toInstall.Count, "Installing " + spec.DllName + "...");
                }

                string destPath = Path.Combine(info.PluginsPath, spec.DllName);
                File.WriteAllBytes(destPath, payload);

                // Verify written file hash matches payload
                string expectedHash = GameScanner.ComputeSha256(payload);
                string actualHash = GameScanner.ComputeSha256(File.ReadAllBytes(destPath));
                if (!string.Equals(expectedHash, actualHash, StringComparison.OrdinalIgnoreCase))
                {
                    throw new IOException("SHA-256 verification failed for " + spec.DllName);
                }

                installed++;
                if (onProgress != null)
                {
                    onProgress((float)(i + 1) / toInstall.Count, "Verified " + spec.DllName);
                }
            }

            return installed;
        }

        public static int UninstallMods(GameInstallInfo info)
        {
            if (info == null || !info.IsValidGameDir || string.IsNullOrEmpty(info.PluginsPath))
            {
                throw new InvalidOperationException("No valid game directory selected.");
            }
            if (GameScanner.IsTravellersRestRunning())
            {
                throw new InvalidOperationException("Close Travellers Rest before uninstalling mods.");
            }

            CreateBackupIfAnyExist(info.PluginsPath, info.BackupsPath);

            int removed = 0;
            for (int i = 0; i < GameScanner.AllMods.Length; i++)
            {
                string path = Path.Combine(info.PluginsPath, GameScanner.AllMods[i].DllName);
                if (File.Exists(path))
                {
                    File.Delete(path);
                    removed++;
                }
            }
            return removed;
        }

        public static int RestoreLatestBackup(GameInstallInfo info)
        {
            if (info == null || !info.IsValidGameDir)
            {
                throw new InvalidOperationException("No valid game directory selected.");
            }
            if (GameScanner.IsTravellersRestRunning())
            {
                throw new InvalidOperationException("Close Travellers Rest before restoring backup.");
            }

            string latestDir = GameScanner.FindLatestBackupDir(info.BackupsPath);
            if (string.IsNullOrEmpty(latestDir))
            {
                throw new InvalidOperationException("No backup found to restore.");
            }

            Directory.CreateDirectory(info.PluginsPath);
            int restored = 0;
            string[] files = Directory.GetFiles(latestDir, "TR*.dll");
            for (int i = 0; i < files.Length; i++)
            {
                string name = Path.GetFileName(files[i]);
                File.Copy(files[i], Path.Combine(info.PluginsPath, name), true);
                restored++;
            }
            return restored;
        }

        private static void CreateBackupIfAnyExist(string pluginsPath, string backupsRoot)
        {
            if (string.IsNullOrEmpty(pluginsPath) || !Directory.Exists(pluginsPath)) return;

            List<string> existing = new List<string>();
            for (int i = 0; i < GameScanner.AllMods.Length; i++)
            {
                string p = Path.Combine(pluginsPath, GameScanner.AllMods[i].DllName);
                if (File.Exists(p)) existing.Add(p);
            }
            if (existing.Count == 0) return;

            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string dir = Path.Combine(backupsRoot, "backup-" + stamp);
            Directory.CreateDirectory(dir);
            for (int i = 0; i < existing.Count; i++)
            {
                File.Copy(existing[i], Path.Combine(dir, Path.GetFileName(existing[i])), true);
            }
        }

        private static byte[] DownloadBytesWithProgress(string url, string label, Action<float, string> onProgress)
        {
            if (onProgress != null) onProgress(0.05f, label);
            using (HttpResponseMessage resp = Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult())
            {
                resp.EnsureSuccessStatusCode();
                long totalBytes = resp.Content.Headers.ContentLength.HasValue ? resp.Content.Headers.ContentLength.Value : -1L;

                using (Stream src = resp.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                using (MemoryStream dst = new MemoryStream())
                {
                    byte[] chunk = new byte[16384];
                    long copied = 0;
                    int n;
                    while ((n = src.Read(chunk, 0, chunk.Length)) > 0)
                    {
                        dst.Write(chunk, 0, n);
                        copied += n;
                        if (onProgress != null)
                        {
                            float frac = totalBytes > 0 ? Math.Min(0.8f, 0.05f + 0.75f * ((float)copied / totalBytes)) : 0.45f;
                            onProgress(frac, label + " (" + (copied / 1024) + " KB)");
                        }
                    }
                    return dst.ToArray();
                }
            }
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null) return val.ToString();
            return string.Empty;
        }
    }
}
