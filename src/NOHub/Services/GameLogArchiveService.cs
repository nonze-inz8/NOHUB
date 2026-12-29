using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NOHub.Services
{
    public sealed class ArchivedLogEntry
    {
        public string Id { get; set; } = "";
        public string ArchivedFileName { get; set; } = "";
        public string OriginalName { get; set; } = "";
        public string SourceType { get; set; } = "BepInEx"; // "BepInEx" or "Unity"
        public string ProfileName { get; set; } = "Default";
        public DateTime CapturedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime FileLastWriteUtc { get; set; } = DateTime.UtcNow;
        public long SizeBytes { get; set; }
        public string Sha256 { get; set; } = "";
        public int PluginCount { get; set; }
        public List<string> Plugins { get; set; } = new();
        public int ErrorCount { get; set; }
        public int VersionMismatchCount { get; set; }
        public List<string> MismatchSummary { get; set; } = new();
    }

    public static class GameLogArchiveService
    {
        private const int MaxArchivedLogs = 60;
        private const int MaxDisplayBytes = 2 * 1024 * 1024;
        private static readonly object SyncLock = new();

        private static readonly Regex PluginLoadRegex = new(
            @"Loading\s+\[([^\]]+)\]",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex ErrorLineRegex = new(
            @"\[Error\s*:|\bNullReferenceException\b|\bMissingMethodException\b|\bTypeLoadException\b|\bFileNotFoundException\b|\bUnhandled exception\b|\bException:\s",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex MismatchLineRegex = new(
            @"version\s+mismatch|could\s+not\s+load|MissingMethodException|MissingFieldException|\bincompatible\b|requires\s+.+version|dependency\s+.*not\s+found|missing\s+dependency",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static string LogsDir
        {
            get
            {
                string dir = Path.Combine(ModInstallService.AppDataDir, "logs");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
        }

        private static string IndexPath => Path.Combine(LogsDir, "index.json");

        public static string GetArchivedFilePath(ArchivedLogEntry entry)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.ArchivedFileName)) return "";
            return Path.Combine(LogsDir, Path.GetFileName(entry.ArchivedFileName));
        }

        public static List<ArchivedLogEntry> LoadIndex()
        {
            lock (SyncLock)
            {
                try
                {
                    if (!File.Exists(IndexPath)) return new List<ArchivedLogEntry>();
                    string json = File.ReadAllText(IndexPath, Encoding.UTF8);
                    var list = JsonSerializer.Deserialize<List<ArchivedLogEntry>>(json) ?? new List<ArchivedLogEntry>();
                    return list
                        .Where(e => !string.IsNullOrWhiteSpace(e.ArchivedFileName) && File.Exists(GetArchivedFilePath(e)))
                        .OrderByDescending(e => e.FileLastWriteUtc)
                        .ThenByDescending(e => e.CapturedAtUtc)
                        .ToList();
                }
                catch
                {
                    return new List<ArchivedLogEntry>();
                }
            }
        }

        private static void SaveIndex(List<ArchivedLogEntry> entries)
        {
            try
            {
                string json = JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true });
                string tmp = IndexPath + ".tmp";
                File.WriteAllText(tmp, json, Encoding.UTF8);
                File.Move(tmp, IndexPath, overwrite: true);
            }
            catch { }
        }

        public static (int AddedCount, List<ArchivedLogEntry> AllEntries) CollectLogs(string gameDir, string profileName)
        {
            string safeProfile = string.IsNullOrWhiteSpace(profileName) ? "Default" : profileName.Trim();
            var candidates = new List<(string Path, string SourceType)>();

            if (!string.IsNullOrWhiteSpace(gameDir) && Directory.Exists(gameDir))
            {
                candidates.Add((Path.Combine(gameDir, "BepInEx", "LogOutput.log"), "BepInEx"));
                candidates.Add((Path.Combine(gameDir, "BepInEx", "ErrorLog.log"), "BepInEx"));
            }

            try
            {
                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrWhiteSpace(userProfile))
                {
                    string unityDir = Path.Combine(userProfile, "AppData", "LocalLow", "Shockfront", "NuclearOption");
                    candidates.Add((Path.Combine(unityDir, "Player.log"), "Unity"));
                    candidates.Add((Path.Combine(unityDir, "Player-prev.log"), "Unity"));
                }
            }
            catch { }

            lock (SyncLock)
            {
                var entries = LoadIndex();
                int added = 0;

                foreach (var (path, sourceType) in candidates)
                {
                    try
                    {
                        if (!File.Exists(path)) continue;
                        byte[] bytes;
                        DateTime lastWriteUtc;
                        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        {
                            if (fs.Length == 0) continue;
                            lastWriteUtc = File.GetLastWriteTimeUtc(path);
                            using var ms = new MemoryStream();
                            fs.CopyTo(ms);
                            bytes = ms.ToArray();
                        }

                        if (bytes.Length == 0) continue;
                        string sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                        string origName = Path.GetFileName(path);

                        bool exists = entries.Any(e =>
                            string.Equals(e.Sha256, sha, StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(e.OriginalName, origName, StringComparison.OrdinalIgnoreCase));
                        if (exists) continue;

                        string slug = SanitizeSlug(safeProfile);
                        string stamp = lastWriteUtc.ToLocalTime().ToString("yyyyMMdd_HHmmss");
                        string archivedName = $"{stamp}_{slug}_{origName}";
                        string destPath = Path.Combine(LogsDir, archivedName);
                        int suffix = 1;
                        while (File.Exists(destPath))
                        {
                            archivedName = $"{stamp}_{slug}_{suffix}_{origName}";
                            destPath = Path.Combine(LogsDir, archivedName);
                            suffix++;
                        }

                        File.WriteAllBytes(destPath, bytes);

                        string text = Encoding.UTF8.GetString(bytes);
                        var (plugins, errCount, mismatches) = AnalyzeLogText(text);

                        var entry = new ArchivedLogEntry
                        {
                            Id = Guid.NewGuid().ToString("N")[..12],
                            ArchivedFileName = archivedName,
                            OriginalName = origName,
                            SourceType = sourceType,
                            ProfileName = safeProfile,
                            CapturedAtUtc = DateTime.UtcNow,
                            FileLastWriteUtc = lastWriteUtc,
                            SizeBytes = bytes.LongLength,
                            Sha256 = sha,
                            PluginCount = plugins.Count,
                            Plugins = plugins,
                            ErrorCount = errCount,
                            VersionMismatchCount = mismatches.Count,
                            MismatchSummary = mismatches.Take(6).ToList()
                        };

                        entries.Insert(0, entry);
                        added++;
                    }
                    catch { }
                }

                // Prune oldest entries beyond MaxArchivedLogs
                entries = entries
                    .OrderByDescending(e => e.FileLastWriteUtc)
                    .ThenByDescending(e => e.CapturedAtUtc)
                    .ToList();

                if (entries.Count > MaxArchivedLogs)
                {
                    var toRemove = entries.Skip(MaxArchivedLogs).ToList();
                    foreach (var old in toRemove)
                    {
                        try
                        {
                            string oldPath = GetArchivedFilePath(old);
                            if (File.Exists(oldPath)) File.Delete(oldPath);
                        }
                        catch { }
                    }
                    entries = entries.Take(MaxArchivedLogs).ToList();
                }

                if (added > 0) SaveIndex(entries);
                return (added, entries);
            }
        }

        private static (List<string> Plugins, int ErrorCount, List<string> Mismatches) AnalyzeLogText(string text)
        {
            var plugins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var mismatches = new List<string>();
            int errCount = 0;

            using var reader = new StringReader(text ?? "");
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Length == 0) continue;

                var pm = PluginLoadRegex.Match(line);
                if (pm.Success)
                {
                    string name = pm.Groups[1].Value.Trim();
                    if (!string.IsNullOrEmpty(name)) plugins.Add(name);
                }

                if (ErrorLineRegex.IsMatch(line))
                    errCount++;

                if (MismatchLineRegex.IsMatch(line))
                {
                    string trimmed = line.Trim();
                    if (trimmed.Length > 180) trimmed = trimmed[..177] + "…";
                    if (mismatches.Count < 25 && !mismatches.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                        mismatches.Add(trimmed);
                }
            }

            return (plugins.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList(), errCount, mismatches);
        }

        public static string ReadLogContent(ArchivedLogEntry entry)
        {
            string path = GetArchivedFilePath(entry);
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return "(Log file not found in archive.)";

            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                long len = fs.Length;
                if (len <= MaxDisplayBytes)
                {
                    using var sr = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                    return sr.ReadToEnd();
                }

                byte[] buf = new byte[MaxDisplayBytes];
                int read = fs.Read(buf, 0, buf.Length);
                return Encoding.UTF8.GetString(buf, 0, read) +
                       $"\n\n--- Truncated (showing first 2 MB of {len / 1024.0 / 1024.0:0.0} MB). Click \"Open File\" to view the full log. ---";
            }
            catch (Exception ex)
            {
                return $"(Failed to read log: {ex.Message})";
            }
        }

        public static bool DeleteEntry(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            lock (SyncLock)
            {
                var entries = LoadIndex();
                var target = entries.FirstOrDefault(e => e.Id == id);
                if (target == null) return false;

                try
                {
                    string path = GetArchivedFilePath(target);
                    if (File.Exists(path)) File.Delete(path);
                }
                catch { }

                entries.Remove(target);
                SaveIndex(entries);
                return true;
            }
        }

        public static void OpenArchiveFolder()
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{LogsDir}\"") { UseShellExecute = true });
            }
            catch { }
        }

        public static void RevealInFolder(ArchivedLogEntry entry)
        {
            try
            {
                string path = GetArchivedFilePath(entry);
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
                else
                    OpenArchiveFolder();
            }
            catch { }
        }

        public static void OpenLogFile(ArchivedLogEntry entry)
        {
            try
            {
                string path = GetArchivedFilePath(entry);
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch { }
        }

        private static string SanitizeSlug(string input)
        {
            var sb = new StringBuilder();
            foreach (char ch in input ?? "Default")
            {
                if (char.IsLetterOrDigit(ch) || ch == '-' || ch == '_') sb.Append(ch);
                else if (char.IsWhiteSpace(ch)) sb.Append('-');
            }
            string s = sb.ToString().Trim('-', '_');
            if (string.IsNullOrEmpty(s)) s = "Default";
            return s.Length > 28 ? s[..28] : s;
        }
    }
}
