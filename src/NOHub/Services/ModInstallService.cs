using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.Win32;
using NOHub.Models;
using NOHub.Scanner;

namespace NOHub.Services
{
    public sealed class InstallResult
    {
        public bool Success { get; set; }
        public string Message { get; set; } = "";
        public ScanReport Report { get; set; }
        public bool CanOverrideSecurityBlock { get; set; }
    }

    public sealed class MergedModRecord
    {
        public string ModId { get; set; } = "";
        public RegistryMod Mod { get; set; }
        public ModStats Stats { get; set; } = new();
        public string SourceName { get; set; } = "";
        public List<string> SourceNames { get; set; } = new();
        public bool IsOfficial { get; set; }
        public bool HasSourceName(string name) =>
            string.IsNullOrWhiteSpace(name) ||
            (SourceNames != null && SourceNames.Contains(name, StringComparer.OrdinalIgnoreCase)) ||
            string.Equals(SourceName, name, StringComparison.OrdinalIgnoreCase);
    }

    public sealed class RepoFetchStatus
    {
        public string Url { get; set; } = "";
        public bool IsOnline { get; set; }
        public int ModCount { get; set; }
        public string Error { get; set; } = "";
    }

    public static class ModInstallService
    {
        public static Dictionary<string, RepoFetchStatus> LastRepoStatuses { get; } = new(StringComparer.OrdinalIgnoreCase);
        public static string OfficialNewsUrl = "https://raw.githubusercontent.com/nonze-inz8/NOHUB/main/registry/news.json";
        public const string OfficialRevokedUrl = "https://raw.githubusercontent.com/nonze-inz8/NOHUB/main/registry/revoked.json";

        public sealed class RevokedEntry
        {
            [JsonPropertyName("sha256")] public string Sha256 { get; set; } = "";
            [JsonPropertyName("mod_id")] public string ModId { get; set; } = "";
            [JsonPropertyName("name")] public string Name { get; set; } = "";
            [JsonPropertyName("version")] public string Version { get; set; } = "";
            [JsonPropertyName("reason")] public string Reason { get; set; } = "";
            [JsonPropertyName("revoked_at")] public string RevokedAt { get; set; } = "";
            [JsonPropertyName("severity")] public string Severity { get; set; } = "";
        }

        public sealed class RevokedManifest
        {
            [JsonPropertyName("issued_at")] public string IssuedAt { get; set; } = "";
            [JsonPropertyName("expires_at")] public string ExpiresAt { get; set; } = "";
            [JsonPropertyName("signature")] public string Signature { get; set; } = "";
            [JsonPropertyName("entries")] public List<RevokedEntry> Entries { get; set; } = new();
        }

        /// <summary>
        /// Produces compact canonical JSON with sorted object keys matching Python's
        /// json.dumps(obj, sort_keys=True, separators=(",", ":")).
        /// </summary>
        private static void WriteCanonicalJson(Utf8JsonWriter w, JsonElement el)
        {
            switch (el.ValueKind)
            {
                case JsonValueKind.Object:
                    w.WriteStartObject();
                    foreach (var prop in el.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                    {
                        w.WritePropertyName(prop.Name);
                        WriteCanonicalJson(w, prop.Value);
                    }
                    w.WriteEndObject();
                    break;
                case JsonValueKind.Array:
                    w.WriteStartArray();
                    foreach (var item in el.EnumerateArray())
                        WriteCanonicalJson(w, item);
                    w.WriteEndArray();
                    break;
                default:
                    el.WriteTo(w);
                    break;
            }
        }

        private static byte[] BuildCanonicalRevokedPayload(JsonElement root)
        {
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                w.WriteStartObject();
                w.WritePropertyName("entries");
                if (root.TryGetProperty("entries", out var ent))
                    WriteCanonicalJson(w, ent);
                else
                    w.WriteRawValue("[]");
                w.WriteString("expires_at", root.TryGetProperty("expires_at", out var ep) ? ep.GetString() ?? "" : "");
                w.WriteString("issued_at", root.TryGetProperty("issued_at", out var ip) ? ip.GetString() ?? "" : "");
                w.WriteEndObject();
            }
            return ms.ToArray();
        }

        public static void WriteAllTextAtomic(string path, string content)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            File.WriteAllText(tmp, content);
            File.Move(tmp, path, overwrite: true);
        }

        public static bool OpenSafeHttpsUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
            if (!uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)) return false;
            try
            {
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// Module 2.3: Downloads signed registry/revoked.json, verifies Ed25519 signature,
        /// and automatically disables any installed mod matching a malicious SHA-256 entry.
        /// </summary>
        public static async Task<List<RevokedEntry>> FetchAndEnforceRevokedAsync(string gameDir)
        {
            var matched = new List<RevokedEntry>();
            try
            {
                string json = await Http.GetStringAsync(OfficialRevokedUrl);
                var doc = JsonSerializer.Deserialize<RevokedManifest>(json, JsonOpts);
                if (doc?.Entries == null || doc.Entries.Count == 0) return matched;

                // Fail-closed Ed25519 signature + expiry check (always required)
                if (string.IsNullOrWhiteSpace(doc.Signature)) return matched;
                if (!DateTimeOffset.TryParse(doc.ExpiresAt, out var expDt) || expDt.ToUniversalTime() < DateTimeOffset.UtcNow)
                    return matched;

                using (var jdoc = JsonDocument.Parse(json))
                {
                    byte[] pubKey = Convert.FromBase64String(OfficialEd25519PublicKeyBase64);
                    byte[] sig = Convert.FromBase64String(doc.Signature.Trim());
                    byte[] payload = BuildCanonicalRevokedPayload(jdoc.RootElement);
                    if (pubKey.Length != 32 || sig.Length != 64 || !Chaos.NaCl.Ed25519.Verify(sig, payload, pubKey))
                        return matched;
                }

                var malicious = doc.Entries
                    .Where(e => string.Equals(e.Severity, "malicious", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(e.Sha256))
                    .GroupBy(e => e.Sha256.ToLowerInvariant(), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
                if (malicious.Count == 0) return matched;

                var installed = LoadInstalled();
                foreach (var kv in installed.Mods.ToList())
                {
                    string h = (kv.Value.Sha256 ?? "").ToLowerInvariant();
                    if (!string.IsNullOrEmpty(h) && malicious.TryGetValue(h, out var rev))
                    {
                        if (!string.IsNullOrWhiteSpace(gameDir) && Directory.Exists(gameDir))
                            SetEnabled(kv.Key, false, gameDir, syncProfile: false);
                        matched.Add(rev);
                    }
                }
            }
            catch { }
            return matched;
        }
        private static readonly HttpClient Http = CreateHttp();
        private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

        private const int MaxRegistryJsonBytes = 5 * 1024 * 1024; // 5 MB safety limit per registry JSON

        private static readonly System.Text.RegularExpressions.Regex SafeModIdRegex = new(
            @"^[a-zA-Z0-9._-]{1,64}$",
            System.Text.RegularExpressions.RegexOptions.Compiled);

        // Allows 3-part SemVer (1.2.3) AND 4-part .NET versions (e.g. BepInEx 5.4.23.6)
        private static readonly System.Text.RegularExpressions.Regex SafeSemVerRegex = new(
            @"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(\.(0|[1-9]\d*))?(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$",
            System.Text.RegularExpressions.RegexOptions.Compiled);

        private static readonly System.Text.RegularExpressions.Regex Sha256HexRegex = new(
            @"^[a-fA-F0-9]{64}$",
            System.Text.RegularExpressions.RegexOptions.Compiled);

        // Public Ed25519 key (32 bytes, base64) matching GitHub Actions secret NOHUB_SIGNING_KEY.
        private const string OfficialEd25519PublicKeyBase64 = "tkHP34Ta7jHYOkiJI4ZSGdZKRWkqdEgo/wlPzNxb5WM=";

        public static bool VerifyOfficialSignature(string modId, string versionKey, string sha256, string downloadUrl, string signatureBase64)
        {
            if (string.IsNullOrWhiteSpace(signatureBase64)) return false;
            try
            {
                byte[] pubKey = Convert.FromBase64String(OfficialEd25519PublicKeyBase64);
                byte[] sig = Convert.FromBase64String(signatureBase64.Trim());
                if (pubKey.Length != 32 || sig.Length != 64) return false;
                byte[] payload = System.Text.Encoding.UTF8.GetBytes($"{modId}|{versionKey}|{(sha256 ?? "").ToLowerInvariant()}|{downloadUrl}");
                return Chaos.NaCl.Ed25519.Verify(sig, payload, pubKey);
            }
            catch
            {
                return false;
            }
        }

        // Hardcoded official SHA-256 pins for Core runtimes — third-party registries can NEVER spoof is_core.
        private static readonly IReadOnlyDictionary<string, string> OfficialCoreSha256Pins =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["bepinex@5.4.23.6"] = "6c57a714a892efb4e9e1fef63d608a3391f30ec984031c465404e4ee381a0755",
                ["blueprinter@2.2.2"] = "565f76e22aa4284bb5e6b463be3601660a9ae6976a5658e5418e3ef3fec84945"
            };

        public static bool IsValidModId(string modId) =>
            !string.IsNullOrWhiteSpace(modId) &&
            !modId.Contains("..") && !modId.Contains('/') && !modId.Contains('\\') && !modId.Contains(':') &&
            SafeModIdRegex.IsMatch(modId);

        public static bool IsValidVersionKey(string versionKey) =>
            !string.IsNullOrWhiteSpace(versionKey) &&
            !versionKey.Contains("..") && !versionKey.Contains('/') && !versionKey.Contains('\\') && !versionKey.Contains(':') &&
            SafeSemVerRegex.IsMatch(versionKey);

        public static bool IsValidSha256(string hash) =>
            !string.IsNullOrWhiteSpace(hash) && Sha256HexRegex.IsMatch(hash.Trim());

        private static bool IsPathInsideRoot(string rootDir, string candidatePath, out string fullCandidate)
        {
            string fullRoot = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                              + Path.DirectorySeparatorChar;
            fullCandidate = Path.GetFullPath(candidatePath);
            return fullCandidate.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
        }

        private static HttpClient CreateHttp()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("NOHub/0.9.0");
            return c;
        }

        public static string ExeDir =>
            Path.GetDirectoryName(Environment.ProcessPath) ?? AppDomain.CurrentDomain.BaseDirectory;

        public static string AppDataDir => Path.Combine(ExeDir, "data");

        public static string ConfigPath => Path.Combine(AppDataDir, "config.json");
        public static string InstalledPath => Path.Combine(AppDataDir, "installed.json");
        public static string ProfilesPath => Path.Combine(AppDataDir, "profiles.json");
        public static string NewsReadPath => Path.Combine(AppDataDir, "news_read.json");

        public static HashSet<string> LoadReadNewsKeys()
        {
            try
            {
                if (File.Exists(NewsReadPath))
                {
                    var list = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(NewsReadPath), JsonOpts);
                    if (list != null) return new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
                }
            }
            catch { }
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        public static void MarkNewsRead(IEnumerable<string> keys)
        {
            if (keys == null) return;
            try
            {
                var set = LoadReadNewsKeys();
                bool changed = false;
                foreach (var k in keys)
                {
                    if (!string.IsNullOrWhiteSpace(k) && set.Add(k))
                        changed = true;
                }
                if (changed)
                {
                    Directory.CreateDirectory(AppDataDir);
                    File.WriteAllText(NewsReadPath, JsonSerializer.Serialize(set.Take(500).ToList(), JsonOpts));
                }
            }
            catch { }
        }

        public static HubConfig LoadConfig()
        {
            HubConfig cfg = null;
            try
            {
                if (File.Exists(ConfigPath))
                    cfg = JsonSerializer.Deserialize<HubConfig>(File.ReadAllText(ConfigPath), JsonOpts);
            }
            catch { }

            cfg ??= new HubConfig { GameDir = DetectGameDir() };
            if (string.IsNullOrWhiteSpace(cfg.GameDir))
                cfg.GameDir = DetectGameDir();
            cfg.EnsureDefaultRepository();
            return cfg;
        }

        public static void SaveConfig(HubConfig cfg)
        {
            try
            {
                WriteAllTextAtomic(ConfigPath, JsonSerializer.Serialize(cfg, JsonOpts));
            }
            catch { }
        }

        public static InstalledManifest LoadInstalled()
        {
            try
            {
                if (File.Exists(InstalledPath))
                    return JsonSerializer.Deserialize<InstalledManifest>(File.ReadAllText(InstalledPath), JsonOpts) ?? new InstalledManifest();
            }
            catch { }
            return new InstalledManifest();
        }

        public static void SaveInstalled(InstalledManifest manifest)
        {
            try
            {
                WriteAllTextAtomic(InstalledPath, JsonSerializer.Serialize(manifest, JsonOpts));
            }
            catch { }
        }

        public static ProfilesStore LoadProfiles()
        {
            ProfilesStore store = null;
            try
            {
                if (File.Exists(ProfilesPath))
                    store = JsonSerializer.Deserialize<ProfilesStore>(File.ReadAllText(ProfilesPath), JsonOpts);
            }
            catch { }

            store ??= new ProfilesStore();
            store.Profiles ??= new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            store.ProfilesV2 ??= new Dictionary<string, ProfileDefinition>(StringComparer.OrdinalIgnoreCase);
            if (store.Profiles.Count == 0 && store.ProfilesV2.Count == 0)
            {
                store.Profiles["Default"] = new List<string>();
                store.ProfilesV2["Default"] = new ProfileDefinition { Name = "Default", UpdatedAtUtc = DateTime.UtcNow };
                store.ActiveProfile = "Default";
                SaveProfiles(store);
            }
            else if (string.IsNullOrWhiteSpace(store.ActiveProfile) ||
                     (!store.ProfilesV2.ContainsKey(store.ActiveProfile) && !store.Profiles.ContainsKey(store.ActiveProfile)))
            {
                store.ActiveProfile = store.ProfilesV2.Keys.FirstOrDefault() ?? store.Profiles.Keys.First();
            }
            return store;
        }

        public static void SaveProfiles(ProfilesStore store)
        {
            try
            {
                WriteAllTextAtomic(ProfilesPath, JsonSerializer.Serialize(store, JsonOpts));
            }
            catch { }
        }

        public static void SyncActiveProfileToggle(string modId, bool enabled)
        {
            var store = LoadProfiles();
            string active = store.ActiveProfile;

            // Update legacy enabled-ID list for active profile
            if (!store.Profiles.TryGetValue(active, out var list))
            {
                list = new List<string>();
                store.Profiles[active] = list;
            }
            list.RemoveAll(x => string.Equals(x, modId, StringComparison.OrdinalIgnoreCase));
            if (enabled) list.Add(modId);

            // Update ProfilesV2 snapshot for active profile immediately
            if (!store.ProfilesV2.TryGetValue(active, out var activeDef))
            {
                activeDef = new ProfileDefinition { Name = active, UpdatedAtUtc = DateTime.UtcNow, Mods = new List<ProfileModRecord>() };
                store.ProfilesV2[active] = activeDef;
            }
            activeDef.Mods ??= new List<ProfileModRecord>();
            var existingRec = activeDef.Mods.FirstOrDefault(r => string.Equals(r.ModId, modId, StringComparison.OrdinalIgnoreCase));
            if (existingRec != null)
            {
                existingRec.IsEnabled = enabled;
            }
            else
            {
                activeDef.Mods.Add(new ProfileModRecord
                {
                    ModId = modId,
                    IsEnabled = enabled,
                    IsCore = string.Equals(modId, "bepinex", StringComparison.OrdinalIgnoreCase) || string.Equals(modId, "blueprinter", StringComparison.OrdinalIgnoreCase)
                });
            }
            activeDef.UpdatedAtUtc = DateTime.UtcNow;

            // When enabling/installing a mod in the active profile, explicitly disable it in OTHER profiles if not tracked yet
            if (enabled)
            {
                bool isCore = string.Equals(modId, "bepinex", StringComparison.OrdinalIgnoreCase) || string.Equals(modId, "blueprinter", StringComparison.OrdinalIgnoreCase);
                if (!isCore)
                {
                    foreach (var (otherName, otherDef) in store.ProfilesV2)
                    {
                        if (string.Equals(otherName, active, StringComparison.OrdinalIgnoreCase)) continue;
                        otherDef.Mods ??= new List<ProfileModRecord>();
                        if (!otherDef.Mods.Any(r => string.Equals(r.ModId, modId, StringComparison.OrdinalIgnoreCase)))
                        {
                            otherDef.Mods.Add(new ProfileModRecord { ModId = modId, IsEnabled = false, IsCore = false });
                        }
                    }
                    foreach (var (otherName, otherList) in store.Profiles)
                    {
                        if (string.Equals(otherName, active, StringComparison.OrdinalIgnoreCase)) continue;
                        // Leave existing explicitly-enabled entries alone; do not add the new mod
                    }
                }
            }

            SaveProfiles(store);
        }

        public static void EnsureDefaultProfileInitialized(string gameDir, List<MergedModRecord> catalog = null)
        {
            var store = LoadProfiles();
            EnsureAllProfilesMigrated(store, gameDir, catalog);
            string active = store.ActiveProfile;
            if (!store.ProfilesV2.TryGetValue(active, out var def) || def.Mods == null || def.Mods.Count == 0)
            {
                SaveProfileSnapshot(active, gameDir, catalog);
            }
            else
            {
                // Restore saved profile state on launch WITHOUT auto-disabling unmanaged/manual mods
                ApplyProfile(active, gameDir, disableUnmanaged: false, reason: "StartupRestore");
            }
        }

        private static void EnsureAllProfilesMigrated(ProfilesStore store, string gameDir, List<MergedModRecord> catalog = null)
        {
            bool changed = false;
            var allInstalled = GetAllInstalledIncludingGameScan(gameDir);

            // Ensure "Default" always has a full ProfilesV2 snapshot
            if (!store.ProfilesV2.ContainsKey("Default"))
            {
                var records = new List<ProfileModRecord>();
                foreach (var entry in allInstalled.OrderByDescending(m => m.IsCore).ThenBy(m => m.Name))
                {
                    string relFile = entry.Files?.FirstOrDefault() ?? "";
                    if (relFile.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                        relFile = relFile[..^".disabled".Length];
                    string absPath = (!string.IsNullOrWhiteSpace(gameDir) && !string.IsNullOrWhiteSpace(relFile))
                        ? Path.Combine(gameDir, relFile) : relFile;
                    string coreType = entry.IsCore
                        ? (entry.ModId.Equals("bepinex", StringComparison.OrdinalIgnoreCase) ? "bepinex"
                          : entry.ModId.Equals("blueprinter", StringComparison.OrdinalIgnoreCase) ? "blueprinter" : "") : "";
                    records.Add(new ProfileModRecord
                    {
                        ModId = entry.ModId,
                        Name = entry.Name,
                        Version = entry.Version,
                        IsEnabled = true,
                        IsCore = entry.IsCore,
                        CoreType = coreType,
                        FilePath = absPath
                    });
                }
                store.ProfilesV2["Default"] = new ProfileDefinition
                {
                    Name = "Default",
                    UpdatedAtUtc = DateTime.UtcNow,
                    Mods = records
                };
                store.Profiles["Default"] = records.Select(r => r.ModId).ToList();
                changed = true;
            }

            // Migrate any other legacy Profiles entries missing from ProfilesV2
            foreach (var (pName, legacyIds) in store.Profiles.ToList())
            {
                if (store.ProfilesV2.ContainsKey(pName)) continue;
                var enabledSet = new HashSet<string>(legacyIds ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
                var records = new List<ProfileModRecord>();
                foreach (var entry in allInstalled.OrderByDescending(m => m.IsCore).ThenBy(m => m.Name))
                {
                    string relFile = entry.Files?.FirstOrDefault() ?? "";
                    string absPath = (!string.IsNullOrWhiteSpace(gameDir) && !string.IsNullOrWhiteSpace(relFile))
                        ? Path.Combine(gameDir, relFile) : relFile;
                    records.Add(new ProfileModRecord
                    {
                        ModId = entry.ModId,
                        Name = entry.Name,
                        Version = entry.Version,
                        IsEnabled = entry.IsCore || enabledSet.Contains(entry.ModId),
                        IsCore = entry.IsCore,
                        FilePath = absPath
                    });
                }
                store.ProfilesV2[pName] = new ProfileDefinition
                {
                    Name = pName,
                    UpdatedAtUtc = DateTime.UtcNow,
                    Mods = records
                };
                changed = true;
            }

            if (changed) SaveProfiles(store);
        }

        public static void SaveProfileSnapshot(string profileName, string gameDir, List<MergedModRecord> catalog = null)
        {
            if (string.IsNullOrWhiteSpace(profileName)) return;
            var store = LoadProfiles();
            var all = GetAllInstalledIncludingGameScan(gameDir);
            var records = new List<ProfileModRecord>();

            foreach (var entry in all.OrderByDescending(m => m.IsCore).ThenBy(m => m.Name))
            {
                string sourceUrl = "";
                if (!entry.IsDetectedExternal && !entry.IsLocal && catalog != null)
                {
                    var match = catalog.FirstOrDefault(c => string.Equals(c.ModId, entry.ModId, StringComparison.OrdinalIgnoreCase));
                    if (match?.Mod?.Versions != null)
                    {
                        if (match.Mod.Versions.TryGetValue(entry.Version ?? "", out var v))
                            sourceUrl = v.DownloadUrl ?? "";
                        else
                            sourceUrl = match.Mod.Versions.Values.FirstOrDefault()?.DownloadUrl ?? "";
                    }
                }

                string relFile = entry.Files?.FirstOrDefault() ?? "";
                string absPath = (!string.IsNullOrWhiteSpace(gameDir) && !string.IsNullOrWhiteSpace(relFile))
                    ? Path.Combine(gameDir, relFile)
                    : relFile;
                string coreType = entry.IsCore
                    ? (entry.ModId.Equals("bepinex", StringComparison.OrdinalIgnoreCase) ? "bepinex"
                      : entry.ModId.Equals("blueprinter", StringComparison.OrdinalIgnoreCase) ? "blueprinter" : "")
                    : "";

                records.Add(new ProfileModRecord
                {
                    ModId = entry.ModId,
                    Name = entry.Name,
                    Version = entry.Version,
                    IsEnabled = entry.IsEnabled,
                    IsCore = entry.IsCore,
                    CoreType = coreType,
                    SourceUrl = sourceUrl,
                    FilePath = absPath
                });
            }

            store.ProfilesV2[profileName] = new ProfileDefinition
            {
                Name = profileName,
                UpdatedAtUtc = DateTime.UtcNow,
                Mods = records
            };
            store.Profiles[profileName] = records.Where(r => r.IsEnabled).Select(r => r.ModId).ToList();
            store.ActiveProfile = profileName;
            SaveProfiles(store);
        }

        private static void LogFileAction(string action, string reason, string fromPath, string toPath)
        {
            try
            {
                string logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NOHub");
                Directory.CreateDirectory(logDir);
                string logPath = Path.Combine(logDir, "file_actions.log");
                string line = $"[{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z] {action} | reason={reason} | {fromPath} -> {toPath}{Environment.NewLine}";
                File.AppendAllText(logPath, line);
            }
            catch { }
        }

        public static List<InstalledModEntry> GetUnmanagedEnabledMods(string profileName, string gameDir)
        {
            var result = new List<InstalledModEntry>();
            if (string.IsNullOrWhiteSpace(gameDir)) return result;
            var store = LoadProfiles();
            var tracked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (store.ProfilesV2.TryGetValue(profileName, out var def) && def.Mods != null)
            {
                foreach (var r in def.Mods)
                    if (!string.IsNullOrWhiteSpace(r.ModId)) tracked.Add(r.ModId);
            }
            else if (store.Profiles.TryGetValue(profileName, out var legacyIds) && legacyIds != null)
            {
                foreach (var id in legacyIds)
                    if (!string.IsNullOrWhiteSpace(id)) tracked.Add(id);
            }

            foreach (var entry in GetAllInstalledIncludingGameScan(gameDir))
            {
                if (!entry.IsCore && entry.IsEnabled && !tracked.Contains(entry.ModId))
                    result.Add(entry);
            }
            return result;
        }

        public static (int restored, int skippedDuplicates, int failed) RestoreDisabledMods(string gameDir)
        {
            int restored = 0, skipped = 0, failed = 0;
            if (string.IsNullOrWhiteSpace(gameDir)) return (0, 0, 0);
            string pluginsDir = Path.Combine(gameDir, "BepInEx", "plugins");
            if (!Directory.Exists(pluginsDir)) return (0, 0, 0);

            var files = Directory.EnumerateFiles(pluginsDir, "*", SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".dll.disabled", StringComparison.OrdinalIgnoreCase)
                         || f.EndsWith(".nobp.disabled", StringComparison.OrdinalIgnoreCase))
                .ToList();

            foreach (var disabled in files)
            {
                try
                {
                    string target = disabled[..^".disabled".Length];
                    if (File.Exists(target))
                    {
                        skipped++;
                        continue;
                    }
                    File.Move(disabled, target, false);
                    LogFileAction("RESTORE", "UserRestoreDisabled", disabled, target);
                    restored++;
                }
                catch
                {
                    failed++;
                }
            }

            if (restored > 0)
            {
                var manifest = LoadInstalled();
                bool changed = false;
                foreach (var entry in manifest.Mods.Values)
                {
                    for (int i = 0; i < entry.Files.Count; i++)
                    {
                        if (entry.Files[i].EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                        {
                            string candidate = entry.Files[i][..^".disabled".Length];
                            if (File.Exists(Path.Combine(gameDir, candidate)))
                            {
                                entry.Files[i] = candidate;
                                entry.IsEnabled = true;
                                changed = true;
                            }
                        }
                    }
                }
                if (changed) SaveInstalled(manifest);
            }
            return (restored, skipped, failed);
        }

        public static void SetEntryEnabled(InstalledModEntry entry, bool enable, string gameDir, string reason = "SetEntryEnabled")
        {
            if (entry == null || string.IsNullOrWhiteSpace(gameDir)) return;
            if (entry.IsCore)
            {
                string ct = entry.ModId.Equals("bepinex", StringComparison.OrdinalIgnoreCase) ? "bepinex"
                          : entry.ModId.Equals("blueprinter", StringComparison.OrdinalIgnoreCase) ? "blueprinter" : "";
                SetCoreEnabled(ct, enable, gameDir);
                entry.IsEnabled = enable;
                return;
            }
            if (entry.IsDetectedExternal || entry.ModId.StartsWith("ext:", StringComparison.OrdinalIgnoreCase))
            {
                for (int i = 0; i < entry.Files.Count; i++)
                {
                    string abs = Path.Combine(gameDir, entry.Files[i]);
                    try
                    {
                        if (enable && abs.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                        {
                            string next = abs[..^".disabled".Length];
                            if (File.Exists(abs))
                            {
                                File.Move(abs, next, true);
                                LogFileAction("ENABLE_EXT", reason, abs, next);
                            }
                            entry.Files[i] = Path.GetRelativePath(gameDir, next);
                        }
                        else if (!enable && (abs.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || abs.EndsWith(".nobp", StringComparison.OrdinalIgnoreCase)))
                        {
                            string next = abs + ".disabled";
                            if (File.Exists(abs))
                            {
                                File.Move(abs, next, true);
                                LogFileAction("DISABLE_EXT", reason, abs, next);
                            }
                            entry.Files[i] = Path.GetRelativePath(gameDir, next);
                        }
                    }
                    catch { }
                }
                entry.IsEnabled = enable;
                return;
            }
            SetEnabled(entry.ModId, enable, gameDir, syncProfile: false, reason: reason);
            entry.IsEnabled = enable;
        }

        public static void ApplyProfile(string profileName, string gameDir, bool disableUnmanaged = false, string reason = "ApplyProfile")
        {
            var store = LoadProfiles();
            if (!store.ProfilesV2.TryGetValue(profileName, out var def))
            {
                if (!store.Profiles.TryGetValue(profileName, out var legacyIds)) return;
                def = new ProfileDefinition
                {
                    Name = profileName,
                    Mods = legacyIds.Select(id => new ProfileModRecord { ModId = id, IsEnabled = true }).ToList()
                };
            }

            store.ActiveProfile = profileName;
            SaveProfiles(store);

            var stateMap = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in def.Mods ?? new List<ProfileModRecord>())
            {
                if (!string.IsNullOrWhiteSpace(r.ModId))
                    stateMap[r.ModId] = r.IsEnabled;
            }

            var currentAll = GetAllInstalledIncludingGameScan(gameDir);
            foreach (var entry in currentAll)
            {
                if (stateMap.TryGetValue(entry.ModId, out bool savedState))
                {
                    if (entry.IsEnabled != savedState)
                        SetEntryEnabled(entry, savedState, gameDir, reason: $"{reason}:{profileName}");
                }
                else if (entry.IsCore)
                {
                    if (!entry.IsEnabled)
                        SetEntryEnabled(entry, true, gameDir, reason: $"{reason}:EnsureCore");
                }
                else if (disableUnmanaged && entry.IsEnabled)
                {
                    // ONLY disable unmanaged/manual mods when user explicitly confirmed it!
                    SetEntryEnabled(entry, false, gameDir, reason: $"{reason}:UserConfirmedDisableUnmanaged");
                }
                // Unmanaged/manual mods stay untouched and enabled by default!
            }
        }

        public static string DetectGameDir()
        {
            string[] candidates =
            {
                @"D:\Steam\steamapps\common\Nuclear Option",
                @"C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option",
                @"C:\SteamLibrary\steamapps\common\Nuclear Option",
                @"D:\SteamLibrary\steamapps\common\Nuclear Option",
                @"E:\SteamLibrary\steamapps\common\Nuclear Option"
            };
            foreach (var c in candidates)
                if (File.Exists(Path.Combine(c, "NuclearOption.exe"))) return c;

            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam");
                if (key?.GetValue("InstallPath") is string steam)
                {
                    string p = Path.Combine(steam, "steamapps", "common", "Nuclear Option");
                    if (File.Exists(Path.Combine(p, "NuclearOption.exe"))) return p;
                }
            }
            catch { }
            return "";
        }

        public static bool HasGameExe(string gameDir) =>
            !string.IsNullOrEmpty(gameDir) && File.Exists(Path.Combine(gameDir, "NuclearOption.exe"));

        public static bool HasBepInEx(string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir)) return false;
            string coreDir = Path.Combine(gameDir, "BepInEx", "core");
            return File.Exists(Path.Combine(coreDir, "BepInEx.Preloader.dll")) ||
                   File.Exists(Path.Combine(coreDir, "BepInEx.Preloader.Core.dll")) ||
                   File.Exists(Path.Combine(coreDir, "BepInEx.dll"));
        }

        public static string GetBepInExVersion(string gameDir)
        {
            if (!HasBepInEx(gameDir)) return null;
            try
            {
                string dll = Path.Combine(gameDir, "BepInEx", "core", "BepInEx.Preloader.dll");
                string fv = FileVersionInfo.GetVersionInfo(dll).FileVersion;
                if (!string.IsNullOrWhiteSpace(fv)) return fv.Trim();
            }
            catch { }
            return "5.4.23.6";
        }

        public static bool HasBlueprinter(string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir)) return false;
            string bp = Path.Combine(gameDir, "BepInEx", "plugins", "com.nikkorap.blueprinter");
            return Directory.Exists(bp) &&
                   Directory.EnumerateFiles(bp).Any(f =>
                       f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                       f.EndsWith(".dll.disabled", StringComparison.OrdinalIgnoreCase));
        }

        public static bool IsCoreEnabled(string coreType, string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir)) return false;
            if (string.Equals(coreType, "bepinex", StringComparison.OrdinalIgnoreCase))
                return File.Exists(Path.Combine(gameDir, "winhttp.dll"));
            if (string.Equals(coreType, "blueprinter", StringComparison.OrdinalIgnoreCase))
            {
                string bp = Path.Combine(gameDir, "BepInEx", "plugins", "com.nikkorap.blueprinter");
                return Directory.Exists(bp) && Directory.EnumerateFiles(bp, "*.dll").Any();
            }
            return true;
        }

        public static void SetCoreEnabled(string coreType, bool enable, string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir)) return;
            try
            {
                if (string.Equals(coreType, "bepinex", StringComparison.OrdinalIgnoreCase))
                {
                    string active = Path.Combine(gameDir, "winhttp.dll");
                    string disabled = active + ".disabled";
                    if (enable && File.Exists(disabled)) File.Move(disabled, active, true);
                    else if (!enable && File.Exists(active)) File.Move(active, disabled, true);
                }
                else if (string.Equals(coreType, "blueprinter", StringComparison.OrdinalIgnoreCase))
                {
                    string bp = Path.Combine(gameDir, "BepInEx", "plugins", "com.nikkorap.blueprinter");
                    if (!Directory.Exists(bp)) return;
                    foreach (string f in Directory.EnumerateFiles(bp).ToList())
                    {
                        if (enable && f.EndsWith(".dll.disabled", StringComparison.OrdinalIgnoreCase))
                            File.Move(f, f[..^".disabled".Length], true);
                        else if (!enable && f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                            File.Move(f, f + ".disabled", true);
                    }
                }
            }
            catch { }
        }

        public static string GetBlueprinterVersion(string gameDir)
        {
            if (!HasBlueprinter(gameDir)) return null;
            try
            {
                string bp = Path.Combine(gameDir, "BepInEx", "plugins", "com.nikkorap.blueprinter");
                string dll = Directory.EnumerateFiles(bp)
                    .FirstOrDefault(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".dll.disabled", StringComparison.OrdinalIgnoreCase));
                if (dll != null)
                {
                    string fv = FileVersionInfo.GetVersionInfo(dll).FileVersion;
                    if (!string.IsNullOrWhiteSpace(fv) && fv != "0.0.0.0") return fv.Trim();
                    string fn = Path.GetFileNameWithoutExtension(dll.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase) ? dll[..^".disabled".Length] : dll);
                    int idx = fn.LastIndexOf('_');
                    if (idx >= 0 && idx < fn.Length - 1) return fn[(idx + 1)..];
                }
            }
            catch { }
            return "2.2.2";
        }

        public static void TryRepairBepInExLayout(string gameDir)
        {
            if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir)) return;
            try
            {
                string bepRoot = Path.Combine(gameDir, "BepInEx");
                string winhttpRoot = Path.Combine(gameDir, "winhttp.dll");
                string versionRoot = Path.Combine(gameDir, "version.dll");
                string doorstopRoot = Path.Combine(gameDir, "doorstop_config.ini");

                // 1. Rescue misplaced winhttp.dll / version.dll from inside BepInEx\ (e.g. extracted into plugins\)
                if (!File.Exists(winhttpRoot) && !File.Exists(versionRoot) && Directory.Exists(bepRoot))
                {
                    foreach (string name in new[] { "winhttp.dll", "version.dll" })
                    {
                        var found = Directory.EnumerateFiles(bepRoot, name, SearchOption.AllDirectories)
                            .FirstOrDefault(p => !p.Contains($"{Path.DirectorySeparatorChar}cache{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));
                        if (found != null)
                        {
                            string dest = Path.Combine(gameDir, name);
                            File.Copy(found, dest, overwrite: false);
                            LogFileAction("bepinex_repair", found, dest, "Moved/copied misplaced Doorstop proxy to game root");
                            try { File.Delete(found); } catch { }
                            break;
                        }
                    }
                }

                // 2. Rescue misplaced doorstop_config.ini from inside BepInEx\
                if (!File.Exists(doorstopRoot) && Directory.Exists(bepRoot))
                {
                    var foundIni = Directory.EnumerateFiles(bepRoot, "doorstop_config.ini", SearchOption.AllDirectories)
                        .FirstOrDefault();
                    if (foundIni != null)
                    {
                        File.Copy(foundIni, doorstopRoot, overwrite: false);
                        LogFileAction("bepinex_repair", foundIni, doorstopRoot, "Restored misplaced doorstop_config.ini to game root");
                        try { File.Delete(foundIni); } catch { }
                    }
                }

                // 3. Rescue nested BepInEx\plugins\BepInEx\core\ (user extracted BepInEx zip into plugins\)
                if (!HasBepInEx(gameDir) && Directory.Exists(Path.Combine(bepRoot, "plugins")))
                {
                    string nestedCore = Path.Combine(bepRoot, "plugins", "BepInEx", "core");
                    if (Directory.Exists(nestedCore) &&
                        File.Exists(Path.Combine(nestedCore, "BepInEx.Preloader.dll")))
                    {
                        string targetCore = Path.Combine(bepRoot, "core");
                        Directory.CreateDirectory(targetCore);
                        foreach (string srcFile in Directory.EnumerateFiles(nestedCore, "*", SearchOption.AllDirectories))
                        {
                            string rel = Path.GetRelativePath(nestedCore, srcFile);
                            string dstFile = Path.Combine(targetCore, rel);
                            Directory.CreateDirectory(Path.GetDirectoryName(dstFile)!);
                            File.Copy(srcFile, dstFile, overwrite: true);
                        }
                        LogFileAction("bepinex_repair", nestedCore, targetCore, "Copied nested BepInEx/core from plugins folder");
                    }
                }
            }
            catch { }
        }

        public static (bool Ok, string Message) LaunchGame(string gameDir, bool modded)
        {
            if (string.IsNullOrWhiteSpace(gameDir))
                return (false, "Game directory is not set. Configure it in Settings.");
            string exe = Path.Combine(gameDir, "NuclearOption.exe");
            if (!File.Exists(exe))
                return (false, $"NuclearOption.exe not found in {gameDir}");

            bool isSteamInstall = gameDir.Contains("steamapps", StringComparison.OrdinalIgnoreCase);

            try
            {
                string doorstopIni = Path.Combine(gameDir, "doorstop_config.ini");
                if (modded)
                {
                    // Auto-repair misplaced BepInEx/Doorstop files before failing
                    TryRepairBepInExLayout(gameDir);

                    bool hasCore = HasBepInEx(gameDir);
                    bool hasProxy =
                        File.Exists(Path.Combine(gameDir, "winhttp.dll")) ||
                        File.Exists(Path.Combine(gameDir, "version.dll"));

                    if (!hasCore)
                        return (false, "BepInEx core files were not found in BepInEx\\core\\. Install BepInEx from Catalog first.");

                    if (!hasProxy)
                        return (false, "BepInEx files were found, but Doorstop loader (winhttp.dll) is missing in the game root folder. Reinstall BepInEx from Catalog to restore winhttp.dll.");

                    if (!File.Exists(doorstopIni))
                    {
                        // Auto-repair missing doorstop_config.ini when BepInEx core + proxy are present
                        string targetRel = File.Exists(Path.Combine(gameDir, "BepInEx", "core", "BepInEx.Preloader.dll"))
                            ? @"BepInEx\core\BepInEx.Preloader.dll"
                            : @"BepInEx\core\BepInEx.Preloader.Core.dll";
                        File.WriteAllText(doorstopIni,
                            "[General]\r\nenabled = true\r\ntarget_assembly = " + targetRel + "\r\n");
                    }
                }

                // Toggle Doorstop directly in doorstop_config.ini (supports both v4 [General] and v3 [UnityDoorstop])
                if (File.Exists(doorstopIni))
                {
                    try
                    {
                        var lines = File.ReadAllLines(doorstopIni).ToList();
                        int targetSectionIdx = -1;
                        bool inTargetSection = false;
                        bool updatedEnabled = false;
                        bool updatedFile = false;
                        const string defaultTarget = @"BepInEx\core\BepInEx.Preloader.dll";

                        for (int i = 0; i < lines.Count; i++)
                        {
                            string t = lines[i].TrimStart('\uFEFF').Trim();
                            if (t.StartsWith('[') && t.EndsWith(']'))
                            {
                                inTargetSection =
                                    string.Equals(t, "[General]", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(t, "[UnityDoorstop]", StringComparison.OrdinalIgnoreCase);
                                if (inTargetSection && targetSectionIdx < 0)
                                    targetSectionIdx = i;
                                continue;
                            }
                            if (!inTargetSection) continue;

                            if (!updatedEnabled && System.Text.RegularExpressions.Regex.IsMatch(t, @"^enabled\s*=", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                            {
                                string desired = modded ? "enabled = true" : "enabled = false";
                                if (!string.Equals(lines[i], desired, StringComparison.Ordinal))
                                {
                                    lines[i] = desired;
                                    updatedFile = true;
                                }
                                updatedEnabled = true;
                            }
                            else if (modded && t.StartsWith("target_assembly", StringComparison.OrdinalIgnoreCase) && t.Contains('='))
                            {
                                int eq = t.IndexOf('=');
                                string val = t[(eq + 1)..].Trim().Trim('"');
                                string resolved = Path.IsPathRooted(val) ? val : Path.Combine(gameDir, val);
                                if (string.IsNullOrWhiteSpace(val) || !File.Exists(resolved))
                                {
                                    lines[i] = $"target_assembly = {defaultTarget}";
                                    updatedFile = true;
                                }
                            }
                        }

                        if (!updatedEnabled && targetSectionIdx >= 0)
                        {
                            lines.Insert(targetSectionIdx + 1, modded ? "enabled = true" : "enabled = false");
                            updatedFile = true;
                        }

                        if (updatedFile)
                            File.WriteAllLines(doorstopIni, lines);
                    }
                    catch { }
                }

                if (isSteamInstall)
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "steam://rungameid/2168680",
                        UseShellExecute = true
                    });
                    return (true, modded ? "Launching Nuclear Option (Modded) via Steam..." : "Launching Nuclear Option (Vanilla) via Steam...");
                }

                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = modded ? "--doorstop-enabled true" : "--doorstop-enabled false",
                    WorkingDirectory = gameDir,
                    UseShellExecute = false
                };
                psi.Environment["SteamAppId"] = "2168680";
                psi.Environment["SteamGameId"] = "2168680";
                Process.Start(psi);
                return (true, modded ? "Launching Nuclear Option (Modded)..." : "Launching Nuclear Option (Vanilla)...");
            }
            catch (Exception ex)
            {
                return (false, $"Launch failed: {ex.Message}");
            }
        }

        private static async Task<string> GetStringNoCacheAsync(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                !uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ||
                !string.IsNullOrEmpty(uri.UserInfo))
                throw new InvalidOperationException("Registry URL must be HTTPS without userinfo.");

            string sep = url.Contains('?') ? "&" : "?";
            string busted = $"{url}{sep}t={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
            using var req = new HttpRequestMessage(HttpMethod.Get, busted);
            req.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true, NoStore = true };
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
            resp.EnsureSuccessStatusCode();
            if (resp.Content.Headers.ContentLength is > MaxRegistryJsonBytes)
                throw new InvalidOperationException("Registry JSON exceeds 5 MB limit.");
            byte[] buf = await resp.Content.ReadAsByteArrayAsync();
            if (buf.Length > MaxRegistryJsonBytes)
                throw new InvalidOperationException("Registry JSON exceeds 5 MB limit.");
            return System.Text.Encoding.UTF8.GetString(buf);
        }

        public static (bool IsInstalled, bool HasUpdate, string InstalledVersion) GetInstallState(
            string modId, RegistryMod mod, string latestVersion, InstalledManifest manifest, string gameDir)
        {
            if (mod.IsCore)
            {
                if (string.Equals(mod.CoreType, "bepinex", StringComparison.OrdinalIgnoreCase) && HasBepInEx(gameDir))
                    return (true, false, latestVersion);
                if (string.Equals(mod.CoreType, "blueprinter", StringComparison.OrdinalIgnoreCase) && HasBlueprinter(gameDir))
                    return (true, false, latestVersion);
                return (false, false, null);
            }
            if (manifest.Mods.TryGetValue(modId, out var ie))
            {
                bool upd = !string.IsNullOrEmpty(latestVersion) && CompareVersions(latestVersion, ie.Version) > 0;
                return (true, upd, ie.Version);
            }
            return (false, false, null);
        }

        private static List<MergedModRecord> ParseNomnomManifest(string json, RepositorySource src)
        {
            var results = new List<MergedModRecord>();
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Array) return results;

                string srcName = string.IsNullOrWhiteSpace(src?.Name) ? "NOMNOM" : src.Name;

                foreach (var el in doc.RootElement.EnumerateArray())
                {
                    if (el.ValueKind != JsonValueKind.Object) continue;
                    string rawId = el.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
                    string displayName = el.TryGetProperty("displayName", out var dnEl) ? dnEl.GetString() ?? "" : rawId;
                    if (string.IsNullOrWhiteSpace(rawId) || string.IsNullOrWhiteSpace(displayName)) continue;

                    // Skip duplicate core entries already provided by NOHub Official
                    string lowId = rawId.ToLowerInvariant();
                    if (lowId is "bepinex" or "com.nikkorap.blueprinter" or "blueprinter")
                        continue;

                    string safeId = "nomnom_" + System.Text.RegularExpressions.Regex.Replace(rawId, @"[^a-zA-Z0-9._-]", "_");
                    if (safeId.Length > 64) safeId = safeId[..64];

                    string desc = el.TryGetProperty("description", out var dEl) ? dEl.GetString() ?? "" : "";
                    string author = "";
                    if (el.TryGetProperty("authors", out var aEl) && aEl.ValueKind == JsonValueKind.Array)
                        author = aEl.EnumerateArray().Select(x => x.GetString()).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? "";
                    if (string.IsNullOrWhiteSpace(author) && el.TryGetProperty("githubOwner", out var goEl))
                        author = goEl.GetString() ?? "Unknown";

                    string imageUrl = el.TryGetProperty("imageUrl", out var imgEl) && imgEl.ValueKind == JsonValueKind.String
                        ? imgEl.GetString() ?? "" : "";
                    if (!imageUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) imageUrl = "";

                    long downloads = 0;
                    if (el.TryGetProperty("downloadCount", out var dcEl))
                    {
                        if (dcEl.ValueKind == JsonValueKind.Number && dcEl.TryGetInt64(out long dv)) downloads = dv;
                        else if (dcEl.ValueKind == JsonValueKind.String && long.TryParse(dcEl.GetString(), out long dsv)) downloads = dsv;
                    }

                    bool isAi = false;
                    if (el.TryGetProperty("isAiAssisted", out var aiEl))
                    {
                        if (aiEl.ValueKind == JsonValueKind.True) isAi = true;
                        else if (aiEl.ValueKind == JsonValueKind.String)
                            isAi = string.Equals(aiEl.GetString(), "true", StringComparison.OrdinalIgnoreCase);
                    }

                    var tagSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (el.TryGetProperty("tags", out var tEl) && tEl.ValueKind == JsonValueKind.Array)
                        foreach (var t in tEl.EnumerateArray())
                            if (t.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(t.GetString()))
                                tagSet.Add(t.GetString().Trim());

                    string category = MapNomnomCategory(tagSet);

                    var mod = new RegistryMod
                    {
                        Name = displayName.Trim(),
                        Author = author.Trim(),
                        Category = category,
                        IsCore = false,
                        IsAiAssisted = isAi,
                        Description = desc.Trim(),
                        Icon = imageUrl,
                        Screenshots = !string.IsNullOrEmpty(imageUrl) ? new List<string> { imageUrl } : new List<string>(),
                        PublishedAt = "",
                        UpdatedAt = "",
                        Versions = new Dictionary<string, RegistryVersion>(StringComparer.OrdinalIgnoreCase)
                    };

                    if (el.TryGetProperty("artifacts", out var artsEl) && artsEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var art in artsEl.EnumerateArray())
                        {
                            if (art.ValueKind != JsonValueKind.Object) continue;
                            string dlUrl = art.TryGetProperty("downloadUrl", out var uEl) ? uEl.GetString() ?? "" : "";
                            string ver = art.TryGetProperty("version", out var vEl) ? vEl.GetString() ?? "" : "";
                            if (string.IsNullOrWhiteSpace(dlUrl) || string.IsNullOrWhiteSpace(ver)) continue;
                            if (!dlUrl.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) continue;
                            if (!(dlUrl.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                                  dlUrl.EndsWith(".7z", StringComparison.OrdinalIgnoreCase) ||
                                  dlUrl.EndsWith(".rar", StringComparison.OrdinalIgnoreCase) ||
                                  dlUrl.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) ||
                                  dlUrl.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase) ||
                                  dlUrl.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                                  dlUrl.EndsWith(".nobp", StringComparison.OrdinalIgnoreCase)))
                                continue;

                            if (mod.Versions.ContainsKey(ver)) continue;

                            string hash = art.TryGetProperty("hash", out var hEl) ? hEl.GetString() ?? "" : "";
                            if (hash.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                                hash = hash[7..].Trim();

                            string gv = art.TryGetProperty("gameVersion", out var gEl) ? gEl.GetString() ?? "0.35" : "0.35";
                            var gvParts = gv.Split('.');
                            if (gvParts.Length >= 2) gv = $"{gvParts[0]}.{gvParts[1]}";

                            var deps = new List<string>();
                            string artType = art.TryGetProperty("type", out var tyEl) ? tyEl.GetString() ?? "" : "";
                            bool needsBp = tagSet.Contains("blueprinter") ||
                                           dlUrl.EndsWith(".nobp", StringComparison.OrdinalIgnoreCase) ||
                                           (art.TryGetProperty("extends", out var extEl) && extEl.ValueKind == JsonValueKind.Object &&
                                            extEl.TryGetProperty("id", out var eidEl) &&
                                            string.Equals(eidEl.GetString(), "com.nikkorap.blueprinter", StringComparison.OrdinalIgnoreCase));
                            deps.Add("bepinex@5.4.23.6");
                            if (needsBp) deps.Add("blueprinter@2.2.2");

                            string artCat = art.TryGetProperty("category", out var cEl) ? cEl.GetString() ?? "" : "";
                            string verLow = ver.ToLowerInvariant();
                            string catLow = artCat.ToLowerInvariant();
                            bool isPre = catLow.Contains("pre") || catLow.Contains("beta") || catLow.Contains("alpha") || catLow.Contains("rc") || catLow.Contains("dev")
                                         || verLow.Contains("-pre") || verLow.Contains("-beta") || verLow.Contains("-alpha") || verLow.Contains("-rc");

                            mod.Versions[ver] = new RegistryVersion
                            {
                                DownloadUrl = dlUrl,
                                Sha256 = hash,
                                SizeBytes = 0,
                                GameVersion = gv,
                                Dependencies = deps,
                                Conflicts = new List<string>(),
                                Changelog = "",
                                IsPrerelease = isPre
                            };
                        }
                    }

                    if (mod.Versions.Count == 0) continue;

                    results.Add(new MergedModRecord
                    {
                        ModId = safeId,
                        Mod = mod,
                        Stats = new ModStats { DownloadsTotal = downloads },
                        SourceName = srcName,
                        IsOfficial = false
                    });
                }
            }
            catch { }
            return results;
        }

        public static string GetPreferredStableVersion(RegistryMod mod)
        {
            if (mod?.Versions == null || mod.Versions.Count == 0) return "";
            var sorted = mod.Versions.Keys
                .OrderByDescending(v => v, Comparer<string>.Create(CompareVersions))
                .ToList();
            var stable = sorted.FirstOrDefault(v => mod.Versions.TryGetValue(v, out var vo) && vo != null && !vo.IsPrerelease);
            return !string.IsNullOrEmpty(stable) ? stable : sorted[0];
        }

        private static string ExtractGitHubRepoKey(RegistryMod mod)
        {
            if (mod?.Versions == null) return "";
            foreach (var v in mod.Versions.Values)
            {
                string url = v?.DownloadUrl ?? "";
                if (string.IsNullOrWhiteSpace(url)) continue;
                var m = System.Text.RegularExpressions.Regex.Match(url, @"^https://github\.com/([^/]+)/([^/]+)/", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    string owner = m.Groups[1].Value.Trim().ToLowerInvariant();
                    string repo = m.Groups[2].Value.Trim().ToLowerInvariant();
                    if (repo.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) repo = repo[..^4];
                    if (!string.IsNullOrEmpty(owner) && !string.IsNullOrEmpty(repo))
                        return $"{owner}/{repo}";
                }
            }
            return "";
        }

        private static string MapNomnomCategory(HashSet<string> tags)
        {
            if (tags.Contains("aircraft") || tags.Contains("vehicle") || tags.Contains("vehicles") || tags.Contains("ship") || tags.Contains("naval")) return "Vehicles";
            if (tags.Contains("weapon") || tags.Contains("weapons") || tags.Contains("munition") || tags.Contains("missile")) return "Weapons";
            if (tags.Contains("hud") || tags.Contains("ui") || tags.Contains("camera") || tags.Contains("visual")) return "UI/HUD";
            if (tags.Contains("sound") || tags.Contains("audio") || tags.Contains("voice")) return "Sound";
            if (tags.Contains("map") || tags.Contains("maps") || tags.Contains("terrain") || tags.Contains("mission")) return "Maps";
            if (tags.Contains("server") || tags.Contains("dedicated")) return "Server";
            if (tags.Contains("utility") || tags.Contains("tool") || tags.Contains("qol") || tags.Contains("controls") || tags.Contains("gameplay") || tags.Contains("flight-control")) return "Scripts";
            return "Other";
        }

        public static async Task<(List<MergedModRecord> Mods, string Summary)> FetchAllRegistriesAsync(List<RepositorySource> repos)
        {
            var merged = new List<MergedModRecord>();
            var enabled = (repos ?? new List<RepositorySource>()).Where(r => r.IsEnabled && !string.IsNullOrWhiteSpace(r.Url)).ToList();
            LastRepoStatuses.Clear();
            int okSources = 0;

            foreach (var src in enabled)
            {
                string srcUrl = src.Url.Trim();
                try
                {
                    string json = await GetStringNoCacheAsync(srcUrl);
                    if (json.TrimStart().StartsWith("["))
                    {
                        var parsed = ParseNomnomManifest(json, src);
                        merged.AddRange(parsed);
                        LastRepoStatuses[srcUrl] = new RepoFetchStatus { Url = srcUrl, IsOnline = true, ModCount = parsed.Count };
                        okSources++;
                        continue;
                    }
                    var reg = JsonSerializer.Deserialize<ModsRegistry>(json, JsonOpts) ?? new ModsRegistry();

                    Dictionary<string, ModStats> statsMap = new(StringComparer.OrdinalIgnoreCase);
                    if (srcUrl.EndsWith("mods.json", StringComparison.OrdinalIgnoreCase))
                    {
                        string statsUrl = srcUrl[..^"mods.json".Length] + "stats.json";
                        try
                        {
                            string sJson = await GetStringNoCacheAsync(statsUrl);
                            var sf = JsonSerializer.Deserialize<RegistryStatsFile>(sJson, JsonOpts);
                            if (sf?.Mods != null) statsMap = sf.Mods;
                        }
                        catch { }
                    }

                    int countForSrc = 0;
                    foreach (var (id, mod) in reg.Mods)
                    {
                        if (!src.IsOfficial && mod != null)
                        {
                            // Third-party repositories can NEVER claim official Core privileges
                            mod.IsCore = false;
                            mod.CoreType = null;
                        }
                        merged.Add(new MergedModRecord
                        {
                            ModId = id,
                            Mod = mod,
                            Stats = statsMap.TryGetValue(id, out var st) ? st : new ModStats(),
                            SourceName = string.IsNullOrWhiteSpace(src.Name) ? src.Url : src.Name,
                            IsOfficial = src.IsOfficial
                        });
                        countForSrc++;
                    }
                    LastRepoStatuses[srcUrl] = new RepoFetchStatus { Url = srcUrl, IsOnline = true, ModCount = countForSrc };
                    okSources++;
                }
                catch (Exception ex)
                {
                    LastRepoStatuses[srcUrl] = new RepoFetchStatus { Url = srcUrl, IsOnline = false, ModCount = 0, Error = ex.Message };
                }
            }

            // Deduplicate mods across DIFFERENT enabled sources (never collapse multi-mod monorepos inside the same source!)
            var repoCountsBySource = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in merged)
            {
                if (r?.Mod == null) continue;
                string rk = ExtractGitHubRepoKey(r.Mod);
                if (string.IsNullOrEmpty(rk)) continue;
                string sn = r.SourceName ?? "";
                if (!repoCountsBySource.TryGetValue(sn, out var map))
                {
                    map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    repoCountsBySource[sn] = map;
                }
                map[rk] = map.TryGetValue(rk, out int c) ? c + 1 : 1;
            }

            bool IsMonorepo(string sourceName, string rk) =>
                !string.IsNullOrEmpty(rk) &&
                repoCountsBySource.TryGetValue(sourceName ?? "", out var map) &&
                map.TryGetValue(rk, out int cnt) && cnt > 1;

            var deduped = new List<MergedModRecord>();
            var byOriginId = new Dictionary<string, MergedModRecord>(StringComparer.OrdinalIgnoreCase);
            var byDownloadUrl = new Dictionary<string, MergedModRecord>(StringComparer.OrdinalIgnoreCase);
            var byRepoKey = new Dictionary<string, List<MergedModRecord>>(StringComparer.OrdinalIgnoreCase);

            foreach (var rec in merged)
            {
                if (rec == null || rec.Mod == null) continue;
                if (rec.SourceNames == null) rec.SourceNames = new List<string>();
                if (!string.IsNullOrWhiteSpace(rec.SourceName) && !rec.SourceNames.Contains(rec.SourceName, StringComparer.OrdinalIgnoreCase))
                    rec.SourceNames.Add(rec.SourceName);

                string repoKey = ExtractGitHubRepoKey(rec.Mod);
                string originKey = !string.IsNullOrWhiteSpace(rec.Mod.OriginId)
                    ? rec.Mod.OriginId.Trim()
                    : (rec.ModId != null && rec.ModId.StartsWith("nomnom_", StringComparison.OrdinalIgnoreCase)
                        ? rec.ModId.Substring(7)
                        : "");

                MergedModRecord existing = null;
                // 1. Cross-source OriginId match
                if (!string.IsNullOrEmpty(originKey) && byOriginId.TryGetValue(originKey, out var exOid) &&
                    !string.Equals(exOid.SourceName, rec.SourceName, StringComparison.OrdinalIgnoreCase))
                {
                    existing = exOid;
                }
                // 2. Cross-source exact DownloadUrl match
                if (existing == null && rec.Mod.Versions != null)
                {
                    foreach (var v in rec.Mod.Versions.Values)
                    {
                        string du = (v?.DownloadUrl ?? "").Trim();
                        if (!string.IsNullOrEmpty(du) && byDownloadUrl.TryGetValue(du, out var exUrl) &&
                            !string.Equals(exUrl.SourceName, rec.SourceName, StringComparison.OrdinalIgnoreCase))
                        {
                            existing = exUrl;
                            break;
                        }
                    }
                }
                // 3. Cross-source single-mod GitHub repo match (never collapse monorepos!)
                if (existing == null && !string.IsNullOrEmpty(repoKey) && !IsMonorepo(rec.SourceName, repoKey) &&
                    byRepoKey.TryGetValue(repoKey, out var repoMatches) && repoMatches.Count == 1 &&
                    !string.Equals(repoMatches[0].SourceName, rec.SourceName, StringComparison.OrdinalIgnoreCase))
                {
                    existing = repoMatches[0];
                }

                if (existing != null)
                {
                    if (!string.IsNullOrWhiteSpace(rec.SourceName) && !existing.SourceNames.Contains(rec.SourceName, StringComparer.OrdinalIgnoreCase))
                        existing.SourceNames.Add(rec.SourceName);
                    existing.SourceName = string.Join(" · ", existing.SourceNames);
                    if (rec.IsOfficial) existing.IsOfficial = true;
                    if (existing.Stats.DownloadsTotal < rec.Stats.DownloadsTotal)
                        existing.Stats.DownloadsTotal = rec.Stats.DownloadsTotal;
                    if (rec.Mod.Versions != null)
                    {
                        existing.Mod.Versions ??= new Dictionary<string, RegistryVersion>();
                        foreach (var kv in rec.Mod.Versions)
                        {
                            if (!existing.Mod.Versions.ContainsKey(kv.Key))
                                existing.Mod.Versions[kv.Key] = kv.Value;
                        }
                    }
                    continue;
                }

                if (!string.IsNullOrEmpty(originKey) && !byOriginId.ContainsKey(originKey))
                    byOriginId[originKey] = rec;
                if (rec.Mod.Versions != null)
                {
                    foreach (var v in rec.Mod.Versions.Values)
                    {
                        string du = (v?.DownloadUrl ?? "").Trim();
                        if (!string.IsNullOrEmpty(du) && !byDownloadUrl.ContainsKey(du))
                            byDownloadUrl[du] = rec;
                    }
                }
                if (!string.IsNullOrEmpty(repoKey))
                {
                    if (!byRepoKey.TryGetValue(repoKey, out var list))
                    {
                        list = new List<MergedModRecord>();
                        byRepoKey[repoKey] = list;
                    }
                    list.Add(rec);
                }
                deduped.Add(rec);
            }
            merged = deduped;

            if (okSources == 0)
            {
                // Offline fallback to local registry next to exe
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string[] locals =
                {
                    Path.Combine(baseDir, "registry", "mods.json"),
                    Path.GetFullPath(Path.Combine(baseDir, "..", "registry", "mods.json"))
                };
                foreach (var l in locals)
                {
                    if (!File.Exists(l)) continue;
                    try
                    {
                        var reg = JsonSerializer.Deserialize<ModsRegistry>(File.ReadAllText(l), JsonOpts) ?? new ModsRegistry();
                        foreach (var (id, mod) in reg.Mods)
                            merged.Add(new MergedModRecord { ModId = id, Mod = mod, SourceName = "Local registry", IsOfficial = true });
                        return (merged, "Local registry");
                    }
                    catch { }
                }
                return (merged, "Offline (unreachable)");
            }

            return (merged, $"{okSources}/{enabled.Count} source(s) online");
        }

        public static async Task<List<NewsFeedItem>> FetchNewsAsync(List<MergedModRecord> fallbackMods = null)
        {
            try
            {
                string json = await GetStringNoCacheAsync(OfficialNewsUrl);
                var nf = JsonSerializer.Deserialize<NewsFeedFile>(json, JsonOpts);
                if (nf?.Items != null && nf.Items.Count > 0)
                    return nf.Items;
            }
            catch { }

            var items = new List<NewsFeedItem>();
            if (fallbackMods != null)
            {
                foreach (var rec in fallbackMods.Where(r => r.IsOfficial && !r.Mod.IsCore)
                             .OrderByDescending(r => string.IsNullOrEmpty(r.Mod.UpdatedAt) ? r.Mod.PublishedAt : r.Mod.UpdatedAt)
                             .Take(20))
                {
                    var latestVer = rec.Mod.Versions?.Keys
                        .OrderByDescending(v => v, Comparer<string>.Create(CompareVersions))
                        .FirstOrDefault() ?? "";
                    string cl = "";
                    if (!string.IsNullOrEmpty(latestVer) && rec.Mod.Versions.TryGetValue(latestVer, out var vo))
                        cl = vo.Changelog ?? "";
                    items.Add(new NewsFeedItem
                    {
                        Type = "new",
                        ModId = rec.ModId,
                        Name = rec.Mod.Name,
                        Author = rec.Mod.Author,
                        Version = latestVer,
                        Category = rec.Mod.Category,
                        Changelog = string.IsNullOrWhiteSpace(cl) ? $"Released v{latestVer}." : cl,
                        Timestamp = string.IsNullOrWhiteSpace(rec.Mod.UpdatedAt) ? rec.Mod.PublishedAt : rec.Mod.UpdatedAt
                    });
                }
            }
            return items;
        }

        public static (bool AllOk, string ReportText) VerifyGameIntegrity(string gameDir)
        {
            var sb = new System.Text.StringBuilder();
            bool allOk = true;

            if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
                return (false, "Game directory is not set or does not exist.");

            void CheckFile(string rel, string label, bool required = true)
            {
                string p = Path.Combine(gameDir, rel);
                bool exists = File.Exists(p);
                sb.AppendLine($"{(exists ? "✓" : (required ? "✗" : "!"))} {label} ({rel})");
                if (!exists && required) allOk = false;
            }

            CheckFile("NuclearOption.exe", "Nuclear Option Executable");
            CheckFile(@"BepInEx\core\BepInEx.Preloader.dll", "BepInEx Preloader");
            CheckFile("winhttp.dll", "Doorstop winhttp.dll");
            CheckFile("doorstop_config.ini", "Doorstop Config");
            CheckFile(@"BepInEx\config\BepInEx.cfg", "BepInEx Config", required: false);

            var manifest = LoadInstalled();
            int checkedMods = 0, badMods = 0;
            foreach (var entry in manifest.Mods.Values)
            {
                checkedMods++;
                bool missing = entry.Files.Any(rel =>
                {
                    string p = Path.Combine(gameDir, rel);
                    return !File.Exists(p) && !File.Exists(p + ".disabled");
                });
                if (missing)
                {
                    sb.AppendLine($"✗ Missing file(s) for mod: {entry.Name} (v{entry.Version})");
                    badMods++;
                    allOk = false;
                }
            }
            sb.AppendLine();
            sb.AppendLine(badMods == 0
                ? $"✓ All {checkedMods} tracked mod(s) have intact files."
                : $"✗ {badMods} of {checkedMods} tracked mod(s) are missing files.");

            return (allOk, sb.ToString().TrimEnd());
        }

        public static (bool Ok, string Message) OpenGameLog(string gameDir)
        {
            if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
                return (false, "Game folder is not set.");
            string logPath = Path.Combine(gameDir, "BepInEx", "LogOutput.log");
            if (!File.Exists(logPath))
                return (false, "BepInEx\\LogOutput.log not found (launch the game once with mods first).");
            try
            {
                Process.Start(new ProcessStartInfo { FileName = logPath, UseShellExecute = true });
                return (true, "Opened BepInEx\\LogOutput.log");
            }
            catch (Exception ex)
            {
                return (false, $"Could not open log: {ex.Message}");
            }
        }

        public sealed class AppReleaseInfo
        {
            public string TagName { get; set; } = "";
            public string Version { get; set; } = "";
            public string ReleaseNotes { get; set; } = "";
            public string AssetName { get; set; } = "";
            public string DownloadUrl { get; set; } = "";
            public long SizeBytes { get; set; }
            public string HtmlUrl { get; set; } = "";
        }

        public static async Task<string> CheckLatestReleaseTagAsync(string repo = HubConfig.OfficialRepoSlug)
        {
            var rel = await CheckLatestAppReleaseAsync(repo);
            return rel?.TagName;
        }

        public static async Task<AppReleaseInfo> CheckLatestAppReleaseAsync(string repo = HubConfig.OfficialRepoSlug)
        {
            try
            {
                repo = string.IsNullOrWhiteSpace(repo) ? HubConfig.OfficialRepoSlug : repo.Trim();
                using var resp = await Http.GetAsync($"https://api.github.com/repos/{repo}/releases/latest");
                if (!resp.IsSuccessStatusCode) return null;
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                var root = doc.RootElement;
                string tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(tag)) return null;

                var info = new AppReleaseInfo
                {
                    TagName = tag,
                    Version = tag.TrimStart('v', 'V'),
                    ReleaseNotes = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() ?? "" : "",
                    HtmlUrl = root.TryGetProperty("html_url", out var htmlEl) ? htmlEl.GetString() ?? "" : ""
                };

                if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
                {
                    string fallbackUrl = "", fallbackName = "";
                    long fallbackSize = 0;
                    foreach (var asset in assetsEl.EnumerateArray())
                    {
                        string aName = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
                        string aUrl = asset.TryGetProperty("browser_download_url", out var uEl) ? uEl.GetString() ?? "" : "";
                        long aSize = asset.TryGetProperty("size", out var sEl) ? sEl.GetInt64() : 0;
                        if (string.IsNullOrWhiteSpace(aUrl) || !aUrl.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) continue;

                        if (aName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && aName.Contains("win-x64", StringComparison.OrdinalIgnoreCase))
                        {
                            info.AssetName = aName;
                            info.DownloadUrl = aUrl;
                            info.SizeBytes = aSize;
                            break;
                        }
                        if (string.IsNullOrEmpty(fallbackUrl) && (aName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || aName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                        {
                            fallbackName = aName;
                            fallbackUrl = aUrl;
                            fallbackSize = aSize;
                        }
                    }
                    if (string.IsNullOrEmpty(info.DownloadUrl) && !string.IsNullOrEmpty(fallbackUrl))
                    {
                        info.AssetName = fallbackName;
                        info.DownloadUrl = fallbackUrl;
                        info.SizeBytes = fallbackSize;
                    }
                }
                return info;
            }
            catch { return null; }
        }

        public static async Task<(bool Success, string Message)> DownloadAndApplyPortableUpdateAsync(
            AppReleaseInfo release, IProgress<(int Percent, string Label)> progress = null)
        {
            if (release == null || string.IsNullOrWhiteSpace(release.DownloadUrl))
                return (false, "Update release has no downloadable asset.");

            if (!release.DownloadUrl.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
                return (false, "Rejected non-GitHub update URL.");

            string exeDir = ExeDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string tempRoot = Path.Combine(AppDataDir, "temp");
            string updateRoot = Path.Combine(tempRoot, "app_update");
            string stageDir = Path.Combine(updateRoot, "staged");
            SafeDeleteDir(updateRoot);
            Directory.CreateDirectory(stageDir);

            try
            {
                string assetName = string.IsNullOrWhiteSpace(release.AssetName) ? "NOHub-update.zip" : Path.GetFileName(release.AssetName);
                string dlPath = Path.Combine(updateRoot, assetName);

                progress?.Report((0, "Downloading 0%"));
                using (var resp = await Http.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead))
                {
                    resp.EnsureSuccessStatusCode();
                    long total = resp.Content.Headers.ContentLength ?? release.SizeBytes;
                    await using var src = await resp.Content.ReadAsStreamAsync();
                    await using var dst = new FileStream(dlPath, FileMode.Create, FileAccess.Write, FileShare.None);
                    byte[] buf = new byte[65536];
                    long readTotal = 0;
                    int lastPct = -1;
                    int n;
                    while ((n = await src.ReadAsync(buf)) > 0)
                    {
                        await dst.WriteAsync(buf.AsMemory(0, n));
                        readTotal += n;
                        if (total > 0)
                        {
                            int pct = (int)Math.Clamp(readTotal * 90L / total, 0, 90);
                            if (pct != lastPct)
                            {
                                lastPct = pct;
                                progress?.Report((pct, $"Downloading {Math.Clamp((int)(readTotal * 100L / total), 0, 100)}%"));
                            }
                        }
                    }
                }

                progress?.Report((92, "Extracting update…"));
                if (dlPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    using var zip = ZipFile.OpenRead(dlPath);
                    foreach (var entry in zip.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name) && entry.FullName.EndsWith('/')) continue;
                        string raw = entry.FullName;
                        if (raw.Contains("..") || raw.Contains(':') || Path.IsPathRooted(raw) || raw.StartsWith('/') || raw.StartsWith('\\'))
                            return (false, $"Rejected unsafe archive entry: '{raw}'.");
                        string safeRel = raw.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
                        if (!IsPathInsideRoot(stageDir, Path.Combine(stageDir, safeRel), out string outPath))
                            return (false, $"Rejected escaping archive entry: '{raw}'.");
                        Directory.CreateDirectory(Path.GetDirectoryName(outPath));
                        entry.ExtractToFile(outPath, overwrite: true);
                    }
                }
                else if (dlPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(dlPath, Path.Combine(stageDir, "NOHub.exe"), overwrite: true);
                }
                else
                {
                    return (false, $"Unsupported update asset: {assetName}");
                }

                string stagedExe = Path.Combine(stageDir, "NOHub.exe");
                if (!File.Exists(stagedExe))
                {
                    var foundExe = Directory.EnumerateFiles(stageDir, "NOHub.exe", SearchOption.AllDirectories).FirstOrDefault();
                    if (foundExe == null)
                        return (false, "Update package did not contain NOHub.exe.");
                    stageDir = Path.GetDirectoryName(foundExe);
                    stagedExe = foundExe;
                }

                // Basic PE header verification (MZ)
                using (var fs = File.OpenRead(stagedExe))
                {
                    int b0 = fs.ReadByte(), b1 = fs.ReadByte();
                    if (b0 != 'M' || b1 != 'Z')
                        return (false, "Downloaded NOHub.exe is not a valid Windows executable.");
                }

                progress?.Report((98, "Applying update…"));
                string scriptPath = Path.Combine(tempRoot, "apply_update.ps1");
                int pid = Environment.ProcessId;
                string ps = string.Join("\r\n",
                    $"$oldPid = {pid}",
                    $"$stage = '{stageDir.Replace("'", "''")}'",
                    $"$target = '{exeDir.Replace("'", "''")}'",
                    $"$updRoot = '{updateRoot.Replace("'", "''")}'",
                    "for ($i = 0; $i -lt 40; $i++) {",
                    "  if (-not (Get-Process -Id $oldPid -ErrorAction SilentlyContinue)) { break }",
                    "  Start-Sleep -Milliseconds 150",
                    "}",
                    "$ok = $false",
                    "for ($r = 0; $r -lt 20; $r++) {",
                    "  try {",
                    "    Get-ChildItem -Path $stage -Force | Where-Object { $_.Name -ne 'data' } | ForEach-Object {",
                    "      Copy-Item -Path $_.FullName -Destination (Join-Path $target $_.Name) -Recurse -Force",
                    "    }",
                    "    $ok = $true",
                    "    break",
                    "  } catch {",
                    "    Start-Sleep -Milliseconds 200",
                    "  }",
                    "}",
                    "$exe = Join-Path $target 'NOHub.exe'",
                    "if (Test-Path $exe) { Start-Process -FilePath $exe -WorkingDirectory $target }",
                    "if (Test-Path $updRoot) { Remove-Item -Path $updRoot -Recurse -Force -ErrorAction SilentlyContinue }",
                    "Remove-Item -Path $MyInvocation.MyCommand.Path -Force -ErrorAction SilentlyContinue",
                    ""
                );
                await File.WriteAllTextAsync(scriptPath, ps, new System.Text.UTF8Encoding(false));

                Process.Start(new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = exeDir
                });

                progress?.Report((100, "Restarting…"));
                return (true, $"Restarting to apply NOHub {release.TagName}…");
            }
            catch (Exception ex)
            {
                return (false, $"Update failed: {ex.Message}");
            }
        }

        public static List<string> GetMissingCoreDependencies(RegistryVersion ver, string gameDir)
        {
            var missing = new List<string>();
            if (ver?.Dependencies == null) return missing;
            foreach (string raw in ver.Dependencies)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string key = raw.Trim().ToLowerInvariant();
                if (key.StartsWith("bepinex") && !HasBepInEx(gameDir) && !missing.Contains("bepinex"))
                    missing.Add("bepinex");
                else if (key.StartsWith("blueprinter") && !HasBlueprinter(gameDir) && !missing.Contains("blueprinter"))
                    missing.Add("blueprinter");
            }
            return missing;
        }

        public const string RemoteRepositoriesUrl = "https://raw.githubusercontent.com/nonze-inz8/NOHUB/main/registry/repositories.json";

        public static async Task<RemoteRepositoriesConfig> SyncRemoteRepositoriesAsync(HubConfig cfg)
        {
            if (cfg == null) return null;
            try
            {
                string json = await GetStringNoCacheAsync(RemoteRepositoriesUrl);
                var remote = JsonSerializer.Deserialize<RemoteRepositoriesConfig>(json, JsonOpts);
                if (remote?.Repositories == null || remote.Repositories.Count == 0) return remote;

                cfg.Repositories ??= new List<RepositorySource>();
                var customRepos = cfg.Repositories.Where(r => !r.IsOfficial && !r.IsManaged).ToList();
                var synced = new List<RepositorySource>();

                foreach (var entry in remote.Repositories)
                {
                    if (string.IsNullOrWhiteSpace(entry?.Url)) continue;
                    string url = entry.Url.Trim();
                    if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) continue;

                    var existing = cfg.Repositories.FirstOrDefault(r => string.Equals(r.Url, url, StringComparison.OrdinalIgnoreCase));
                    synced.Add(new RepositorySource
                    {
                        Name = string.IsNullOrWhiteSpace(entry.Name) ? "NOHub Repository" : entry.Name.Trim(),
                        Url = url,
                        IsOfficial = entry.IsOfficial,
                        IsManaged = !entry.IsOfficial,
                        IsEnabled = existing != null ? existing.IsEnabled : entry.IsEnabled
                    });
                }

                // Keep user's custom repos (avoid duplicates by URL)
                foreach (var c in customRepos)
                {
                    if (!synced.Any(s => string.Equals(s.Url, c.Url, StringComparison.OrdinalIgnoreCase)))
                        synced.Add(c);
                }

                // Cap total custom repos to configured max (default 3)
                cfg.Repositories = synced;
                SaveConfig(cfg);
                return remote;
            }
            catch
            {
                return null;
            }
        }

        public static string GetGitHubRepoOrReleaseUrl(RegistryVersion ver)
        {
            if (ver == null || string.IsNullOrWhiteSpace(ver.DownloadUrl)) return "";
            try
            {
                var uri = new Uri(ver.DownloadUrl);
                if (!uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)) return "";
                var segs = uri.AbsolutePath.Trim('/').Split('/');
                // /owner/repo/releases/download/tag/file
                if (segs.Length >= 5 && segs[2].Equals("releases", StringComparison.OrdinalIgnoreCase) && segs[3].Equals("download", StringComparison.OrdinalIgnoreCase))
                    return $"https://github.com/{segs[0]}/{segs[1]}/releases/tag/{segs[4]}";
                if (segs.Length >= 2)
                    return $"https://github.com/{segs[0]}/{segs[1]}";
            }
            catch { }
            return "";
        }

        public static List<string> GetActiveConflicts(RegistryVersion ver, string gameDir)
        {
            var found = new List<string>();
            if (ver?.Conflicts == null || ver.Conflicts.Count == 0) return found;
            var all = GetAllInstalledIncludingGameScan(gameDir);
            foreach (string raw in ver.Conflicts)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string key = raw.Trim();
                if (string.IsNullOrEmpty(key)) continue;
                var hit = all.FirstOrDefault(m =>
                    string.Equals(m.ModId, key, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(m.Name, key, StringComparison.OrdinalIgnoreCase));
                if (hit != null) found.Add(hit.Name);
            }
            return found;
        }

        public static List<InstalledModEntry> GetAllInstalledIncludingGameScan(string gameDir)
        {
            var manifest = LoadInstalled();
            var result = new List<InstalledModEntry>();
            var trackedNormPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in manifest.Mods.Values)
            {
                bool anyExists = entry.Files.Any(rel =>
                {
                    string p = Path.Combine(gameDir ?? "", rel);
                    return File.Exists(p) || File.Exists(p + ".disabled");
                });
                if (!anyExists && !string.IsNullOrWhiteSpace(gameDir)) continue;

                foreach (var rel in entry.Files)
                {
                    string norm = rel.Replace('/', '\\').TrimStart('\\');
                    trackedNormPaths.Add(norm);
                    if (norm.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                        trackedNormPaths.Add(norm[..^".disabled".Length]);
                }
                result.Add(entry);
            }

            if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
                return result;

            // Core runtime: BepInEx
            if (HasBepInEx(gameDir) && !result.Any(m => string.Equals(m.ModId, "bepinex", StringComparison.OrdinalIgnoreCase)))
            {
                result.Add(new InstalledModEntry
                {
                    ModId = "bepinex",
                    Name = "BepInEx",
                    Author = "BepInEx Team",
                    Version = GetBepInExVersion(gameDir) ?? "5.4.23.6",
                    Category = "Core",
                    IsCore = true,
                    IsEnabled = IsCoreEnabled("bepinex", gameDir),
                    IsDetectedExternal = true,
                    Files = new List<string> { @"BepInEx\core\BepInEx.Preloader.dll" }
                });
            }

            // Core runtime: Blueprinter
            if (HasBlueprinter(gameDir) && !result.Any(m => string.Equals(m.ModId, "blueprinter", StringComparison.OrdinalIgnoreCase)))
            {
                string bpDir = Path.Combine(gameDir, "BepInEx", "plugins", "com.nikkorap.blueprinter");
                var bpDll = Directory.EnumerateFiles(bpDir)
                    .FirstOrDefault(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".dll.disabled", StringComparison.OrdinalIgnoreCase));
                if (bpDll != null)
                {
                    string rel = Path.GetRelativePath(gameDir, bpDll);
                    trackedNormPaths.Add(rel);
                    if (rel.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                        trackedNormPaths.Add(rel[..^".disabled".Length]);
                    result.Add(new InstalledModEntry
                    {
                        ModId = "blueprinter",
                        Name = "Blueprinter",
                        Author = "nikkorap",
                        Version = GetBlueprinterVersion(gameDir) ?? "2.2.2",
                        Category = "Core",
                        IsCore = true,
                        IsEnabled = IsCoreEnabled("blueprinter", gameDir),
                        IsDetectedExternal = true,
                        Files = new List<string> { rel }
                    });
                }
            }

            // Auto-discover existing plugins inside BepInEx\plugins
            string pluginsRoot = Path.Combine(gameDir, "BepInEx", "plugins");
            if (Directory.Exists(pluginsRoot))
            {
                foreach (var file in Directory.EnumerateFiles(pluginsRoot, "*.*", SearchOption.AllDirectories))
                {
                    string fn = Path.GetFileName(file);
                    bool isDll = fn.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".dll.disabled", StringComparison.OrdinalIgnoreCase);
                    bool isNobp = fn.EndsWith(".nobp", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".nobp.disabled", StringComparison.OrdinalIgnoreCase);
                    if (!isDll && !isNobp) continue;

                    string rel = Path.GetRelativePath(gameDir, file);
                    string relNorm = rel.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase) ? rel[..^".disabled".Length] : rel;
                    if (trackedNormPaths.Contains(rel) || trackedNormPaths.Contains(relNorm)) continue;

                    bool enabled = !rel.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
                    string cleanName = Path.GetFileNameWithoutExtension(enabled ? fn : fn[..^".disabled".Length]);
                    result.Add(new InstalledModEntry
                    {
                        ModId = $"ext:{relNorm.ToLowerInvariant()}",
                        Name = cleanName,
                        Author = "Detected",
                        Version = isNobp ? "nobp" : "dll",
                        Category = isNobp ? "Addon" : "Plugin",
                        IsEnabled = enabled,
                        IsDetectedExternal = true,
                        Files = new List<string> { rel }
                    });
                }
            }

            return result;
        }

        public static void UninstallCore(string coreType, string gameDir)
        {
            if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir)) return;
            try
            {
                if (string.Equals(coreType, "blueprinter", StringComparison.OrdinalIgnoreCase))
                {
                    string bpDir = Path.Combine(gameDir, "BepInEx", "plugins", "com.nikkorap.blueprinter");
                    if (Directory.Exists(bpDir))
                    {
                        foreach (string dll in Directory.EnumerateFiles(bpDir, "*.dll", SearchOption.TopDirectoryOnly))
                        {
                            try { File.Delete(dll); } catch { }
                        }
                    }
                }
                else if (string.Equals(coreType, "bepinex", StringComparison.OrdinalIgnoreCase))
                {
                    string bepCore = Path.Combine(gameDir, "BepInEx", "core");
                    SafeDeleteDir(bepCore);
                    foreach (string f in new[] { "winhttp.dll", "doorstop_config.ini", ".doorstop_version" })
                    {
                        string p = Path.Combine(gameDir, f);
                        if (File.Exists(p)) File.Delete(p);
                    }
                }
            }
            catch { }
        }

        public static void UninstallEntry(InstalledModEntry entry, string gameDir)
        {
            if (entry == null) return;
            if (entry.IsCore)
            {
                UninstallCore(entry.ModId, gameDir);
                return;
            }
            if (!entry.IsDetectedExternal)
            {
                Uninstall(entry.ModId, gameDir);
                return;
            }
            foreach (string rel in entry.Files)
            {
                try
                {
                    string p = Path.Combine(gameDir, rel);
                    if (File.Exists(p)) File.Delete(p);
                    if (File.Exists(p + ".disabled")) File.Delete(p + ".disabled");
                }
                catch { }
            }
        }

        public static void OpenModFolder(string modId, RegistryMod mod, InstalledManifest manifest, string gameDir)
        {
            if (string.IsNullOrWhiteSpace(gameDir)) return;
            try
            {
                if (mod != null && mod.IsCore)
                {
                    string target = string.Equals(mod.CoreType, "blueprinter", StringComparison.OrdinalIgnoreCase)
                        ? Path.Combine(gameDir, "BepInEx", "plugins", "com.nikkorap.blueprinter")
                        : Path.Combine(gameDir, "BepInEx");
                    if (Directory.Exists(target))
                        Process.Start("explorer.exe", $"\"{target}\"");
                    return;
                }
                if (manifest != null && manifest.Mods.TryGetValue(modId, out var entry))
                {
                    string first = entry.Files.FirstOrDefault();
                    if (!string.IsNullOrEmpty(first))
                    {
                        string abs = Path.Combine(gameDir, first);
                        if (File.Exists(abs)) Process.Start("explorer.exe", $"/select,\"{abs}\"");
                        else if (Directory.Exists(Path.GetDirectoryName(abs))) Process.Start("explorer.exe", $"\"{Path.GetDirectoryName(abs)}\"");
                        return;
                    }
                }
                string fallback = Path.Combine(gameDir, "BepInEx", "plugins", "NOHub", modId);
                if (Directory.Exists(fallback))
                    Process.Start("explorer.exe", $"\"{fallback}\"");
            }
            catch { }
        }

        public static async Task<InstallResult> InstallFromRegistryAsync(
            string modId, RegistryMod mod, string versionKey, RegistryVersion ver, string gameDir,
            IProgress<(int Percent, string Label)> progress = null,
            bool installToActiveProfile = true,
            bool verifySha256 = true,
            bool isOfficialSource = false,
            Func<string, bool> confirmWarn = null,
            bool skipSecurityScan = false)
        {
            if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
                return new InstallResult { Success = false, Message = "Game folder is not set." };

            if (!IsValidModId(modId))
                return new InstallResult { Success = false, Message = $"Rejected unsafe mod ID: '{modId}'." };

            if (!IsValidVersionKey(versionKey))
                return new InstallResult { Success = false, Message = $"Rejected invalid version key: '{versionKey}'." };

            if (ver == null || !IsValidSha256(ver.Sha256))
                return new InstallResult { Success = false, Message = $"Registry entry for {mod?.Name ?? modId} has missing or invalid SHA-256 hash." };

            string tempRoot = Path.Combine(AppDataDir, "temp");
            string tempDir = Path.Combine(tempRoot, Guid.NewGuid().ToString("N"));
            if (!IsPathInsideRoot(tempRoot, tempDir, out tempDir))
                return new InstallResult { Success = false, Message = "Temp directory path escaped NOHub sandbox." };

            SafeDeleteDir(tempDir);
            Directory.CreateDirectory(tempDir);

            try
            {
                string urlFileName = Path.GetFileName(Uri.UnescapeDataString(new Uri(ver.DownloadUrl).AbsolutePath));
                string safeName = string.Concat((urlFileName ?? "").Where(c => !Path.GetInvalidFileNameChars().Contains(c))).Trim();
                string ext = Path.GetExtension(safeName);
                if (string.IsNullOrEmpty(ext)) ext = Path.GetExtension(new Uri(ver.DownloadUrl).AbsolutePath);
                if (string.IsNullOrEmpty(ext)) ext = ".zip";
                if (string.IsNullOrWhiteSpace(safeName) || safeName.Contains("..") || safeName.Contains('/') || safeName.Contains('\\'))
                    safeName = $"{modId}_{versionKey}{ext}";
                string downloadPath = Path.Combine(tempDir, safeName);

                progress?.Report((0, "0%"));
                var dlProgress = progress == null ? null : new Progress<int>(p =>
                {
                    int mapped = (int)(p * 0.85);
                    progress.Report((mapped, $"{p}%"));
                });
                await ModSecurityScanner.DownloadVerifiedReleaseAsync(ver.DownloadUrl, downloadPath, progress: dlProgress);

                progress?.Report((90, "Verifying…"));

                string actualHash = ModSecurityScanner.ComputeSha256(downloadPath);

                // Official repository: strictly verify Ed25519 signature + exact SHA-256 (no local scanner needed!)
                // Older unverified NOMNOM versions merged onto a mirrored mod (OwnerGithubId == 0) fall through to local scan.
                bool isUnverifiedMergedVersion = !mod.IsCore && mod.OwnerGithubId == 0 && !ver.Verified && string.IsNullOrWhiteSpace(ver.Signature);
                if (isOfficialSource && !isUnverifiedMergedVersion)
                {
                    if (!string.Equals(actualHash, ver.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        return new InstallResult
                        {
                            Success = false,
                            Message = $"SHA-256 mismatch! Expected {ver.Sha256[..12]}…, got {actualHash[..Math.Min(12, actualHash.Length)]}…. Possible tampering."
                        };
                    }

                    if (!VerifyOfficialSignature(modId, versionKey, actualHash, ver.DownloadUrl, ver.Signature))
                    {
                        return new InstallResult
                        {
                            Success = false,
                            Message = $"Invalid or missing Ed25519 signature for {mod.Name} v{versionKey}! Installation blocked."
                        };
                    }

                    if (mod.IsCore)
                    {
                        string pinKey = $"{mod.CoreType}@{versionKey}".ToLowerInvariant();
                        // Fail-closed: only allow explicitly pinned official Core hashes
                        if (!OfficialCoreSha256Pins.TryGetValue(pinKey, out string hardcodedPin) ||
                            !string.Equals(actualHash, hardcodedPin, StringComparison.OrdinalIgnoreCase))
                        {
                            return new InstallResult
                            {
                                Success = false,
                                Message = $"Core SHA-256 pin missing or mismatch for {mod.Name} v{versionKey}! Aborted."
                            };
                        }

                        progress?.Report((96, "Installing…"));
                        if (string.Equals(mod.CoreType, "bepinex", StringComparison.OrdinalIgnoreCase))
                        {
                            InstallBepInExPreservingConfigs(downloadPath, gameDir);
                            progress?.Report((100, "Done"));
                            return new InstallResult { Success = true, Message = $"Installed core {mod.Name} v{versionKey} into game folder." };
                        }
                        if (string.Equals(mod.CoreType, "blueprinter", StringComparison.OrdinalIgnoreCase))
                        {
                            string bpDir = Path.Combine(gameDir, "BepInEx", "plugins", "com.nikkorap.blueprinter");
                            Directory.CreateDirectory(bpDir);
                            File.Copy(downloadPath, Path.Combine(bpDir, Path.GetFileName(downloadPath)), true);
                            progress?.Report((100, "Done"));
                            return new InstallResult { Success = true, Message = $"Installed core {mod.Name} v{versionKey}." };
                        }
                    }

                    progress?.Report((96, "Installing…"));
                    var officialReport = new ScanReport { Sha256 = actualHash, SizeBytes = ver.SizeBytes, DllsScanned = ver.DllsScanned, ScannerVersion = "ed25519-verified" };
                    var installedRelFiles = new List<string>();
                    AtomicExtractOrCopy(downloadPath, modId, gameDir, relFiles =>
                    {
                        installedRelFiles.AddRange(relFiles);
                    }, allowPatchers: true);

                    // Install any additional DLL / archive assets shipped with this mod version
                    if (ver.AdditionalFiles != null && ver.AdditionalFiles.Count > 0)
                    {
                        string pluginsRootExtra = Path.Combine(gameDir, "BepInEx", "plugins");
                        string addonsRootExtra = Path.Combine(pluginsRootExtra, "com.nikkorap.blueprinter", "addons");
                        foreach (var extra in ver.AdditionalFiles)
                        {
                            if (string.IsNullOrWhiteSpace(extra?.Url)) continue;
                            string xFileName = Path.GetFileName(Uri.UnescapeDataString(new Uri(extra.Url).AbsolutePath));
                            string xSafeName = string.Concat((xFileName ?? "").Where(c => !Path.GetInvalidFileNameChars().Contains(c))).Trim();
                            if (string.IsNullOrWhiteSpace(xSafeName)) continue;
                            string xPath = Path.Combine(tempDir, "extra_" + xSafeName);
                            await ModSecurityScanner.DownloadVerifiedReleaseAsync(extra.Url, xPath, progress: null);
                            if (IsValidSha256(extra.Sha256))
                            {
                                string xHash = await Task.Run(() =>
                                {
                                    using var fsx = File.OpenRead(xPath);
                                    return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(fsx)).ToLowerInvariant();
                                });
                                if (!string.Equals(xHash, extra.Sha256, StringComparison.OrdinalIgnoreCase))
                                    return new InstallResult { Success = false, Message = $"SHA-256 mismatch on additional file '{xSafeName}'." };
                            }
                            string xExt = Path.GetExtension(xSafeName).ToLowerInvariant();
                            if (xExt is ".dll" or ".nobp")
                            {
                                string targetDir = xExt == ".nobp" ? addonsRootExtra : pluginsRootExtra;
                                Directory.CreateDirectory(targetDir);
                                string dst = Path.Combine(targetDir, xSafeName);
                                File.Copy(xPath, dst, overwrite: true);
                                installedRelFiles.Add(Path.GetRelativePath(gameDir, dst));
                            }
                            else
                            {
                                var extraRel = AtomicExtractOrCopy(xPath, modId, gameDir, null, allowPatchers: true);
                                installedRelFiles.AddRange(extraRel);
                            }
                        }
                    }

                    var mFinal = LoadInstalled();
                    mFinal.Mods[modId] = new InstalledModEntry
                    {
                        ModId = modId,
                        Name = mod.Name,
                        Author = mod.Author,
                        Version = versionKey,
                        Category = mod.Category,
                        Sha256 = actualHash,
                        IsEnabled = true,
                        IsLocal = false,
                        InstalledAtUtc = DateTime.UtcNow,
                        Files = installedRelFiles.Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                    };
                    SaveInstalled(mFinal);

                    if (installToActiveProfile)
                        SyncActiveProfileToggle(modId, true);
                    else
                        SetEnabled(modId, false, gameDir, syncProfile: false);

                    return new InstallResult { Success = true, Report = officialReport, Message = $"Installed {mod.Name} v{versionKey}" };
                }

                // Community Verified mirror: if Ed25519 signature + exact SHA-256 match (and never Core), trust server scan
                if (!isOfficialSource && !mod.IsCore && ver.Verified &&
                    !string.IsNullOrWhiteSpace(ver.Signature) &&
                    !string.IsNullOrWhiteSpace(ver.Sha256) &&
                    string.Equals(actualHash, ver.Sha256, StringComparison.OrdinalIgnoreCase) &&
                    VerifyOfficialSignature(modId, versionKey, actualHash, ver.DownloadUrl, ver.Signature))
                {
                    progress?.Report((96, "Installing…"));
                    var commReport = new ScanReport { Sha256 = actualHash, SizeBytes = ver.SizeBytes, DllsScanned = ver.DllsScanned, ScannerVersion = "ed25519-community-verified" };
                    AtomicExtractOrCopy(downloadPath, modId, gameDir, relFiles =>
                    {
                        var m = LoadInstalled();
                        m.Mods[modId] = new InstalledModEntry
                        {
                            ModId = modId,
                            Name = mod.Name,
                            Author = mod.Author,
                            Version = versionKey,
                            Category = mod.Category,
                            Sha256 = actualHash,
                            IsEnabled = true,
                            IsLocal = false,
                            InstalledAtUtc = DateTime.UtcNow,
                            Files = relFiles
                        };
                        SaveInstalled(m);
                    }, allowPatchers: true);

                    if (installToActiveProfile)
                        SyncActiveProfileToggle(modId, true);
                    else
                        SetEnabled(modId, false, gameDir, syncProfile: false);

                    return new InstallResult { Success = true, Report = commReport, Message = $"Installed {mod.Name} v{versionKey} (Verified)" };
                }

                // Third-party repository: never allow Core privileges
                if (mod.IsCore)
                    return new InstallResult { Success = false, Message = "Blocked: non-official repository attempted to install a Core component." };

                string actualHash3p = ModSecurityScanner.ComputeSha256(downloadPath);
                // SHA-256 integrity verification is always enforced when a hash is provided
                if (!string.IsNullOrWhiteSpace(ver.Sha256) &&
                    !string.Equals(actualHash3p, ver.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    return new InstallResult
                    {
                        Success = false,
                        Message = $"SHA-256 mismatch! Expected {ver.Sha256[..Math.Min(12, ver.Sha256.Length)]}…, got {actualHash3p[..Math.Min(12, actualHash3p.Length)]}…. Possible tampering."
                    };
                }

                // Client-side antivirus / scanner removed in v2.2.2 (SHA-256 integrity checks above remain active).
                ScanReport report = null;

                progress?.Report((96, "Installing…"));
                AtomicExtractOrCopy(downloadPath, modId, gameDir, relFiles =>
                {
                    var m = LoadInstalled();
                    m.Mods[modId] = new InstalledModEntry
                    {
                        ModId = modId,
                        Name = mod.Name,
                        Author = mod.Author,
                        Version = versionKey,
                        Category = mod.Category,
                        Sha256 = actualHash3p,
                        IsEnabled = true,
                        IsLocal = false,
                        InstalledAtUtc = DateTime.UtcNow,
                        Files = relFiles
                    };
                    SaveInstalled(m);
                });

                if (installToActiveProfile)
                    SyncActiveProfileToggle(modId, true);
                else
                    SetEnabled(modId, false, gameDir, syncProfile: false);

                return new InstallResult { Success = true, Report = report, Message = $"Installed {mod.Name} v{versionKey}" };
            }
            catch (Exception ex)
            {
                return new InstallResult { Success = false, Message = ex.Message };
            }
            finally
            {
                SafeDeleteDir(tempDir);
            }
        }

        public static InstallResult InstallLocalFile(string filePath, string gameDir, Func<string, bool> confirmWarn = null, bool skipSecurityScan = false)
        {
            if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
                return new InstallResult { Success = false, Message = "Game folder is not set." };

            // Client-side antivirus / scanner removed in v2.2.2; compute SHA-256 only.
            string localSha256;
            using (var fsHash = File.OpenRead(filePath))
                localSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(fsHash)).ToLowerInvariant();
            var report = new ScanReport { Sha256 = localSha256 };

            string rawName = Path.GetFileNameWithoutExtension(filePath);
            string safeSlug = new string(rawName.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray()).Trim('-');
            if (string.IsNullOrEmpty(safeSlug)) safeSlug = "mod";
            // Namespace local mods without ':' so IsValidModId() always accepts them
            string modId = $"local_{safeSlug}";
            if (modId.Length > 64) modId = modId[..64];

            string displayName = report.DetectedPlugins.FirstOrDefault()?.Name ?? rawName;
            string version = report.DetectedPlugins.FirstOrDefault()?.Version ?? "local";

            try
            {
                var manifest = LoadInstalled();
                if (manifest.Mods.ContainsKey(modId))
                    Uninstall(modId, gameDir);

                var installedFiles = AtomicExtractOrCopy(filePath, modId, gameDir);
                manifest = LoadInstalled();
                manifest.Mods[modId] = new InstalledModEntry
                {
                    ModId = modId,
                    Name = displayName,
                    Author = "Local",
                    Version = version,
                    Category = "Local",
                    Sha256 = report.Sha256,
                    IsEnabled = true,
                    IsLocal = true,
                    InstalledAtUtc = DateTime.UtcNow,
                    Files = installedFiles
                };
                SaveInstalled(manifest);
                SyncActiveProfileToggle(modId, true);
                return new InstallResult { Success = true, Report = report, Message = $"Installed local mod: {displayName}" };
            }
            catch (Exception ex)
            {
                return new InstallResult { Success = false, Report = report, Message = ex.Message };
            }
        }

        private static bool IsBepInExConfigRelPath(string relPath)
        {
            string norm = (relPath ?? "").Replace('/', '\\').TrimStart('\\');
            return norm.StartsWith(@"BepInEx\config\", StringComparison.OrdinalIgnoreCase);
        }

        private static void InstallBepInExPreservingConfigs(string zipPath, string gameDir)
        {
            string stageDir = Path.Combine(AppDataDir, "temp", $"bep_stage_{Guid.NewGuid():N}");
            try
            {
                Directory.CreateDirectory(stageDir);
                using (var zip = ZipFile.OpenRead(zipPath))
                {
                    foreach (var entry in zip.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name) && entry.FullName.EndsWith('/')) continue;
                        string raw = entry.FullName;
                        if (raw.Contains("..") || raw.Contains(':') || Path.IsPathRooted(raw) || raw.StartsWith('/') || raw.StartsWith('\\'))
                            throw new InvalidOperationException($"Zip Slip detected in BepInEx entry '{raw}'.");
                        string safeRel = raw.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
                        if (!IsPathInsideRoot(stageDir, Path.Combine(stageDir, safeRel), out string stagedDst))
                            throw new InvalidOperationException($"Zip Slip boundary escape in BepInEx entry '{raw}'.");
                        Directory.CreateDirectory(Path.GetDirectoryName(stagedDst));
                        entry.ExtractToFile(stagedDst, overwrite: true);
                    }
                }

                // Merge into gameDir without overwriting existing files inside BepInEx\config\
                foreach (var stagedFile in Directory.EnumerateFiles(stageDir, "*", SearchOption.AllDirectories))
                {
                    string relToStage = Path.GetRelativePath(stageDir, stagedFile);
                    string finalDst = Path.Combine(gameDir, relToStage);
                    if (!IsPathInsideRoot(gameDir, finalDst, out finalDst))
                        throw new InvalidOperationException($"Zip Slip boundary escape for '{relToStage}'.");
                    if (IsBepInExConfigRelPath(relToStage) && File.Exists(finalDst))
                        continue; // Preserve existing user config
                    Directory.CreateDirectory(Path.GetDirectoryName(finalDst));
                    File.Copy(stagedFile, finalDst, overwrite: true);
                }

                // Match NOMM default BepInEx.cfg when not already present
                string cfgDir = Path.Combine(gameDir, "BepInEx", "config");
                string cfgPath = Path.Combine(cfgDir, "BepInEx.cfg");
                if (!File.Exists(cfgPath))
                {
                    Directory.CreateDirectory(cfgDir);
                    File.WriteAllText(cfgPath, "[Chainloader]\nHideManagerGameObject = true\n");
                }
            }
            finally
            {
                SafeDeleteDir(stageDir);
            }
        }

        private static void ExtractArchiveSafely(
            string archivePath, string stageDir,
            out bool hasBepInExPrefix, out bool hasPluginsOrConfigPrefix,
            out bool anyDll, out bool anyNobp)
        {
            hasBepInExPrefix = false;
            hasPluginsOrConfigPrefix = false;
            anyDll = false;
            anyNobp = false;

            const int MaxEntries = 2000;
            const long MaxUncompressedBytes = 1536L * 1024 * 1024; // 1.5 GB bomb guard
            int entryCount = 0;
            long totalBytes = 0;

            string ext = Path.GetExtension(archivePath).ToLowerInvariant();
            if (ext == ".zip")
            {
                using var zip = ZipFile.OpenRead(archivePath);
                foreach (var entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name) && entry.FullName.EndsWith('/')) continue;
                    entryCount++;
                    if (entryCount > MaxEntries)
                        throw new InvalidOperationException($"Archive exceeds maximum allowed entry count ({MaxEntries}).");
                    totalBytes += entry.Length;
                    if (totalBytes > MaxUncompressedBytes)
                        throw new InvalidOperationException("Archive exceeds maximum uncompressed size limit (1.5 GB).");

                    string raw = entry.FullName;
                    if (raw.Contains("..") || raw.Contains(':') || Path.IsPathRooted(raw) || raw.StartsWith('/') || raw.StartsWith('\\'))
                        throw new InvalidOperationException($"Path traversal detected in archive entry '{raw}'.");
                    if (raw.StartsWith("BepInEx/", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("BepInEx\\", StringComparison.OrdinalIgnoreCase))
                        hasBepInExPrefix = true;
                    else if (raw.StartsWith("plugins/", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("plugins\\", StringComparison.OrdinalIgnoreCase) ||
                             raw.StartsWith("config/", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("config\\", StringComparison.OrdinalIgnoreCase))
                        hasPluginsOrConfigPrefix = true;

                    string eExt = Path.GetExtension(entry.Name).ToLowerInvariant();
                    if (eExt == ".dll") anyDll = true;
                    else if (eExt == ".nobp") anyNobp = true;

                    string safeRel = raw.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
                    if (!IsPathInsideRoot(stageDir, Path.Combine(stageDir, safeRel), out string stagedDst))
                        throw new InvalidOperationException($"Archive entry escaped staging folder: '{raw}'.");
                    Directory.CreateDirectory(Path.GetDirectoryName(stagedDst));
                    entry.ExtractToFile(stagedDst, overwrite: true);
                }
                return;
            }

            // Support .7z, .rar, .tar, .tar.gz, .tgz via SharpCompress
            using var archive = SharpCompress.Archives.ArchiveFactory.OpenArchive(archivePath);
            foreach (var entry in archive.Entries)
            {
                if (entry.IsDirectory) continue;
                entryCount++;
                if (entryCount > MaxEntries)
                    throw new InvalidOperationException($"Archive exceeds maximum allowed entry count ({MaxEntries}).");
                totalBytes += entry.Size;
                if (totalBytes > MaxUncompressedBytes)
                    throw new InvalidOperationException("Archive exceeds maximum uncompressed size limit (1.5 GB).");

                string raw = entry.Key ?? "";
                if (string.IsNullOrWhiteSpace(raw) || raw.Contains("..") || raw.Contains(':') || Path.IsPathRooted(raw) || raw.StartsWith('/') || raw.StartsWith('\\'))
                    throw new InvalidOperationException($"Path traversal detected in archive entry '{raw}'.");
                if (raw.StartsWith("BepInEx/", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("BepInEx\\", StringComparison.OrdinalIgnoreCase))
                    hasBepInExPrefix = true;
                else if (raw.StartsWith("plugins/", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("plugins\\", StringComparison.OrdinalIgnoreCase) ||
                         raw.StartsWith("config/", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("config\\", StringComparison.OrdinalIgnoreCase))
                    hasPluginsOrConfigPrefix = true;

                string eExt = Path.GetExtension(raw).ToLowerInvariant();
                if (eExt == ".dll") anyDll = true;
                else if (eExt == ".nobp") anyNobp = true;

                string safeRel = raw.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
                if (!IsPathInsideRoot(stageDir, Path.Combine(stageDir, safeRel), out string stagedDst))
                    throw new InvalidOperationException($"Archive entry escaped staging folder: '{raw}'.");
                Directory.CreateDirectory(Path.GetDirectoryName(stagedDst));
                using var inStream = entry.OpenEntryStream();
                using var outStream = File.Create(stagedDst);
                inStream.CopyTo(outStream);
            }
        }

        private static List<string> AtomicExtractOrCopy(string filePath, string modId, string gameDir, Action<List<string>> commitManifest = null, bool allowPatchers = false)
        {
            if (!IsValidModId(modId))
                throw new InvalidOperationException($"Rejected unsafe modId '{modId}'.");

            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            string bepInExRoot = Path.Combine(gameDir, "BepInEx");
            string pluginsRoot = Path.Combine(bepInExRoot, "plugins");
            string configRoot = Path.Combine(bepInExRoot, "config");
            string patchersRoot = Path.Combine(bepInExRoot, "patchers");
            string bpAddonsRoot = Path.Combine(pluginsRoot, "com.nikkorap.blueprinter", "addons");
            string stageDir = Path.Combine(AppDataDir, "temp", $"stage_{Guid.NewGuid():N}");
            var relFiles = new List<string>();

            try
            {
                Directory.CreateDirectory(stageDir);

                if (ext is ".dll" or ".nobp")
                {
                    string fileName = Path.GetFileName(filePath);
                    string targetDir = ext == ".nobp" ? bpAddonsRoot : pluginsRoot;
                    Directory.CreateDirectory(targetDir);
                    string fullDst = Path.Combine(targetDir, fileName);
                    if (!IsPathInsideRoot(targetDir, fullDst, out fullDst))
                        throw new InvalidOperationException("Target file escaped plugins root.");

                    // Remove any previously tracked files for this mod before writing the new version
                    RemovePreviousModFiles(modId, gameDir, excludeAbsPath: fullDst);
                    File.Copy(filePath, fullDst, overwrite: true);
                    relFiles.Add(Path.GetRelativePath(gameDir, fullDst));
                    commitManifest?.Invoke(relFiles);
                    return relFiles;
                }
                else if (ext is ".zip" or ".7z" or ".rar" or ".tar" or ".gz" or ".tgz")
                {
                    ExtractArchiveSafely(filePath, stageDir, out bool hasBepInExPrefix, out bool hasPluginsOrConfigPrefix, out bool anyDll, out bool anyNobp);

                    string extractRoot = hasBepInExPrefix
                        ? gameDir
                        : hasPluginsOrConfigPrefix
                            ? bepInExRoot
                            : (!anyDll && anyNobp ? bpAddonsRoot : pluginsRoot);
                    Directory.CreateDirectory(extractRoot);

                    // Clean previously tracked files on archive update so stale files don't linger
                    RemovePreviousModFiles(modId, gameDir);

                    foreach (var stagedFile in Directory.EnumerateFiles(stageDir, "*", SearchOption.AllDirectories))
                    {
                        string relToStage = Path.GetRelativePath(stageDir, stagedFile);
                        string finalDst = Path.Combine(extractRoot, relToStage);
                        if (!IsPathInsideRoot(extractRoot, finalDst, out finalDst))
                            throw new InvalidOperationException($"Zip Slip boundary escape for '{relToStage}'.");

                        // Strictly enforce allowed destinations inside BepInEx (never game root, Managed, or core)
                        bool insidePlugins = IsPathInsideRoot(pluginsRoot, finalDst, out _);
                        bool insideConfig = IsPathInsideRoot(configRoot, finalDst, out _);
                        bool insidePatchers = allowPatchers && IsPathInsideRoot(patchersRoot, finalDst, out _);
                        if (!insidePlugins && !insideConfig && !insidePatchers)
                        {
                            // Skip harmless documentation/image files commonly shipped at archive root (e.g. README_INSTALL.txt)
                            string eName = Path.GetFileName(relToStage).ToLowerInvariant();
                            string eExt = Path.GetExtension(eName);
                            if (eExt is ".txt" or ".md" or ".pdf" or ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" or ".license" ||
                                eName is "license" or "readme" or "changelog" or "credits" or "meta.json" or "manifest.json" or "package.json" or "version.json" or "thunderstore.toml" ||
                                (eExt == ".cfg" && relToStage.Replace('\\', '/').StartsWith("Presets/", StringComparison.OrdinalIgnoreCase)))
                            {
                                continue;
                            }
                            throw new InvalidOperationException($"Blocked unsafe archive entry outside BepInEx plugins/config: '{relToStage}'.");
                        }

                        string relToGame = Path.GetRelativePath(gameDir, finalDst);
                        if (IsBepInExConfigRelPath(relToGame))
                        {
                            // Preserve existing user configs; never track configs for deletion
                            if (!File.Exists(finalDst))
                            {
                                Directory.CreateDirectory(Path.GetDirectoryName(finalDst));
                                File.Copy(stagedFile, finalDst, overwrite: false);
                            }
                            continue;
                        }
                        Directory.CreateDirectory(Path.GetDirectoryName(finalDst));
                        File.Copy(stagedFile, finalDst, overwrite: true);
                        relFiles.Add(relToGame);
                    }

                    commitManifest?.Invoke(relFiles);
                    return relFiles;
                }
                else
                {
                    throw new InvalidOperationException($"Unsupported extension '{ext}'.");
                }
            }
            finally
            {
                if (Directory.Exists(stageDir)) SafeDeleteDir(stageDir);
            }
        }

        private static void RemovePreviousModFiles(string modId, string gameDir, string excludeAbsPath = null)
        {
            var prev = LoadInstalled();
            if (!prev.Mods.TryGetValue(modId, out var oldEntry) || oldEntry.Files == null) return;
            foreach (string rel in oldEntry.Files)
            {
                if (IsBepInExConfigRelPath(rel)) continue;
                try
                {
                    string abs = Path.Combine(gameDir, rel);
                    if (!string.IsNullOrEmpty(excludeAbsPath) && string.Equals(Path.GetFullPath(abs), Path.GetFullPath(excludeAbsPath), StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (File.Exists(abs)) File.Delete(abs);
                    if (File.Exists(abs + ".disabled")) File.Delete(abs + ".disabled");
                }
                catch { }
            }
        }

        public static void Uninstall(string modId, string gameDir)
        {
            var manifest = LoadInstalled();
            if (!manifest.Mods.TryGetValue(modId, out var entry)) return;

            string pluginsRoot = Path.Combine(gameDir, "BepInEx", "plugins");
            string patchersRoot = Path.Combine(gameDir, "BepInEx", "patchers");
            foreach (string rel in entry.Files)
            {
                if (IsBepInExConfigRelPath(rel)) continue;
                try
                {
                    // Allow uninstalling files inside BepInEx\plugins OR BepInEx\patchers (e.g. official NO-Bridge patcher)
                    string abs = Path.Combine(gameDir, rel);
                    string p = null;
                    if (!IsPathInsideRoot(pluginsRoot, abs, out p) && !IsPathInsideRoot(patchersRoot, abs, out p))
                        continue;
                    if (File.Exists(p)) File.Delete(p);
                    if (File.Exists(p + ".disabled")) File.Delete(p + ".disabled");
                }
                catch { }
            }

            SafeDeleteDirIfEmpty(Path.Combine(gameDir, "BepInEx", "plugins", "NOHub", modId));
            SafeDeleteDirIfEmpty(Path.Combine(gameDir, "BepInEx", "plugins", "com.nikkorap.blueprinter", "addons", $"NOHub_{modId}"));
            manifest.Mods.Remove(modId);
            SaveInstalled(manifest);
            SyncActiveProfileToggle(modId, false);
        }

        /// <summary>
        /// Matches unmanaged Game Folder mods against the loaded catalog by SHA-256 hash first,
        /// then by normalized filename/mod name. If hash matches -> adopts exact version.
        /// If hash differs -> adopts with detected/older version so Catalog & Installed show ↑ Update.
        /// </summary>
        public static int SyncGameFolderModsWithRegistry(string gameDir, IReadOnlyList<MergedModRecord> catalog)
        {
            if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir) || catalog == null || catalog.Count == 0)
                return 0;

            var shaLookup = new Dictionary<string, (MergedModRecord Rec, string Ver)>(StringComparer.OrdinalIgnoreCase);
            foreach (var rec in catalog)
            {
                if (rec?.Mod?.IsCore == true || rec?.Mod?.Versions == null) continue;
                foreach (var kv in rec.Mod.Versions)
                {
                    string h = (kv.Value?.Sha256 ?? "").Trim().ToLowerInvariant();
                    if (h.Length == 64 && !shaLookup.ContainsKey(h))
                        shaLookup[h] = (rec, kv.Key);
                }
            }

            static string Norm(string s)
            {
                if (string.IsNullOrWhiteSpace(s)) return "";
                string x = s.ToLowerInvariant();
                x = System.Text.RegularExpressions.Regex.Replace(x, @"[_.-]?v?\d+(\.\d+){1,3}$", "");
                x = System.Text.RegularExpressions.Regex.Replace(x, @"[^a-z0-9]", "");
                return x;
            }

            static string ExtractVerFromFile(string stem)
            {
                var m = System.Text.RegularExpressions.Regex.Match(stem, @"(\d+\.\d+(?:\.\d+)?)$");
                return m.Success ? m.Groups[1].Value : "0.0.0-local";
            }

            var manifest = LoadInstalled();
            var allOnDisk = GetAllInstalledIncludingGameScan(gameDir);
            int synced = 0;

            foreach (var item in allOnDisk)
            {
                if (item.IsCore || (!item.IsLocal && !item.IsDetectedExternal)) continue;
                if (item.Files == null || item.Files.Count == 0) continue;
                string relFile = item.Files[0];
                string absFile = Path.Combine(gameDir, relFile);
                if (!File.Exists(absFile)) continue;

                string actualSha = "";
                try
                {
                    using var fs = new FileStream(absFile, FileMode.Open, FileAccess.Read, FileShare.Read);
                    actualSha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(fs)).ToLowerInvariant();
                }
                catch { continue; }

                MergedModRecord matchedRec = null;
                string matchedVer = null;

                if (shaLookup.TryGetValue(actualSha, out var hit))
                {
                    matchedRec = hit.Rec;
                    matchedVer = hit.Ver;
                }
                else
                {
                    string stem = Path.GetFileNameWithoutExtension(absFile);
                    if (stem.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                        stem = Path.GetFileNameWithoutExtension(stem);
                    string nStem = Norm(stem);
                    if (nStem.Length >= 3)
                    {
                        foreach (var rec in catalog)
                        {
                            if (rec?.Mod?.IsCore == true) continue;
                            string nName = Norm(rec.Mod.Name);
                            string nId = Norm(rec.ModId);
                            bool assetMatch = rec.Mod.Versions?.Values.Any(v =>
                                !string.IsNullOrEmpty(v.DownloadUrl) &&
                                Norm(Path.GetFileNameWithoutExtension(v.DownloadUrl)) == nStem) == true;
                            if (assetMatch || (nName.Length >= 3 && (nStem == nName || nStem.StartsWith(nName, StringComparison.Ordinal))) ||
                                (nId.Length >= 3 && nStem == nId))
                            {
                                matchedRec = rec;
                                matchedVer = ExtractVerFromFile(stem);
                                break;
                            }
                        }
                    }
                }

                if (matchedRec == null || string.IsNullOrEmpty(matchedVer)) continue;
                if (manifest.Mods.ContainsKey(matchedRec.ModId)) continue;

                manifest.Mods[matchedRec.ModId] = new InstalledModEntry
                {
                    ModId = matchedRec.ModId,
                    Name = matchedRec.Mod.Name,
                    Author = matchedRec.Mod.Author,
                    Version = matchedVer,
                    Category = matchedRec.Mod.Category,
                    Sha256 = actualSha,
                    IsEnabled = item.IsEnabled,
                    IsLocal = false,
                    InstalledAtUtc = DateTime.UtcNow,
                    Files = item.Files
                };
                synced++;
            }

            if (synced > 0)
                SaveInstalled(manifest);
            return synced;
        }

        public static bool SetEnabled(string modId, bool enable, string gameDir, bool syncProfile = true, string reason = "SetEnabled")
        {
            var manifest = LoadInstalled();
            if (!manifest.Mods.TryGetValue(modId, out var entry)) return false;

            bool hadError = false;
            string bepInExRoot = Path.Combine(gameDir, "BepInEx");
            for (int i = 0; i < entry.Files.Count; i++)
            {
                if (!IsPathInsideRoot(bepInExRoot, Path.Combine(gameDir, entry.Files[i]), out string abs))
                    continue;
                try
                {
                    if (enable && abs.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                    {
                        string next = abs[..^".disabled".Length];
                        if (File.Exists(abs))
                        {
                            File.Move(abs, next, true);
                            LogFileAction("ENABLE", reason, abs, next);
                        }
                        entry.Files[i] = Path.GetRelativePath(gameDir, next);
                    }
                    else if (!enable && (abs.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || abs.EndsWith(".nobp", StringComparison.OrdinalIgnoreCase)))
                    {
                        string next = abs + ".disabled";
                        if (File.Exists(abs))
                        {
                            File.Move(abs, next, true);
                            LogFileAction("DISABLE", reason, abs, next);
                        }
                        entry.Files[i] = Path.GetRelativePath(gameDir, next);
                    }
                }
                catch
                {
                    hadError = true;
                }
            }

            // Bug #53 fix: do not flip UI state when a running game locks the DLL
            if (hadError) return false;

            entry.IsEnabled = enable;
            SaveInstalled(manifest);
            if (syncProfile) SyncActiveProfileToggle(modId, enable);
            return true;
        }

        public static int CompareVersions(string a, string b)
        {
            if (Version.TryParse(NormalizeVer(a), out var va) && Version.TryParse(NormalizeVer(b), out var vb))
                return va.CompareTo(vb);
            return string.Compare(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeVer(string v)
        {
            if (string.IsNullOrWhiteSpace(v)) return "0.0.0";
            string core = v.Trim().TrimStart('v', 'V').Split('-')[0];
            return core;
        }

        private static void SafeDeleteDir(string path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { }
        }

        private static void SafeDeleteDirIfEmpty(string path)
        {
            try { if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path); } catch { }
        }
    }
}
