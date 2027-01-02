using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NOHub.Models
{
    public sealed class ModsRegistry
    {
        [JsonPropertyName("schema_version")]
        public int SchemaVersion { get; set; } = 2;

        [JsonPropertyName("next_id")]
        public int NextId { get; set; } = 1;

        [JsonPropertyName("updated_at")]
        public string UpdatedAt { get; set; } = "";

        [JsonPropertyName("mods")]
        public Dictionary<string, RegistryMod> Mods { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class RegistryMod
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        [JsonPropertyName("author")]
        public string Author { get; set; } = "";

        [JsonPropertyName("owner_github_id")]
        public long OwnerGithubId { get; set; }

        [JsonPropertyName("origin_id")]
        public string OriginId { get; set; } = "";

        [JsonPropertyName("category")]
        public string Category { get; set; } = "Other";

        [JsonPropertyName("is_core")]
        public bool IsCore { get; set; }

        [JsonPropertyName("core_type")]
        public string CoreType { get; set; } = "";

        [JsonPropertyName("core_badge")]
        public string CoreBadge { get; set; } = "";

        [JsonPropertyName("description")]
        public string Description { get; set; } = "";

        [JsonPropertyName("icon")]
        public string Icon { get; set; } = "";

        [JsonPropertyName("screenshots")]
        public List<string> Screenshots { get; set; } = new();

        [JsonPropertyName("published_at")]
        public string PublishedAt { get; set; } = "";

        [JsonPropertyName("is_prerelease")]
        public bool IsPrerelease { get; set; }

        [JsonPropertyName("verified")]
        public bool Verified { get; set; }

        [JsonPropertyName("signature")]
        public string Signature { get; set; } = "";

        [JsonPropertyName("updated_at")]
        public string UpdatedAt { get; set; } = "";

        [JsonPropertyName("discussion_issue_number")]
        public int? DiscussionIssueNumber { get; set; }

        [JsonPropertyName("discussion_url")]
        public string DiscussionUrl { get; set; } = "";

        [JsonPropertyName("is_ai_assisted")]
        public bool IsAiAssisted { get; set; }

        [JsonPropertyName("preview_3d_url")]
        public string Preview3dUrl { get; set; } = "";

        [JsonPropertyName("preview_3d_models")]
        public List<Preview3dModelEntry> Preview3dModels { get; set; } = new();

        [JsonPropertyName("versions")]
        public Dictionary<string, RegistryVersion> Versions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class Preview3dModelEntry
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        [JsonPropertyName("url")]
        public string Url { get; set; } = "";
    }

    public sealed class RemoteRepositoriesConfig
    {
        [JsonPropertyName("schema_version")]
        public int SchemaVersion { get; set; } = 1;

        [JsonPropertyName("latest_app_version")]
        public string LatestAppVersion { get; set; } = "1.1.0";

        [JsonPropertyName("min_app_version")]
        public string MinAppVersion { get; set; } = "1.1.0";

        [JsonPropertyName("max_custom_repositories")]
        public int MaxCustomRepositories { get; set; } = 3;

        [JsonPropertyName("repositories")]
        public List<RemoteRepoEntry> Repositories { get; set; } = new();
    }

    public sealed class RemoteRepoEntry
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        [JsonPropertyName("url")]
        public string Url { get; set; } = "";

        [JsonPropertyName("is_official")]
        public bool IsOfficial { get; set; }

        [JsonPropertyName("is_enabled")]
        public bool IsEnabled { get; set; } = true;
    }

    public sealed class RegistryVersion
    {
        [JsonPropertyName("download_url")]
        public string DownloadUrl { get; set; } = "";

        [JsonPropertyName("sha256")]
        public string Sha256 { get; set; } = "";

        [JsonPropertyName("size_bytes")]
        public long SizeBytes { get; set; }

        [JsonPropertyName("game_version")]
        public string GameVersion { get; set; } = "0.35";

        [JsonPropertyName("dependencies")]
        public List<string> Dependencies { get; set; } = new();

        [JsonPropertyName("conflicts")]
        public List<string> Conflicts { get; set; } = new();

        [JsonPropertyName("dlls_scanned")]
        public int DllsScanned { get; set; }

        [JsonPropertyName("changelog")]
        public string Changelog { get; set; } = "";

        [JsonPropertyName("published_at")]
        public string PublishedAt { get; set; } = "";

        [JsonPropertyName("is_prerelease")]
        public bool IsPrerelease { get; set; }

        [JsonPropertyName("verified")]
        public bool Verified { get; set; }

        [JsonPropertyName("source_verified")]
        public bool? SourceVerified { get; set; }

        [JsonPropertyName("verification_tier")]
        public string VerificationTier { get; set; } = "";

        [JsonPropertyName("additional_files")]
        public List<RegistryFileAsset> AdditionalFiles { get; set; } = new();

        [JsonPropertyName("signature")]
        public string Signature { get; set; } = "";
    }

    public sealed class RegistryFileAsset
    {
        [JsonPropertyName("url")]
        public string Url { get; set; } = "";

        [JsonPropertyName("sha256")]
        public string Sha256 { get; set; } = "";

        [JsonPropertyName("size_bytes")]
        public long SizeBytes { get; set; }
    }

    public sealed class RegistryStatsFile
    {
        [JsonPropertyName("updated_at")]
        public string UpdatedAt { get; set; } = "";

        [JsonPropertyName("mods")]
        public Dictionary<string, ModStats> Mods { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class ModStats
    {
        [JsonPropertyName("downloads_total")]
        public long DownloadsTotal { get; set; }

        [JsonPropertyName("downloads_day")]
        public long DownloadsDay { get; set; }

        [JsonPropertyName("downloads_week")]
        public long DownloadsWeek { get; set; }

        [JsonPropertyName("downloads_month")]
        public long DownloadsMonth { get; set; }

        [JsonPropertyName("downloads_year")]
        public long DownloadsYear { get; set; }

        [JsonPropertyName("likes")]
        public int Likes { get; set; }

        [JsonPropertyName("dislikes")]
        public int Dislikes { get; set; }

        [JsonPropertyName("comments")]
        public int Comments { get; set; }
    }

    public sealed class NewsFeedItem
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = "update"; // "new" or "update"

        [JsonPropertyName("mod_id")]
        public string ModId { get; set; } = "";

        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        [JsonPropertyName("author")]
        public string Author { get; set; } = "";

        [JsonPropertyName("version")]
        public string Version { get; set; } = "";

        [JsonPropertyName("category")]
        public string Category { get; set; } = "Other";

        [JsonPropertyName("changelog")]
        public string Changelog { get; set; } = "";

        [JsonPropertyName("timestamp")]
        public string Timestamp { get; set; } = "";

        [JsonPropertyName("source")]
        public string Source { get; set; } = "NOHub Official";
    }

    public sealed class NewsFeedFile
    {
        [JsonPropertyName("updated_at")]
        public string UpdatedAt { get; set; } = "";

        [JsonPropertyName("items")]
        public List<NewsFeedItem> Items { get; set; } = new();
    }

    public sealed class RepositorySource
    {
        public string Name { get; set; } = "";
        public string Url { get; set; } = "";
        public bool IsEnabled { get; set; } = true;
        public bool IsOfficial { get; set; }
        public bool IsManaged { get; set; }
    }

    public sealed class ProfilesStore
    {
        public string ActiveProfile { get; set; } = "Default";
        public Dictionary<string, List<string>> Profiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, ProfileDefinition> ProfilesV2 { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class ProfileDefinition
    {
        public string Name { get; set; } = "Default";
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public List<ProfileModRecord> Mods { get; set; } = new();
    }

    public sealed class ProfileModRecord
    {
        public string ModId { get; set; } = "";
        public string Name { get; set; } = "";
        public string Version { get; set; } = "";
        public bool IsEnabled { get; set; } = true;
        public bool IsCore { get; set; }
        public string CoreType { get; set; } = "";
        public string SourceUrl { get; set; } = "";
        public string FilePath { get; set; } = "";
    }

    public sealed class InstalledManifest
    {
        public Dictionary<string, InstalledModEntry> Mods { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class InstalledModEntry
    {
        public string ModId { get; set; } = "";
        public string Name { get; set; } = "";
        public string Author { get; set; } = "";
        public string Version { get; set; } = "1.0.0";
        public string Category { get; set; } = "Other";
        public string Sha256 { get; set; } = "";
        public bool IsEnabled { get; set; } = true;
        public bool IsLocal { get; set; }
        public bool IsCore { get; set; }
        public bool IsDetectedExternal { get; set; }
        public DateTime InstalledAtUtc { get; set; } = DateTime.UtcNow;
        public List<string> Files { get; set; } = new(); // relative to GameDir
    }

    public sealed class HubConfig
    {
        public const string OfficialRepoSlug = "nonze-inz8/NOHUB";
        public const string OfficialRegistryUrl = "https://raw.githubusercontent.com/nonze-inz8/NOHUB/main/registry/mods.json";

        public string GameDir { get; set; } = "";
        public List<RepositorySource> Repositories { get; set; } = new();

        public bool AutoCheckUpdatesOnLaunch { get; set; } = true;
        public bool MinimizeToTrayOnClose { get; set; } = false;
        public bool InstallToActiveProfile { get; set; } = true;
        public string AccentColorHex { get; set; } = "#E8631A";
        public string Theme { get; set; } = "Dark";
        public bool VerifySha256BeforeInstall { get; set; } = true;
        public bool AntivirusRemovedNoticeAccepted { get; set; } = false;
        public string DefaultLaunchMode { get; set; } = ""; // "", "Modded", or "Vanilla"

        public void EnsureDefaultRepository()
        {
            Repositories ??= new List<RepositorySource>();
            if (Repositories.Count == 0)
            {
                Repositories.Add(new RepositorySource
                {
                    Name = "NOHub Official",
                    Url = OfficialRegistryUrl,
                    IsEnabled = true,
                    IsOfficial = true
                });
            }
        }
    }
}
