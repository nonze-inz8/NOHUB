using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using NOHub.Models;
using NOHub.Services;

namespace NOHub
{
    public sealed class CatalogCardVm : INotifyPropertyChanged
    {
        public MergedModRecord Record { get; set; }
        public string ModId => Record.ModId;
        public RegistryMod Raw => Record.Mod;
        public string Name => Raw.Name;
        public string Category => Raw.Category;
        public Brush CategoryBg => GetCategoryBrush(Raw.Category, 0xCC, 0x10, 0x20, 0x30, isBg: true);
        public Brush CategoryFg => GetCategoryBrush(Raw.Category, 0xFF, 0x93, 0xC5, 0xFD, isFg: true);
        public Brush CategoryBorder => GetCategoryBrush(Raw.Category, 0x88, 0x60, 0xA5, 0xFA);
        public Brush FallbackIconBg => Raw.IsCore ? CoreDefBg : CategoryBg;
        public Brush FallbackIconBorder => Raw.IsCore ? CoreDefBorder : CategoryBorder;
        public Brush FallbackIconFg => Raw.IsCore ? CoreDefFg : CategoryFg;
        public Geometry FallbackIconGeo => GetCategoryGeometry(Raw.Category, Raw.IsCore);

        public static Geometry GetCategoryGeometry(string category, bool isCore = false)
        {
            if (isCore) return (Geometry)Application.Current.FindResource("GeoShield");
            string key = (category ?? "").Trim().ToLowerInvariant() switch
            {
                "vehicles" => "GeoVehicles",
                "weapons"  => "GeoWeapons",
                "ui/hud"   => "GeoUi",
                "sound"    => "GeoSound",
                "maps"     => "GeoMaps",
                "scripts"  => "GeoScripts",
                "server"   => "GeoServer",
                _          => "GeoOther"
            };
            return (Geometry)Application.Current.FindResource(key);
        }

        public Visibility OfficialBadgeVisibility => Record.IsOfficial ? Visibility.Visible : Visibility.Collapsed;
        public Visibility VerifiedCommunityBadgeVisibility
        {
            get
            {
                if (Record.IsOfficial) return Visibility.Collapsed;
                if (!string.IsNullOrEmpty(LatestVersion) && Raw.Versions != null &&
                    Raw.Versions.TryGetValue(LatestVersion, out var lv) && lv.Verified)
                    return Visibility.Visible;
                return Visibility.Collapsed;
            }
        }

        public string LatestGameVersion
        {
            get
            {
                if (!string.IsNullOrEmpty(LatestVersion) && Raw.Versions != null && Raw.Versions.TryGetValue(LatestVersion, out var v))
                    return (v.GameVersion ?? "").Trim();
                return "";
            }
        }
        public bool IsOutdatedGameVersion =>
            !Raw.IsCore &&
            !string.IsNullOrEmpty(LatestGameVersion) &&
            ModInstallService.CompareVersions(LatestGameVersion, "0.35") < 0;
        public Visibility OutdatedGameBadgeVisibility => IsOutdatedGameVersion ? Visibility.Visible : Visibility.Collapsed;
        public string OutdatedGameBadgeText => IsOutdatedGameVersion ? $"For {LatestGameVersion}" : "";

        public static bool IsLightTheme { get; set; }
        public static readonly Dictionary<string, Brush> CategoryBrushCache = new(StringComparer.OrdinalIgnoreCase);

        public static Brush GetCategoryBrush(string category, byte alpha, byte dr, byte dg, byte db, bool isBg = false, bool isFg = false)
        {
            string key = $"{(IsLightTheme ? "L" : "D")}|{category}|{alpha}|{isBg}|{isFg}";
            if (CategoryBrushCache.TryGetValue(key, out var cached)) return cached;

            var (r, g, b) = (category ?? "").Trim().ToLowerInvariant() switch
            {
                "vehicles" => ((byte)0x02, (byte)0x84, (byte)0xC7), // Sky Blue
                "weapons"  => ((byte)0xDC, (byte)0x26, (byte)0x26), // Coral Red
                "ui/hud"   => ((byte)0x0D, (byte)0x94, (byte)0x88), // Teal
                "sound"    => ((byte)0xDB, (byte)0x27, (byte)0x77), // Pink
                "maps"     => ((byte)0x05, (byte)0x96, (byte)0x69), // Emerald
                "scripts"  => ((byte)0xD9, (byte)0x77, (byte)0x06), // Amber
                "server"   => ((byte)0x7C, (byte)0x3A, (byte)0xED), // Violet
                _          => ((byte)0x64, (byte)0x74, (byte)0x8B), // Slate
            };
            SolidColorBrush brush;
            if (IsLightTheme)
            {
                brush = isBg
                    ? new SolidColorBrush(Color.FromArgb(0xFF, (byte)(r / 8 + 220), (byte)(g / 8 + 222), (byte)(b / 8 + 226)))
                    : isFg
                        ? new SolidColorBrush(Color.FromArgb(0xFF, (byte)(r * 0.72), (byte)(g * 0.72), (byte)(b * 0.72)))
                        : new SolidColorBrush(Color.FromArgb(0x66, r, g, b));
            }
            else
            {
                var (dr2, dg2, db2) = (category ?? "").Trim().ToLowerInvariant() switch
                {
                    "vehicles" => ((byte)0x38, (byte)0xBD, (byte)0xF8),
                    "weapons"  => ((byte)0xF8, (byte)0x71, (byte)0x71),
                    "ui/hud"   => ((byte)0x2D, (byte)0xD4, (byte)0xBF),
                    "sound"    => ((byte)0xF4, (byte)0x72, (byte)0xB6),
                    "maps"     => ((byte)0x34, (byte)0xD3, (byte)0x99),
                    "scripts"  => ((byte)0xFB, (byte)0xBF, (byte)0x24),
                    "server"   => ((byte)0xA7, (byte)0x8B, (byte)0xFA),
                    _          => ((byte)0x94, (byte)0xA3, (byte)0xB8),
                };
                brush = isBg
                    ? new SolidColorBrush(Color.FromArgb(0xD8, (byte)(dr2 / 5 + 8), (byte)(dg2 / 5 + 10), (byte)(db2 / 5 + 14)))
                    : isFg
                        ? new SolidColorBrush(Color.FromArgb(0xFF, (byte)Math.Min(255, dr2 + 35), (byte)Math.Min(255, dg2 + 35), (byte)Math.Min(255, db2 + 35)))
                        : new SolidColorBrush(Color.FromArgb(alpha, dr2, dg2, db2));
            }
            brush.Freeze();
            CategoryBrushCache[key] = brush;
            return brush;
        }
        public string Description => string.IsNullOrWhiteSpace(Raw.Description) ? "No description provided." : Raw.Description;
        public string Initials
        {
            get
            {
                string n = (Raw.Name ?? "M").Trim();
                return n.Length >= 2 ? n[..2].ToUpperInvariant() : n.ToUpperInvariant();
            }
        }
        public ImageSource IconSource { get; set; }
        public Visibility InitialsVisibility => IconSource == null ? Visibility.Visible : Visibility.Collapsed;
        public Visibility IconVisibility => IconSource != null ? Visibility.Visible : Visibility.Collapsed;
        public bool IsCore => Raw.IsCore;
        public Visibility CoreBadgeVisibility => Raw.IsCore ? Visibility.Visible : Visibility.Collapsed;
        public Visibility AiBadgeVisibility => Raw.IsAiAssisted ? Visibility.Visible : Visibility.Collapsed;
        public string CoreBadgeText => string.IsNullOrWhiteSpace(Raw.CoreBadge) ? "Core" : Raw.CoreBadge;
        public string VersionShort => string.IsNullOrEmpty(SelectedVersion) ? "" : $"v{SelectedVersion}";
        public string DownloadsShortNum => FormatCompact(Record.Stats.DownloadsTotal);
        public string MetaShort => $"by {Raw.Author}  •  {FormatCompact(Record.Stats.DownloadsTotal)} downloads";
        public string AuthorLineCompact => $"by {Raw.Author}";
        public string InlineBadgeText => Raw.IsCore ? CoreBadgeText : (string.IsNullOrWhiteSpace(Raw.Category) ? "Other" : Raw.Category);
        private static readonly Brush CoreReqBg = FreezeBrush(new SolidColorBrush(Color.FromArgb(0x28, 0xDC, 0x26, 0x26)));
        private static readonly Brush CoreDefBg = FreezeBrush(new SolidColorBrush(Color.FromArgb(0xFF, 0x1B, 0x1B, 0x21)));
        private static readonly Brush CoreReqBorder = FreezeBrush(new SolidColorBrush(Color.FromArgb(0x5C, 0xF8, 0x71, 0x71)));
        private static readonly Brush CoreDefBorder = FreezeBrush(new SolidColorBrush(Color.FromArgb(0xFF, 0x34, 0x34, 0x3E)));
        private static readonly Brush CoreReqFg = FreezeBrush(new SolidColorBrush(Color.FromRgb(0xFC, 0xA5, 0xA5)));
        private static readonly Brush CoreDefFg = FreezeBrush(new SolidColorBrush(Color.FromRgb(0xD4, 0xD4, 0xD8)));
        private static Brush FreezeBrush(SolidColorBrush b) { b.Freeze(); return b; }

        private static readonly Brush NeutralCatBg = FreezeBrush(new SolidColorBrush(Color.FromRgb(0x20, 0x24, 0x2A)));
        private static readonly Brush NeutralCatBorder = FreezeBrush(new SolidColorBrush(Color.FromRgb(0x2E, 0x34, 0x3D)));
        private static readonly Brush NeutralCatFg = FreezeBrush(new SolidColorBrush(Color.FromRgb(0xB8, 0xBF, 0xC9)));

        public Brush InlineBadgeBg => Raw.IsCore
            ? (string.Equals(CoreBadgeText, "Required", StringComparison.OrdinalIgnoreCase) ? CoreReqBg : CoreDefBg)
            : CategoryBg;
        public Brush InlineBadgeBorder => Raw.IsCore
            ? (string.Equals(CoreBadgeText, "Required", StringComparison.OrdinalIgnoreCase) ? CoreReqBorder : CoreDefBorder)
            : CategoryBorder;
        public Brush InlineBadgeFg => Raw.IsCore
            ? (string.Equals(CoreBadgeText, "Required", StringComparison.OrdinalIgnoreCase) ? CoreReqFg : CoreDefFg)
            : CategoryFg;

        public string AuthorLine => Raw.IsCore
            ? $"Official Core  ·  by {Raw.Author}"
            : $"#{ModId}  ·  by {Raw.Author}  ·  {Record.SourceName}";
        public string AuthorShort => $"by {Raw.Author}";
        public string DownloadsShort => $"⬇ {FormatCompact(Record.Stats.DownloadsTotal)}";
        public string StatsLine => $"⬇ {Record.Stats.DownloadsTotal:N0} downloads";
        public string GameVersionBadge
        {
            get
            {
                if (!string.IsNullOrEmpty(SelectedVersion) && Raw.Versions.TryGetValue(SelectedVersion, out var v))
                    return $"NO {v.GameVersion}";
                return "NO 0.35";
            }
        }
        public List<string> Versions { get; set; } = new();
        public string LatestVersion => ModInstallService.GetPreferredStableVersion(Raw);

        private string selectedVersion;
        public string SelectedVersion
        {
            get => selectedVersion;
            set
            {
                selectedVersion = value;
                Notify(nameof(SelectedVersion));
                Notify(nameof(GameVersionBadge));
                NotifyActions();
            }
        }

        private bool isBusy;
        public bool IsBusy
        {
            get => isBusy;
            set { isBusy = value; Notify(nameof(IsBusy)); NotifyActions(); }
        }

        private string progressText = "0%";
        public string ProgressText
        {
            get => progressText;
            set { progressText = value; Notify(nameof(ProgressText)); }
        }

        public bool IsInstalled { get; set; }
        public string InstalledVersion { get; set; }

        private bool isEnabled = true;
        public bool IsEnabled
        {
            get => isEnabled;
            set { isEnabled = value; Notify(nameof(IsEnabled)); }
        }

        public bool HasUpdate => IsInstalled &&
                                 !Raw.IsCore &&
                                 !string.IsNullOrEmpty(InstalledVersion) &&
                                 !string.IsNullOrEmpty(LatestVersion) &&
                                 ModInstallService.CompareVersions(LatestVersion, InstalledVersion) > 0;

        public Visibility BusyVisibility => IsBusy ? Visibility.Visible : Visibility.Collapsed;
        public Visibility InstalledControlsVisibility => !IsBusy && IsInstalled && !HasUpdate ? Visibility.Visible : Visibility.Collapsed;
        public Visibility CardToggleVisibility => !Raw.IsCore ? Visibility.Visible : Visibility.Collapsed;
        public Visibility CardCoreLockVisibility => Raw.IsCore ? Visibility.Visible : Visibility.Collapsed;
        public Visibility CardDeleteVisibility => !Raw.IsCore ? Visibility.Visible : Visibility.Collapsed;
        public Visibility UpdateBtnVisibility => !IsBusy && HasUpdate ? Visibility.Visible : Visibility.Collapsed;
        public Visibility DownloadBtnVisibility => !IsBusy && !IsInstalled ? Visibility.Visible : Visibility.Collapsed;

        public void NotifyActions()
        {
            Notify(nameof(HasUpdate));
            Notify(nameof(BusyVisibility));
            Notify(nameof(InstalledControlsVisibility));
            Notify(nameof(CardDeleteVisibility));
            Notify(nameof(UpdateBtnVisibility));
            Notify(nameof(DownloadBtnVisibility));
        }

        private static string FormatCompact(long n) =>
            n >= 1_000_000 ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.#}M", n / 1_000_000.0) :
            n >= 1_000 ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.#}K", n / 1_000.0) :
            n.ToString(System.Globalization.CultureInfo.InvariantCulture);

        public event PropertyChangedEventHandler PropertyChanged;
        private void Notify(string p) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));

        public void NotifyThemeChanged()
        {
            Notify(nameof(CategoryBg));
            Notify(nameof(CategoryFg));
            Notify(nameof(CategoryBorder));
            Notify(nameof(FallbackIconBg));
            Notify(nameof(FallbackIconBorder));
            Notify(nameof(FallbackIconFg));
            Notify(nameof(InlineBadgeBg));
            Notify(nameof(InlineBadgeBorder));
            Notify(nameof(InlineBadgeFg));
        }
    }

    public sealed class InstalledRowVm : INotifyPropertyChanged
    {
        public InstalledModEntry Entry { get; set; }
        public string ModId => Entry.ModId;
        public string Name => Entry.Name;
        public string Initials
        {
            get
            {
                string n = (Entry.Name ?? "M").Trim();
                return n.Length >= 2 ? n[..2].ToUpperInvariant() : n.ToUpperInvariant();
            }
        }
        public string VersionText
        {
            get
            {
                string v = (Entry.Version ?? "").Trim();
                if (string.Equals(v, "dll", StringComparison.OrdinalIgnoreCase)) return "DLL";
                if (string.Equals(v, "nobp", StringComparison.OrdinalIgnoreCase)) return "NOBP";
                return string.IsNullOrEmpty(v) ? "—" : $"v{v}";
            }
        }
        public string SourceName { get; set; } = "";
        public string ShortHash => Entry.IsCore
            ? "Core (Protected)"
            : !string.IsNullOrWhiteSpace(SourceName)
                ? SourceName
                : Entry.IsDetectedExternal
                    ? "Game Folder"
                    : Entry.IsLocal ? "Local" : "Registry";

        private static Brush Frozen(byte a, byte r, byte g, byte b)
        {
            var br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            br.Freeze();
            return br;
        }
        private static readonly Brush CoreBgBrush = Frozen(0x28, 0xFB, 0xBF, 0x24);
        private static readonly Brush ExtBgBrush = Frozen(0x22, 0x3B, 0x82, 0xF6);
        private static readonly Brush RegBgBrush = Frozen(0x18, 0x34, 0xD3, 0x99);
        private static readonly Brush CoreBdBrush = Frozen(0x66, 0xFB, 0xBF, 0x24);
        private static readonly Brush ExtBdBrush = Frozen(0x55, 0x3B, 0x82, 0xF6);
        private static readonly Brush RegBdBrush = Frozen(0x44, 0x34, 0xD3, 0x99);
        private static readonly Brush CoreFgBrush = Frozen(0xFF, 0xFB, 0xBF, 0x24);
        private static readonly Brush ExtFgBrush = Frozen(0xFF, 0x60, 0xA5, 0xFA);
        private static readonly Brush RegFgBrush = Frozen(0xFF, 0x34, 0xD3, 0x99);

        public Brush BadgeBg => Entry.IsCore ? CoreBgBrush : Entry.IsDetectedExternal ? ExtBgBrush : RegBgBrush;
        public Brush BadgeBorder => Entry.IsCore ? CoreBdBrush : Entry.IsDetectedExternal ? ExtBdBrush : RegBdBrush;
        public Brush BadgeFg => Entry.IsCore ? CoreFgBrush : Entry.IsDetectedExternal ? ExtFgBrush : RegFgBrush;

        public string SubText => Entry.IsCore
            ? $"Official Runtime · by {Entry.Author}"
            : Entry.IsDetectedExternal
                ? $"Game Folder · {Entry.Files.Count} {(Entry.Files.Count == 1 ? "file" : "files")}"
                : $"{(Entry.IsLocal ? "Local" : "Registry")} · {Entry.Files.Count} {(Entry.Files.Count == 1 ? "file" : "files")} · {Entry.Author}";

        public bool CanToggle => !Entry.IsCore;
        public Visibility ToggleVisibility => Entry.IsCore ? Visibility.Collapsed : Visibility.Visible;
        public Visibility CoreLockVisibility => Entry.IsCore ? Visibility.Visible : Visibility.Collapsed;
        public bool IsOfficial { get; set; }
        public Visibility OfficialBadgeVisibility => IsOfficial ? Visibility.Visible : Visibility.Collapsed;
        public Visibility RemoveVisibility => Entry.IsCore ? Visibility.Collapsed : Visibility.Visible;

        public Geometry FallbackIconGeo => CatalogCardVm.GetCategoryGeometry(Entry.Category, Entry.IsCore);
        public Brush FallbackIconBg => Entry.IsCore ? CoreBgBrush : CatalogCardVm.GetCategoryBrush(Entry.Category, 0xCC, 0x10, 0x20, 0x30, isBg: true);
        public Brush FallbackIconBorder => Entry.IsCore ? CoreBdBrush : CatalogCardVm.GetCategoryBrush(Entry.Category, 0x88, 0x60, 0xA5, 0xFA);
        public Brush FallbackIconFg => Entry.IsCore ? CoreFgBrush : CatalogCardVm.GetCategoryBrush(Entry.Category, 0xFF, 0x93, 0xC5, 0xFD, isFg: true);

        public void NotifyThemeChanged()
        {
            Notify(nameof(FallbackIconBg));
            Notify(nameof(FallbackIconBorder));
            Notify(nameof(FallbackIconFg));
            Notify(nameof(BadgeBg));
            Notify(nameof(BadgeBorder));
            Notify(nameof(BadgeFg));
        }

        public bool IsEnabled
        {
            get => Entry.IsEnabled;
            set { Entry.IsEnabled = value; Notify(nameof(IsEnabled)); Notify(nameof(RowOpacity)); }
        }

        private string latestVersion = "";
        public string LatestVersion
        {
            get => latestVersion;
            set { latestVersion = value ?? ""; Notify(nameof(LatestVersion)); Notify(nameof(UpdateButtonText)); }
        }

        private bool hasUpdate;
        public bool HasUpdate
        {
            get => hasUpdate;
            set { hasUpdate = value; Notify(nameof(HasUpdate)); Notify(nameof(UpdateVisibility)); }
        }

        private bool isUpdating;
        public bool IsUpdating
        {
            get => isUpdating;
            set { isUpdating = value; Notify(nameof(IsUpdating)); Notify(nameof(UpdateButtonText)); }
        }

        private string updateProgressText = "0%";
        public string UpdateProgressText
        {
            get => updateProgressText;
            set { updateProgressText = value; Notify(nameof(UpdateProgressText)); Notify(nameof(UpdateButtonText)); }
        }

        public Visibility UpdateVisibility => (HasUpdate || IsUpdating) ? Visibility.Visible : Visibility.Collapsed;
        public string UpdateButtonText => IsUpdating
            ? UpdateProgressText
            : (!string.IsNullOrEmpty(LatestVersion) ? $"↑ v{LatestVersion}" : "↑ Update");

        public double RowOpacity => Entry.IsEnabled ? 1.0 : 0.45;

        public event PropertyChangedEventHandler PropertyChanged;
        private void Notify(string p) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
    }

    public sealed class NewsRowVm : INotifyPropertyChanged
    {
        public NewsFeedItem Item { get; set; }
        public string ModId => Item.ModId ?? "";
        public string SourceName => string.IsNullOrWhiteSpace(Item.Source) ? "NOHub Official" : Item.Source;
        public string Name => string.IsNullOrWhiteSpace(Item.Name) ? $"Mod #{Item.ModId}" : Item.Name;
        public string VersionText => string.IsNullOrWhiteSpace(Item.Version) ? "" : $"v{Item.Version}";
        public string AuthorText => string.IsNullOrWhiteSpace(Item.Author) ? "" : $"by {Item.Author}";
        public string Changelog => string.IsNullOrWhiteSpace(Item.Changelog) ? "Release published to NOHub." : Item.Changelog;
        public string DateText
        {
            get
            {
                if (DateTime.TryParse(Item.Timestamp, out var dt))
                    return dt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
                return Item.Timestamp ?? "";
            }
        }
        private bool IsNew => string.Equals(Item.Type, "new", StringComparison.OrdinalIgnoreCase);
        public string TypeLabel => IsNew ? "RELEASE" : "UPDATE";
        public string NewsKey => $"{Item.ModId}|{Item.Version}|{Item.Timestamp}";
        private bool isUnread;
        public bool IsUnread
        {
            get => isUnread;
            set { isUnread = value; Notify(nameof(IsUnread)); Notify(nameof(UnreadVisibility)); }
        }
        public Visibility UnreadVisibility => IsUnread ? Visibility.Visible : Visibility.Collapsed;
        private static Brush Frozen(byte a, byte r, byte g, byte b) { var br = new SolidColorBrush(Color.FromArgb(a, r, g, b)); br.Freeze(); return br; }
        private static readonly Brush NewBg = Frozen(0x22, 0x34, 0xD3, 0x99);
        private static readonly Brush NewBd = Frozen(0x55, 0x34, 0xD3, 0x99);
        private static readonly Brush NewFg = Frozen(0xFF, 0x34, 0xD3, 0x99);
        private static readonly Brush UpdBg = Frozen(0x22, 0x02, 0x84, 0xC7);
        private static readonly Brush UpdBd = Frozen(0x55, 0x38, 0xBD, 0xF8);
        private static readonly Brush UpdFg = Frozen(0xFF, 0x38, 0xBD, 0xF8);
        public Brush TypeBg => IsNew ? NewBg : UpdBg;
        public Brush TypeBorder => IsNew ? NewBd : UpdBd;
        public Brush TypeFg => IsNew ? NewFg : UpdFg;

        private bool isInstalled;
        public bool IsInstalled
        {
            get => isInstalled;
            set { isInstalled = value; Notify(nameof(IsInstalled)); Notify(nameof(CanInstall)); Notify(nameof(ActionButtonText)); Notify(nameof(ActionButtonStyle)); }
        }
        private bool isBusy;
        public bool IsBusy
        {
            get => isBusy;
            set { isBusy = value; Notify(nameof(IsBusy)); Notify(nameof(CanInstall)); Notify(nameof(ActionButtonText)); }
        }
        private string busyLabel = "0%";
        public string BusyLabel
        {
            get => busyLabel;
            set { busyLabel = value; Notify(nameof(BusyLabel)); Notify(nameof(ActionButtonText)); }
        }
        public bool CanInstall => !IsBusy && !IsInstalled && !string.IsNullOrEmpty(ModId);
        public string ActionButtonText => IsBusy ? BusyLabel : IsInstalled ? "✓ Installed" : "Install";
        public Style ActionButtonStyle => (Style)Application.Current.FindResource(IsInstalled ? "InstalledBtn" : "PrimaryBtn");

        public event PropertyChangedEventHandler PropertyChanged;
        private void Notify(string p) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
    }

    public sealed class RepoRowVm
    {
        public RepositorySource Source { get; set; }
        public RepoFetchStatus FetchStatus { get; set; }
        public string Name => Source.Name;
        public string Url => Source.Url;
        public bool IsEnabled { get => Source.IsEnabled; set => Source.IsEnabled = value; }
        public Visibility OfficialVisibility => Source.IsOfficial ? Visibility.Visible : Visibility.Collapsed;
        public Visibility CommunityVisibility => Source.IsOfficial ? Visibility.Collapsed : Visibility.Visible;
        public Visibility RemoveVisibility => Source.IsOfficial ? Visibility.Collapsed : Visibility.Visible;

        private static Brush Frozen(byte a, byte r, byte g, byte b) { var br = new SolidColorBrush(Color.FromArgb(a, r, g, b)); br.Freeze(); return br; }
        private static readonly Brush OnlineBrush = Frozen(0xFF, 0x34, 0xD3, 0x99);
        private static readonly Brush OfflineBrush = Frozen(0xFF, 0xF8, 0x71, 0x71);
        private static readonly Brush MutedBrush = Frozen(0xFF, 0x76, 0x7F, 0x8C);

        public string StatusText
        {
            get
            {
                if (!Source.IsEnabled) return "Disabled";
                if (FetchStatus == null) return "Pending…";
                return FetchStatus.IsOnline ? $"Online · {FetchStatus.ModCount} mods" : "Offline";
            }
        }
        public string StatusTooltip
        {
            get
            {
                if (!Source.IsEnabled) return "Repository is turned off";
                if (FetchStatus == null) return "Not fetched yet";
                return FetchStatus.IsOnline
                    ? $"Loaded {FetchStatus.ModCount} mod(s)"
                    : (string.IsNullOrWhiteSpace(FetchStatus.Error) ? "Could not reach repository" : FetchStatus.Error);
            }
        }
        public Brush StatusDotBrush => !Source.IsEnabled || FetchStatus == null ? MutedBrush : FetchStatus.IsOnline ? OnlineBrush : OfflineBrush;
        public Brush StatusFgBrush => !Source.IsEnabled || FetchStatus == null ? MutedBrush : FetchStatus.IsOnline ? OnlineBrush : OfflineBrush;
    }

    public partial class MainWindow : Window
    {
        private static readonly (string Name, string GeoKey)[] Categories =
        {
            ("All",      "GeoAll"),
            ("Vehicles", "GeoVehicles"),
            ("Weapons",  "GeoWeapons"),
            ("UI/HUD",   "GeoUi"),
            ("Sound",    "GeoSound"),
            ("Maps",     "GeoMaps"),
            ("Scripts",  "GeoScripts"),
            ("Server",   "GeoServer"),
            ("Other",    "GeoOther")
        };
        private static readonly string[] SortOptions = { "Newest", "Last Updated", "Popular: Day", "Popular: Week", "Popular: Month", "Popular: Year", "Popular: All Time" };

        private readonly Dictionary<string, BitmapImage> iconCache = new(StringComparer.OrdinalIgnoreCase);

        private HubConfig config;
        private ProfilesStore profiles;
        private List<MergedModRecord> mergedMods = new();
        private List<MergedModRecord> filteredCatalogRecords = new();
        private int renderedCatalogCount;
        private const int CatalogPageSize = 48;
        private string selectedCategory = "All";
        private readonly ObservableCollection<NewsRowVm> newsItems = new();
        private readonly ObservableCollection<CatalogCardVm> catalogItems = new();
        private readonly ObservableCollection<InstalledRowVm> installedItems = new();
        private readonly ObservableCollection<ServerRowVm> serverItems = new();
        private List<DiscoveredServer> allDiscoveredServers = new();
        private List<SteamFriendInfo> allSteamFriends = new();
        private bool hasQueriedServersOnce;
        private bool isLoadingServers;
        private readonly ObservableCollection<RepoRowVm> repoItems = new();
        private System.Windows.Forms.NotifyIcon trayIcon;
        private bool isRealExit;
        private bool isRefreshingUi;
        private bool hasUnsavedProfileChanges;
        private bool isUpdatingApp;
        private ModInstallService.AppReleaseInfo pendingAppRelease;
        private System.Windows.Threading.DispatcherTimer statusResetTimer;
        private System.Windows.Threading.DispatcherTimer newsAutoReadTimer;
        private System.Windows.Threading.DispatcherTimer liveSyncTimer;
        private string lastSyncSlotKey = "";
        private bool wasViewingNews;
        private static readonly string CurrentAppVersion =
            typeof(MainWindow).Assembly.GetName().Version is Version v ? $"{v.Major}.{v.Minor}.{v.Build}" : "2.0.2";

        private static readonly string[] SplashTips =
        {
            "Never save love for old age, or wheel brakes for the end of the runway.",
            "Do not stand near the bomb. Especially if it's measured in kilotons.",
            "Flying is the second greatest thrill known to man. Landing is the first.",
            "Speed is life. Altitude is life insurance.",
            "There are old pilots, and there are bold pilots. There are no old, bold pilots.",
            "Any landing you can walk away from is a good landing.",
            "If the enemy is in range, so are you.",
            "When in doubt, pull the ejection handle. The jet is insured; your dignity is not.",
            "No battle plan survives first contact with a Stratolance battery.",
            "Gravity always wins in the end. Your job is just to delay the meeting.",
            "Remember: missiles don't care how expensive your paint job is.",
            "Always check your six. Someone else already is.",
            "Cut your afterburner before popping flares — IR missiles love hot exhaust.",
            "Turn 90 degrees perpendicular to an enemy radar to notch it and break the lock.",
            "Flying below the radar horizon behind hills breaks locks for free.",
            "High-altitude launches give your radar missiles dramatically more kinetic range.",
            "Destroy enemy radar vehicles first — blind SAM launchers are harmless.",
            "Watch your AoA in low-speed dogfights — stalling low leaves no room to recover.",
            "Never underestimate a CI-22 Cricket hiding in the trees.",
            "The SAH-46 Chicane thrives on ambush tactics: peek, fire, and vanish.",
            "The EW-25 Medusa doesn't need kills to turn the tide — jam the radar network.",
            "Victory favors the pilot who remembered to retract the landing gear.",
            "Clean profiles prevent mod conflicts. Save your favorite loadouts with one click.",
            "Telemetry synced, checksums verified, hangar doors opening..."
        };

        public static readonly DependencyProperty CatalogColumnsProperty =
            DependencyProperty.Register(nameof(CatalogColumns), typeof(int), typeof(MainWindow), new PropertyMetadata(4));

        public int CatalogColumns
        {
            get => (int)GetValue(CatalogColumnsProperty);
            set => SetValue(CatalogColumnsProperty, value);
        }

        public static readonly DependencyProperty InstalledGridColumnsProperty =
            DependencyProperty.Register(nameof(InstalledGridColumns), typeof(int), typeof(MainWindow), new PropertyMetadata(4));

        public int InstalledGridColumns
        {
            get => (int)GetValue(InstalledGridColumnsProperty);
            set => SetValue(InstalledGridColumnsProperty, value);
        }

        private System.Windows.Threading.DispatcherTimer resizeDebounceTimer;
        private double pendingResizeWidth;

        private void CatalogScroll_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            pendingResizeWidth = e.NewSize.Width;
            if (resizeDebounceTimer == null)
            {
                resizeDebounceTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
                resizeDebounceTimer.Tick += (_, _) =>
                {
                    resizeDebounceTimer.Stop();
                    double availCat = Math.Max(200, pendingResizeWidth - 252);
                    int catCols = availCat >= 1480 ? 6 : availCat >= 1200 ? 5 : availCat >= 920 ? 4 : availCat >= 660 ? 3 : availCat >= 420 ? 2 : 1;
                    if (CatalogColumns != catCols) CatalogColumns = catCols;

                    double availInst = Math.Max(200, pendingResizeWidth - 40);
                    int instCols = availInst >= 1480 ? 6 : availInst >= 1200 ? 5 : availInst >= 920 ? 4 : availInst >= 660 ? 3 : 2;
                    if (InstalledGridColumns != instCols) InstalledGridColumns = instCols;
                };
            }
            resizeDebounceTimer.Stop();
            resizeDebounceTimer.Start();
        }

        private void SafeCloseDetailDialog()
        {
            var dlg = activeDetailDialog;
            if (dlg == null) return;
            activeDetailDialog = null;
            if (dlg.IsClosing) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (!dlg.IsClosing && dlg.IsLoaded)
                        dlg.Close();
                }
                catch { }
            }));
        }

        private void Header_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                return;
            }
            if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
            {
                try { DragMove(); } catch { }
            }
        }

        private void MainWindow_Activated(object sender, EventArgs e)
        {
            if (activeDetailDialog != null && !activeDetailDialog.IsActive && !activeDetailDialog.IsClosing)
                SafeCloseDetailDialog();
        }

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public MainWindow()
        {
            InitializeComponent();
            var wa = SystemParameters.WorkArea;
            // Open cleanly at 1280x740 (4 columns) on 1080p+, shrink safely on smaller displays
            Width = Math.Min(1280, Math.Max(1024, Math.Round(wa.Width * 0.90)));
            Height = Math.Min(740, Math.Max(640, Math.Round(wa.Height * 0.88)));
            config = ModInstallService.LoadConfig();
            profiles = ModInstallService.LoadProfiles();
            try
            {
                if (Process.GetProcessesByName("NuclearOption").Length == 0)
                    ServerBrowserService.RestoreVanillaHeldPlugins(config.GameDir);
            }
            catch { }

            SettingsGameDir.Text = string.IsNullOrWhiteSpace(config.GameDir) ? "Not detected — click Browse" : config.GameDir;
            SettingsAppVersionText.Text = $"NOHub v{CurrentAppVersion}";
            SettingsUpdateStatus.Text = $"✓ Up to date (v{CurrentAppVersion})";
            ChkAutoUpdate.IsChecked = config.AutoCheckUpdatesOnLaunch;
            ChkMinimizeTray.IsChecked = config.MinimizeToTrayOnClose;
            ChkActiveProfile.IsChecked = config.InstallToActiveProfile;
            UpdatePlayButtonTooltip();

            InitColorWheel();
            if (!string.IsNullOrWhiteSpace(config.AccentColorHex) && TryParseHexColor(config.AccentColorHex, out Color savedAccent))
                ApplyAccentColor(savedAccent, saveConfig: false, syncWheel: true);
            else
                ApplyAccentColor(Color.FromRgb(0xE8, 0x63, 0x1A), saveConfig: false, syncWheel: true);

            NewsList.ItemsSource = newsItems;
            CatalogList.ItemsSource = catalogItems;
            AnimateContentEnter(CatalogList);
            InstalledList.ItemsSource = installedItems;
            InstalledGrid.ItemsSource = installedItems;
            RepoList.ItemsSource = repoItems;
            LogsList.ItemsSource = logItems;
            LogFilterBox.ItemsSource = new[] { "All Logs", "BepInEx", "Unity Player", "Errors Only" };
            LogFilterBox.SelectedIndex = 0;

            _ = Task.Run(() =>
            {
                try
                {
                    var p = ModInstallService.LoadProfiles();
                    string prof = string.IsNullOrWhiteSpace(p?.ActiveProfile) ? "Default" : p.ActiveProfile;
                    GameLogArchiveService.CollectLogs(config.GameDir, prof);
                }
                catch { }
            });

            SortFilterBox.ItemsSource = SortOptions;
            SortFilterBox.SelectedIndex = 0;
            SourceFilterBox.ItemsSource = new[] { "All Sources" };
            SourceFilterBox.SelectedIndex = 0;
            GameVerFilterBox.ItemsSource = new[] { "All Versions", "0.35", "0.34" };
            GameVerFilterBox.SelectedIndex = 0;
            AiFilterBox.ItemsSource = new[] { "All AI", "No AI", "AI Only" };
            AiFilterBox.SelectedIndex = 0;

            string initTheme = string.Equals(config.Theme, "Light", StringComparison.OrdinalIgnoreCase) ? "Light" : "Dark";
            if (initTheme == "Light") ThemeLightBtn.IsChecked = true; else ThemeDarkBtn.IsChecked = true;
            ApplyTheme(initTheme, saveConfig: false);

            SplashTipText.Text = SplashTips[new Random().Next(SplashTips.Length)];

            BuildCategoryPills();
            RefreshReposList();
            SetupTrayIcon();

            Loaded += async (_, _) =>
            {
                SmoothScrollHelper.Attach(NewsScroll);
                SmoothScrollHelper.Attach(CatalogScroll);
                SmoothScrollHelper.Attach(InstalledScroll);
                SmoothScrollHelper.Attach(SettingsView);
                await RunBootSplashAsync();
                if (!config.AntivirusRemovedNoticeAccepted)
                {
                    ShowAntivirusRemovedNoticeDialog();
                    config.AntivirusRemovedNoticeAccepted = true;
                    ModInstallService.SaveConfig(config);
                }
                _ = RefreshNewsAsync();
                StartLiveSyncTimer();
                if (config.AutoCheckUpdatesOnLaunch)
                    await CheckForUpdatesAsync(silent: true);
            };
        }

        private async Task RunBootSplashAsync()
        {
            void SetSplash(int pct, string label)
            {
                SplashPctText.Text = $"{pct}%";
                SplashLabelText.Text = label;
                SplashBarFill.Width = Math.Max(0, 380.0 * pct / 100.0);
            }

            SetSplash(18, "RESTORING PROFILE");
            ModInstallService.EnsureDefaultProfileInitialized(config.GameDir);
            hasUnsavedProfileChanges = false;
            UpdateSaveProfileButton();
            RefreshProfilesCombo();
            UpdateEnvironmentBadges();
            RefreshInstalled();

            SetSplash(42, "SYNCING REPOSITORIES");
            var repoTask = ModInstallService.SyncRemoteRepositoriesAsync(config);
            var revTask = ModInstallService.FetchAndEnforceRevokedAsync(config.GameDir);
            await Task.WhenAll(repoTask, revTask);
            RefreshReposList();

            var revokedHits = revTask.Result;
            if (revokedHits.Count > 0)
            {
                RefreshInstalled();
                string details = string.Join("\n", revokedHits.Select(r => $"• {r.Name} v{r.Version}: {r.Reason}"));
                var ans = MessageBox.Show(
                    $"NOHub Kill-Switch disabled {revokedHits.Count} revoked malicious mod(s):\n\n{details}\n\nDelete these files now?",
                    "Security Alert — Revoked Mod Disabled",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (ans == MessageBoxResult.Yes)
                {
                    foreach (var r in revokedHits)
                        ModInstallService.Uninstall(r.ModId, config.GameDir);
                    RefreshInstalled();
                }
            }

            SetSplash(62, "FETCHING REGISTRY");
            var fetchTask = RefreshCatalogAsync();
            int animPct = 62;
            while (!fetchTask.IsCompleted && animPct < 94)
            {
                await Task.Delay(55);
                animPct += 3;
                SetSplash(Math.Min(94, animPct), "FETCHING REGISTRY");
            }
            await fetchTask;

            SetSplash(100, "READY");

            var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
            var fade = new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease };
            fade.Completed += (_, _) =>
            {
                BootSplashOverlay.Visibility = Visibility.Collapsed;
                if (GetAllUpdatableRecords().Count > 0)
                    OpenUpdatesDialog();
            };
            BootSplashOverlay.BeginAnimation(OpacityProperty, fade);
        }

        private List<CatalogCardVm> GetAllUpdatableRecords()
        {
            var list = new List<CatalogCardVm>();
            var installed = ModInstallService.LoadInstalled();
            foreach (var rec in mergedMods)
            {
                if (rec?.Mod == null || rec.Mod.IsCore || rec.Mod.Versions == null || rec.Mod.Versions.Count == 0) continue;
                string preferred = ModInstallService.GetPreferredStableVersion(rec.Mod);
                if (string.IsNullOrEmpty(preferred)) continue;
                var (isInst, _, instVer) = ModInstallService.GetInstallState(rec.ModId, rec.Mod, preferred, installed, config.GameDir);
                if (!isInst || string.IsNullOrEmpty(instVer) || ModInstallService.CompareVersions(preferred, instVer) <= 0) continue;

                var existingVm = catalogItems.FirstOrDefault(c => string.Equals(c.ModId, rec.ModId, StringComparison.OrdinalIgnoreCase));
                if (existingVm != null)
                {
                    list.Add(existingVm);
                }
                else
                {
                    var vers = rec.Mod.Versions.Keys.OrderByDescending(v => v, Comparer<string>.Create(ModInstallService.CompareVersions)).ToList();
                    list.Add(BuildCatalogCardVm(rec, vers, installed));
                }
            }
            return list;
        }

        private void OpenUpdatesDialog()
        {
            var updatable = GetAllUpdatableRecords();
            if (updatable.Count == 0) return;

            var dlg = new UpdatesAvailableDialog(updatable, config.GameDir, config, onStateChanged: () =>
            {
                UpdateEnvironmentBadges();
                RefreshInstalled();
                SyncCatalogInstallStates();
                int remaining = GetAllUpdatableRecords().Count;
                if (remaining > 0)
                {
                    UpdateAllBtn.Visibility = Visibility.Visible;
                    UpdateAllBtn.Content = $"Update All ({remaining})";
                }
                else
                {
                    UpdateAllBtn.Visibility = Visibility.Collapsed;
                }
            })
            {
                Owner = this
            };
            SetModalBackdrop(true);
            try
            {
                dlg.ShowDialog();
            }
            finally
            {
                SetModalBackdrop(false);
            }
        }

        private void UpdateSaveProfileButton()
        {
            if (SaveProfileBtn == null) return;
            if (hasUnsavedProfileChanges)
            {
                SaveProfileBtn.Content = "Save *";
                SaveProfileBtn.Style = (Style)FindResource("PrimaryBtn");
            }
            else
            {
                SaveProfileBtn.Content = "Save";
                SaveProfileBtn.Style = (Style)FindResource("SecondaryBtn");
            }
        }

        private void SaveProfileBtn_Click(object sender, RoutedEventArgs e)
        {
            profiles = ModInstallService.LoadProfiles();
            ModInstallService.SaveProfileSnapshot(profiles.ActiveProfile, config.GameDir, mergedMods);
            hasUnsavedProfileChanges = false;
            UpdateSaveProfileButton();
            SetStatus($"Saved profile '{profiles.ActiveProfile}' to profiles.json");
        }

        private void InstalledViewMode_Changed(object sender, RoutedEventArgs e)
        {
            if (InstalledList == null || InstalledGrid == null) return;
            bool isGrid = InstalledGridViewBtn.IsChecked == true;
            InstalledList.Visibility = isGrid ? Visibility.Collapsed : Visibility.Visible;
            InstalledGrid.Visibility = isGrid ? Visibility.Visible : Visibility.Collapsed;
        }

        private void SetupTrayIcon()
        {
            try
            {
                trayIcon = new System.Windows.Forms.NotifyIcon
                {
                    Text = "NOHub — Nuclear Option Mod Manager",
                    Visible = false
                };
                var res = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
                if (res != null)
                    trayIcon.Icon = new System.Drawing.Icon(res.Stream);

                var menu = new System.Windows.Forms.ContextMenuStrip();
                menu.Items.Add("Open NOHub", null, (_, _) => Dispatcher.Invoke(RestoreFromTray));
                menu.Items.Add("Exit", null, (_, _) => Dispatcher.Invoke(() =>
                {
                    isRealExit = true;
                    trayIcon.Visible = false;
                    trayIcon.Dispose();
                    Application.Current.Shutdown();
                }));
                trayIcon.ContextMenuStrip = menu;
                trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(RestoreFromTray);
            }
            catch { }
        }

        private void RestoreFromTray()
        {
            Show();
            WindowState = WindowState.Normal;
            Activate();
            if (trayIcon != null) trayIcon.Visible = false;
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (config.MinimizeToTrayOnClose && !isRealExit && trayIcon != null)
            {
                e.Cancel = true;
                Hide();
                trayIcon.Visible = true;
                return;
            }
            if (trayIcon != null)
            {
                trayIcon.Visible = false;
                trayIcon.Dispose();
                trayIcon = null;
            }
            iconCache.Clear();
            base.OnClosing(e);
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr handle, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MINMAXINFO
        {
            public POINT ptReserved;
            public POINT ptMaxSize;
            public POINT ptMaxPosition;
            public POINT ptMinTrackSize;
            public POINT ptMaxTrackSize;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        private IntPtr WndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_GETMINMAXINFO = 0x0024;
            const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
            if (msg == WM_GETMINMAXINFO)
            {
                var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
                IntPtr monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
                if (monitor != IntPtr.Zero)
                {
                    var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                    if (GetMonitorInfo(monitor, ref mi))
                    {
                        RECT rcWork = mi.rcWork;
                        RECT rcMon = mi.rcMonitor;
                        mmi.ptMaxPosition.X = Math.Abs(rcWork.Left - rcMon.Left);
                        mmi.ptMaxPosition.Y = Math.Abs(rcWork.Top - rcMon.Top);
                        mmi.ptMaxSize.X = Math.Abs(rcWork.Right - rcWork.Left);
                        mmi.ptMaxSize.Y = Math.Abs(rcWork.Bottom - rcWork.Top);
                        var dpi = VisualTreeHelper.GetDpi(this);
                        mmi.ptMinTrackSize.X = (int)Math.Ceiling(MinWidth * dpi.DpiScaleX);
                        mmi.ptMinTrackSize.Y = (int)Math.Ceiling(MinHeight * dpi.DpiScaleY);
                        Marshal.StructureToPtr(mmi, lParam, true);
                        handled = true;
                    }
                }
            }
            return IntPtr.Zero;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                int dark = 1, round = 2;
                DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
                DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
                HwndSource.FromHwnd(hwnd)?.AddHook(WndProcHook);
            }
            catch { }
        }

        private void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
        private void Maximize_Click(object sender, RoutedEventArgs e)
        {
            if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
            else SystemCommands.MaximizeWindow(this);
        }
        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        private void Window_StateChanged(object sender, EventArgs e)
        {
            if (MaxIconPath != null)
                MaxIconPath.Opacity = WindowState == WindowState.Maximized ? 1.0 : 0.85;
        }

        private static string GetCurrentSyncSlotKey()
        {
            var utc = DateTime.UtcNow;
            // Sync 1 minute after the :07 / :37 UTC GitHub batch cycle
            int slot = utc.Minute >= 38 ? 1 : utc.Minute >= 8 ? 0 : -1;
            if (slot < 0)
            {
                var prev = utc.AddHours(-1);
                return $"{prev:yyyy-MM-dd-HH}-1";
            }
            return $"{utc:yyyy-MM-dd-HH}-{slot}";
        }

        private void StartLiveSyncTimer()
        {
            lastSyncSlotKey = GetCurrentSyncSlotKey();
            liveSyncTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
            liveSyncTimer.Tick += async (_, _) =>
            {
                string curSlot = GetCurrentSyncSlotKey();
                if (curSlot == lastSyncSlotKey) return;
                if (catalogItems.Any(c => c.IsBusy)) return;
                lastSyncSlotKey = curSlot;
                try
                {
                    await RefreshCatalogAsync();
                    await RefreshNewsAsync();
                    SetStatus("Catalog & News synced");
                }
                catch { }
            };
            liveSyncTimer.Start();
        }

        private void UpdateNewsTabBadge()
        {
            int unread = newsItems.Count(n => n.IsUnread);
            if (TabNewsBtn != null)
                TabNewsBtn.Content = unread > 0 ? $"News ({unread})" : "News";
        }

        private void MarkAllVisibleNewsRead()
        {
            var keys = new List<string>();
            foreach (var vm in newsItems)
            {
                if (vm.IsUnread)
                {
                    vm.IsUnread = false;
                    keys.Add(vm.NewsKey);
                }
            }
            if (keys.Count > 0)
                ModInstallService.MarkNewsRead(keys);
            UpdateNewsTabBadge();
        }

        private void NavTab_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;
            UIElement target = TabNewsBtn.IsChecked == true ? NewsView
                             : TabCatalogBtn.IsChecked == true ? CatalogView
                             : TabInstalledBtn.IsChecked == true ? InstalledView
                             : TabServersBtn.IsChecked == true ? ServersView
                             : TabLogsBtn.IsChecked == true ? LogsView
                             : SettingsView;

            bool enteringNews = target == NewsView;
            if (wasViewingNews && !enteringNews)
            {
                newsAutoReadTimer?.Stop();
                MarkAllVisibleNewsRead();
            }
            if (enteringNews && !wasViewingNews)
            {
                if (newsAutoReadTimer == null)
                {
                    newsAutoReadTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
                    newsAutoReadTimer.Tick += (_, _) =>
                    {
                        newsAutoReadTimer.Stop();
                        if (TabNewsBtn.IsChecked == true)
                            MarkAllVisibleNewsRead();
                    };
                }
                newsAutoReadTimer.Stop();
                if (newsItems.Any(n => n.IsUnread))
                    newsAutoReadTimer.Start();
            }
            wasViewingNews = enteringNews;

            NewsView.Visibility = target == NewsView ? Visibility.Visible : Visibility.Collapsed;
            CatalogView.Visibility = target == CatalogView ? Visibility.Visible : Visibility.Collapsed;
            InstalledView.Visibility = target == InstalledView ? Visibility.Visible : Visibility.Collapsed;
            ServersView.Visibility = target == ServersView ? Visibility.Visible : Visibility.Collapsed;
            LogsView.Visibility = target == LogsView ? Visibility.Visible : Visibility.Collapsed;
            SettingsView.Visibility = target == SettingsView ? Visibility.Visible : Visibility.Collapsed;

            if (target == ServersView)
            {
                EnsureServerFiltersInitialized();
                if (!hasQueriedServersOnce && !isLoadingServers)
                {
                    hasQueriedServersOnce = true;
                    _ = RefreshServersAsync();
                }
            }

            if (target == LogsView)
            {
                RefreshLogsView();
                _ = Task.Run(() =>
                {
                    try
                    {
                        var p = ModInstallService.LoadProfiles();
                        string prof = string.IsNullOrWhiteSpace(p?.ActiveProfile) ? "Default" : p.ActiveProfile;
                        var (added, _) = GameLogArchiveService.CollectLogs(config.GameDir, prof);
                        if (added > 0) Dispatcher.Invoke(() => { if (TabLogsBtn?.IsChecked == true) RefreshLogsView(); });
                    }
                    catch { }
                });
            }

            target.Opacity = 0;
            var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
            target.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
        }

        private async void RefreshNews_Click(object sender, RoutedEventArgs e) => await RefreshNewsAsync();

        private MergedModRecord FindRecordForNews(string modId, string name, string sourceName)
        {
            if (mergedMods.Count == 0) return null;
            string id = (modId ?? "").Trim();
            string nomnomId = string.IsNullOrEmpty(id)
                ? ""
                : "nomnom_" + System.Text.RegularExpressions.Regex.Replace(id, @"[^a-zA-Z0-9._-]", "_");
            if (nomnomId.Length > 64) nomnomId = nomnomId[..64];

            bool HasSource(MergedModRecord r) => r.HasSourceName(sourceName);

            if (!string.IsNullOrEmpty(id))
            {
                var exact = mergedMods.FirstOrDefault(r => string.Equals(r.ModId, id, StringComparison.OrdinalIgnoreCase) && HasSource(r))
                         ?? mergedMods.FirstOrDefault(r => string.Equals(r.ModId, id, StringComparison.OrdinalIgnoreCase))
                         ?? mergedMods.FirstOrDefault(r => string.Equals(r.ModId, nomnomId, StringComparison.OrdinalIgnoreCase) && HasSource(r))
                         ?? mergedMods.FirstOrDefault(r => string.Equals(r.ModId, nomnomId, StringComparison.OrdinalIgnoreCase));
                if (exact != null) return exact;
            }
            if (!string.IsNullOrWhiteSpace(name))
            {
                return mergedMods.FirstOrDefault(r => string.Equals(r.Mod.Name, name, StringComparison.OrdinalIgnoreCase) && HasSource(r))
                    ?? mergedMods.FirstOrDefault(r => string.Equals(r.Mod.Name, name, StringComparison.OrdinalIgnoreCase));
            }
            return null;
        }

        private async Task RefreshNewsAsync()
        {
            var items = await ModInstallService.FetchNewsAsync(mergedMods);
            var installed = ModInstallService.LoadInstalled();
            var readKeys = ModInstallService.LoadReadNewsKeys();
            newsItems.Clear();
            // Always sort newest first (descending timestamp)
            foreach (var it in items.OrderByDescending(i => i.Timestamp ?? "", StringComparer.OrdinalIgnoreCase))
            {
                var rec = FindRecordForNews(it.ModId, it.Name, it.Source);
                if (rec != null && (string.IsNullOrWhiteSpace(it.Author) || string.Equals(it.Author, "Community", StringComparison.OrdinalIgnoreCase)))
                    it.Author = rec.Mod.Author;

                bool isInst = false;
                if (rec != null)
                {
                    var latest = rec.Mod.Versions?.Keys.OrderByDescending(v => v, Comparer<string>.Create(ModInstallService.CompareVersions)).FirstOrDefault() ?? it.Version;
                    var (inst, _, _) = ModInstallService.GetInstallState(rec.ModId, rec.Mod, latest, installed, config.GameDir);
                    isInst = inst;
                }
                if (!isInst)
                {
                    isInst = installed.Mods.Values.Any(e =>
                        string.Equals(e.ModId, it.ModId, StringComparison.OrdinalIgnoreCase) ||
                        (!string.IsNullOrWhiteSpace(it.Name) && string.Equals(e.Name, it.Name, StringComparison.OrdinalIgnoreCase)));
                }
                string key = $"{it.ModId}|{it.Version}|{it.Timestamp}";
                newsItems.Add(new NewsRowVm { Item = it, IsInstalled = isInst, IsUnread = !readKeys.Contains(key) });
            }
            if (NewsEmpty != null)
                NewsEmpty.Visibility = newsItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateNewsTabBadge();
        }

        private async void NewsInstall_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is not Button btn || btn.Tag is not NewsRowVm vm || string.IsNullOrEmpty(vm.ModId)) return;
            if (vm.IsUnread) { vm.IsUnread = false; ModInstallService.MarkNewsRead(new[] { vm.NewsKey }); }
            var rec = FindRecordForNews(vm.ModId, vm.Name, vm.SourceName);
            if (rec == null)
            {
                SetStatus($"Mod '{vm.Name}' is not in active repositories.", warn: true);
                return;
            }
            var vers = rec.Mod.Versions.Keys.OrderByDescending(v => v, Comparer<string>.Create(ModInstallService.CompareVersions)).ToList();
            if (vers.Count == 0) return;
            string verKey = vers.Contains(vm.Item.Version, StringComparer.OrdinalIgnoreCase) ? vm.Item.Version : vers[0];
            var ver = rec.Mod.Versions[verKey];

            vm.IsBusy = true;
            vm.BusyLabel = "0%";
            try
            {
                var prog = new Progress<(int Percent, string Label)>(p => vm.BusyLabel = p.Label);
                var res = await ModInstallService.InstallFromRegistryAsync(
                    rec.ModId, rec.Mod, verKey, ver, config.GameDir, prog,
                    installToActiveProfile: config.InstallToActiveProfile,
                    verifySha256: true,
                    isOfficialSource: rec.IsOfficial,
                    confirmWarn: ConfirmGuardWarn,
                    skipSecurityScan: true);
                vm.IsInstalled = res.Success;
                SetStatus(res.Message, warn: !res.Success);
                UpdateEnvironmentBadges();
                RefreshInstalled();
                SyncCatalogInstallStates();
            }
            finally
            {
                vm.IsBusy = false;
            }
        }

        private void InstalledItem_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.Tag is not InstalledRowVm vm) return;
            static string NormModKey(string s)
            {
                if (string.IsNullOrWhiteSpace(s)) return "";
                string x = s.ToLowerInvariant();
                x = System.Text.RegularExpressions.Regex.Replace(x, @"[_.-]?v?\d+(\.\d+){1,3}$", "");
                return System.Text.RegularExpressions.Regex.Replace(x, @"[^a-z0-9]", "");
            }
            string vmNorm = NormModKey(vm.Name);
            var rec = mergedMods.FirstOrDefault(r => string.Equals(r.ModId, vm.ModId, StringComparison.OrdinalIgnoreCase))
                   ?? mergedMods.FirstOrDefault(r => string.Equals(r.Mod.Name, vm.Name, StringComparison.OrdinalIgnoreCase))
                   ?? (vmNorm.Length >= 3 ? mergedMods.FirstOrDefault(r =>
                   {
                       string rn = NormModKey(r.Mod.Name);
                       return (rn.Length >= 3 && (vmNorm == rn || vmNorm.StartsWith(rn, StringComparison.Ordinal) || rn.StartsWith(vmNorm, StringComparison.Ordinal))) ||
                              r.Mod.Versions.Values.Any(v => !string.IsNullOrEmpty(v.DownloadUrl) && NormModKey(System.IO.Path.GetFileNameWithoutExtension(v.DownloadUrl)) == vmNorm);
                   }) : null);
            if (rec == null)
            {
                SetStatus($"No catalog card found for '{vm.Name}'.", warn: true);
                return;
            }
            var existing = catalogItems.FirstOrDefault(c => string.Equals(c.ModId, rec.ModId, StringComparison.OrdinalIgnoreCase));
            var vers = rec.Mod.Versions.Keys.OrderByDescending(v => v, Comparer<string>.Create(ModInstallService.CompareVersions)).ToList();
            var cardVm = existing ?? BuildCatalogCardVm(rec, vers, ModInstallService.LoadInstalled());
            OpenDetailsForVm(cardVm);
        }

        private void NewsItem_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject srcObj)
            {
                DependencyObject cur = srcObj;
                while (cur != null)
                {
                    if (cur is Button) return;
                    cur = VisualTreeHelper.GetParent(cur);
                }
            }
            if (sender is not FrameworkElement fe || fe.Tag is not NewsRowVm vm) return;
            if (vm.IsUnread) { vm.IsUnread = false; ModInstallService.MarkNewsRead(new[] { vm.NewsKey }); }
            var rec = FindRecordForNews(vm.ModId, vm.Name, vm.SourceName);
            if (rec == null)
            {
                SetStatus($"Mod '{vm.Name}' is not in active repositories.", warn: true);
                return;
            }
            var existing = catalogItems.FirstOrDefault(c => string.Equals(c.ModId, rec.ModId, StringComparison.OrdinalIgnoreCase));
            var vers = rec.Mod.Versions.Keys.OrderByDescending(v => v, Comparer<string>.Create(ModInstallService.CompareVersions)).ToList();
            var cardVm = existing ?? BuildCatalogCardVm(rec, vers, ModInstallService.LoadInstalled());
            OpenDetailsForVm(cardVm);
        }

        private void BuildCategoryPills()
        {
            CategoryBar.Children.Clear();
            string q = (SearchBox?.Text ?? "").Trim();
            string src = SourceFilterBox?.SelectedItem as string ?? "All Sources";
            string srcName = src != "All Sources" ? src : "";
            string gv = GameVerFilterBox?.SelectedItem as string ?? "All Versions";
            string ai = AiFilterBox?.SelectedItem as string ?? "All AI";

            var baseFiltered = mergedMods.Where(r =>
            {
                if (!string.IsNullOrEmpty(srcName) && !r.HasSourceName(srcName)) return false;
                if (gv != "All Versions" && !r.Mod.Versions.Values.Any(v => string.Equals(v.GameVersion, gv, StringComparison.OrdinalIgnoreCase))) return false;
                if (ai == "AI Only" && !r.Mod.IsAiAssisted) return false;
                if (ai == "No AI" && r.Mod.IsAiAssisted) return false;
                if (!string.IsNullOrEmpty(q) &&
                    !r.Mod.Name.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                    !r.Mod.Author.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                    !r.ModId.Contains(q, StringComparison.OrdinalIgnoreCase)) return false;
                return true;
            }).ToList();

            foreach (var (cat, geoKey) in Categories)
            {
                int count = cat == "All"
                    ? baseFiltered.Count
                    : baseFiltered.Count(r => string.Equals(r.Mod.Category, cat, StringComparison.OrdinalIgnoreCase));

                var dp = new DockPanel { LastChildFill = true };
                var countTxt = new TextBlock
                {
                    Text = mergedMods.Count > 0 ? count.ToString() : "",
                    FontSize = 11,
                    Foreground = (Brush)FindResource("TextMuted"),
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(countTxt, Dock.Right);
                dp.Children.Add(countTxt);

                var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var iconGlyph = new TextBlock
                {
                    Text = cat switch
                    {
                        "All" => "\uE80A",
                        "Vehicles" => "\uE709",
                        "Weapons" => "\uF272",
                        "UI/HUD" => "\uE7F4",
                        "Sound" => "\uE767",
                        "Maps" => "\uE707",
                        "Scripts" => "\uE756",
                        "Server" => "\uE968",
                        _ => "\uE7B8"
                    },
                    FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                    FontSize = 15,
                    Width = 18,
                    TextAlignment = TextAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                TextOptions.SetTextFormattingMode(iconGlyph, TextFormattingMode.Display);
                TextOptions.SetTextRenderingMode(iconGlyph, TextRenderingMode.ClearType);
                iconGlyph.SetBinding(TextBlock.ForegroundProperty,
                    new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(RadioButton), 1) });
                sp.Children.Add(iconGlyph);
                sp.Children.Add(new TextBlock { Text = cat, VerticalAlignment = VerticalAlignment.Center });
                dp.Children.Add(sp);

                var rb = new RadioButton
                {
                    Content = dp,
                    GroupName = "CatFilter",
                    Style = (Style)FindResource("SidebarCatRadio"),
                    IsChecked = cat == selectedCategory
                };
                string captured = cat;
                rb.Checked += (_, _) => { selectedCategory = captured; BuildCategoryPills(); ApplyCatalogFilter(); };
                CategoryBar.Children.Add(rb);
            }
        }

        private async Task RefreshCatalogAsync()
        {
            SetStatus("Fetching registries…");
            var (mods, summary) = await ModInstallService.FetchAllRegistriesAsync(config.Repositories);
            mergedMods = mods;
            try { ModInstallService.SyncGameFolderModsWithRegistry(config.GameDir, mergedMods); } catch { }
            RefreshReposList();
            BuildCategoryPills();

            // Refresh Source dropdown
            var srcNames = mergedMods
                .SelectMany<MergedModRecord, string>(r => (r.SourceNames != null && r.SourceNames.Count > 0) ? r.SourceNames : new[] { r.SourceName })
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => string.Equals(s, "NOHub Official", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(s => s, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var srcList = new List<string> { "All Sources" };
            srcList.AddRange(srcNames);
            string prevSrc = SourceFilterBox.SelectedItem as string ?? "All Sources";
            bool prevRefreshingSrc = isRefreshingUi;
            isRefreshingUi = true;
            try
            {
                SourceFilterBox.ItemsSource = srcList;
                SourceFilterBox.SelectedItem = srcList.Contains(prevSrc) ? prevSrc : "All Sources";
            }
            finally
            {
                isRefreshingUi = prevRefreshingSrc;
            }

            // Refresh Game Version dropdown (clean values only, no repeated prefix)
            var gvSet = new SortedSet<string>(StringComparer.OrdinalIgnoreCase) { "0.35", "0.34" };
            foreach (var rec in mergedMods)
                foreach (var v in rec.Mod.Versions.Values)
                    if (!string.IsNullOrWhiteSpace(v.GameVersion)) gvSet.Add(v.GameVersion);
            var gvList = new List<string> { "All Versions" };
            gvList.AddRange(gvSet.Reverse());
            string prevGv = GameVerFilterBox.SelectedItem as string ?? "All Versions";
            GameVerFilterBox.ItemsSource = gvList;
            GameVerFilterBox.SelectedItem = gvList.Contains(prevGv) ? prevGv : "All Versions";

            ApplyCatalogFilter();
            RefreshInstalled();
            SetStatus($"Loaded {mergedMods.Count} mod(s)");
        }

        private void ApplyCatalogFilter()
        {
            if (CatalogList == null) return;
            bool prevRefreshing = isRefreshingUi;
            isRefreshingUi = true;
            try
            {
                ApplyCatalogFilterCore();
            }
            finally
            {
                isRefreshingUi = prevRefreshing;
            }
        }

        private void ApplyCatalogFilterCore()
        {
            string q = (SearchBox?.Text ?? "").Trim();
            string src = SourceFilterBox?.SelectedItem as string ?? "All Sources";
            string srcName = src != "All Sources" ? src : "";
            string gv = GameVerFilterBox?.SelectedItem as string ?? "All Versions";
            string ai = AiFilterBox?.SelectedItem as string ?? "All AI";
            string sort = SortFilterBox?.SelectedItem as string ?? "Newest";
            var installed = ModInstallService.LoadInstalled();

            IEnumerable<MergedModRecord> query = mergedMods;
            if (selectedCategory != "All")
                query = query.Where(r => string.Equals(r.Mod.Category, selectedCategory, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(srcName))
                query = query.Where(r => r.HasSourceName(srcName));
            if (gv != "All Versions")
                query = query.Where(r => r.Mod.Versions.Values.Any(v => string.Equals(v.GameVersion, gv, StringComparison.OrdinalIgnoreCase)));
            if (ai == "AI Only")
                query = query.Where(r => r.Mod.IsAiAssisted);
            else if (ai == "No AI")
                query = query.Where(r => !r.Mod.IsAiAssisted);
            if (!string.IsNullOrEmpty(q))
                query = query.Where(r =>
                    r.Mod.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    r.Mod.Author.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    r.ModId.Contains(q, StringComparison.OrdinalIgnoreCase));

            query = sort switch
            {
                "Last Updated" => query.OrderByDescending(r => r.Mod.IsCore).ThenByDescending(r => r.Mod.UpdatedAt),
                "Popular: Day" => query.OrderByDescending(r => r.Mod.IsCore).ThenByDescending(r => r.Stats.DownloadsDay),
                "Popular: Week" => query.OrderByDescending(r => r.Mod.IsCore).ThenByDescending(r => r.Stats.DownloadsWeek),
                "Popular: Month" => query.OrderByDescending(r => r.Mod.IsCore).ThenByDescending(r => r.Stats.DownloadsMonth),
                "Popular: Year" => query.OrderByDescending(r => r.Mod.IsCore).ThenByDescending(r => r.Stats.DownloadsYear > 0 ? r.Stats.DownloadsYear : r.Stats.DownloadsTotal),
                "Popular: All Time" => query.OrderByDescending(r => r.Mod.IsCore).ThenByDescending(r => r.Stats.DownloadsTotal),
                _ => query.OrderByDescending(r => r.Mod.IsCore).ThenByDescending(r => r.Mod.PublishedAt)
            };

            filteredCatalogRecords = query.Where(r => r.Mod?.Versions != null && r.Mod.Versions.Count > 0).ToList();
            BuildCategoryPills();
            UpdateFilterHighlights(src, gv, ai, sort, q);

            int updatesCount = 0;
            foreach (var rec in mergedMods)
            {
                if (rec?.Mod == null || rec.Mod.IsCore || rec.Mod.Versions == null || rec.Mod.Versions.Count == 0) continue;
                var latest = rec.Mod.Versions.Keys.OrderByDescending(v => v, Comparer<string>.Create(ModInstallService.CompareVersions)).FirstOrDefault();
                if (string.IsNullOrEmpty(latest)) continue;
                var (isInst, _, instVer) = ModInstallService.GetInstallState(rec.ModId, rec.Mod, latest, installed, config.GameDir);
                if (isInst && !string.IsNullOrEmpty(instVer) && ModInstallService.CompareVersions(latest, instVer) > 0)
                    updatesCount++;
            }

            catalogItems.Clear();
            renderedCatalogCount = 0;
            CatalogScroll?.ScrollToVerticalOffset(0);
            LoadMoreCatalogCards();

            if (updatesCount > 0)
            {
                UpdateAllBtn.Visibility = Visibility.Visible;
                UpdateAllBtn.Content = $"Update All ({updatesCount})";
            }
            else
            {
                UpdateAllBtn.Visibility = Visibility.Collapsed;
            }

            if (CatalogSectionTitle != null)
                CatalogSectionTitle.Text = sort == "Popular: All Time" ? "Top Downloaded" : selectedCategory == "All" ? "All Mods" : selectedCategory;
            if (CatalogCountText != null)
                CatalogCountText.Text = $"({filteredCatalogRecords.Count} {(filteredCatalogRecords.Count == 1 ? "mod" : "mods")})";

            CatalogEmpty.Visibility = filteredCatalogRecords.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private CatalogCardVm BuildCatalogCardVm(MergedModRecord rec, List<string> vers, InstalledManifest installed)
        {
            ImageSource iconSrc = null;
            if (!string.IsNullOrWhiteSpace(rec.Mod.Icon) && rec.Mod.Icon.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                if (!iconCache.TryGetValue(rec.Mod.Icon, out var cached))
                {
                    try
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.UriSource = new Uri(rec.Mod.Icon);
                        bmp.DecodePixelWidth = 96;
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.EndInit();
                        if (bmp.CanFreeze) bmp.Freeze();
                        cached = bmp;
                        if (iconCache.Count > 150) iconCache.Clear();
                        iconCache[rec.Mod.Icon] = cached;
                    }
                    catch { cached = null; }
                }
                iconSrc = cached;
            }

            var (isInst, _, instVer) = ModInstallService.GetInstallState(rec.ModId, rec.Mod, vers[0], installed, config.GameDir);
            bool enabled = !isInst
                ? false
                : rec.Mod.IsCore
                    ? ModInstallService.IsCoreEnabled(rec.Mod.CoreType, config.GameDir)
                    : (!installed.Mods.TryGetValue(rec.ModId, out var ie) || ie.IsEnabled);
            return new CatalogCardVm
            {
                Record = rec,
                IconSource = iconSrc,
                Versions = vers,
                IsInstalled = isInst,
                InstalledVersion = instVer,
                IsEnabled = enabled,
                SelectedVersion = vers[0]
            };
        }

        private void LoadMoreCatalogCards()
        {
            if (renderedCatalogCount >= filteredCatalogRecords.Count)
            {
                if (LoadMoreCatalogBtn != null) LoadMoreCatalogBtn.Visibility = Visibility.Collapsed;
                return;
            }

            var installed = ModInstallService.LoadInstalled();
            int end = Math.Min(filteredCatalogRecords.Count, renderedCatalogCount + CatalogPageSize);
            for (int i = renderedCatalogCount; i < end; i++)
            {
                var rec = filteredCatalogRecords[i];
                var vers = rec.Mod.Versions.Keys.OrderByDescending(v => v, Comparer<string>.Create(ModInstallService.CompareVersions)).ToList();
                if (vers.Count == 0) continue;
                catalogItems.Add(BuildCatalogCardVm(rec, vers, installed));
            }
            renderedCatalogCount = end;

            if (LoadMoreCatalogBtn != null)
            {
                int remaining = filteredCatalogRecords.Count - renderedCatalogCount;
                LoadMoreCatalogBtn.Visibility = remaining > 0 ? Visibility.Visible : Visibility.Collapsed;
                if (remaining > 0)
                    LoadMoreCatalogBtn.Content = $"Load more mods ({remaining} remaining)";
            }
        }

        private void CatalogScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (e.VerticalChange <= 0 || renderedCatalogCount >= filteredCatalogRecords.Count) return;
            if (CatalogScroll.ScrollableHeight > 0 && e.VerticalOffset >= CatalogScroll.ScrollableHeight - 320)
                LoadMoreCatalogCards();
        }

        private void LoadMoreCatalog_Click(object sender, RoutedEventArgs e) => LoadMoreCatalogCards();

        private void RefreshInstalled()
        {
            bool prev = isRefreshingUi;
            isRefreshingUi = true;
            try
            {
                string q = (InstalledSearchBox?.Text ?? "").Trim();
                var filtered = ModInstallService.GetAllInstalledIncludingGameScan(config.GameDir)
                    .OrderByDescending(m => m.IsCore).ThenBy(m => m.Name)
                    .Where(entry => string.IsNullOrEmpty(q) ||
                                    entry.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                    entry.Author.Contains(q, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                (string Latest, bool HasUpd) ComputeUpdate(InstalledModEntry entry)
                {
                    if (entry.IsCore || entry.IsDetectedExternal || entry.ModId.StartsWith("ext:", StringComparison.OrdinalIgnoreCase))
                        return ("", false);
                    var rec = mergedMods.FirstOrDefault(r => string.Equals(r.ModId, entry.ModId, StringComparison.OrdinalIgnoreCase));
                    if (rec?.Mod?.Versions == null || rec.Mod.Versions.Count == 0)
                        return ("", false);
                    string lv = rec.Mod.Versions.Keys.OrderByDescending(v => v, Comparer<string>.Create(ModInstallService.CompareVersions)).FirstOrDefault() ?? "";
                    bool upd = !string.IsNullOrEmpty(lv) && ModInstallService.CompareVersions(lv, entry.Version) > 0;
                    return (lv, upd);
                }

                bool IsEntryOfficial(InstalledModEntry entry)
                {
                    if (entry.IsCore) return true;
                    var rec = mergedMods.FirstOrDefault(r => string.Equals(r.ModId, entry.ModId, StringComparison.OrdinalIgnoreCase));
                    return rec != null && rec.IsOfficial;
                }

                // Update in place when the list of ModIds matches — eliminates toggle flicker on profile switch
                bool sameOrder = filtered.Count == installedItems.Count &&
                                 filtered.Select(e => e.ModId).SequenceEqual(installedItems.Select(v => v.ModId), StringComparer.OrdinalIgnoreCase);
                if (sameOrder)
                {
                    for (int i = 0; i < filtered.Count; i++)
                    {
                        var entry = filtered[i];
                        var vm = installedItems[i];
                        vm.Entry = entry;
                        vm.IsEnabled = entry.IsEnabled;
                        vm.IsOfficial = IsEntryOfficial(entry);
                        var (lv, upd) = ComputeUpdate(entry);
                        vm.LatestVersion = lv;
                        vm.HasUpdate = upd;
                    }
                }
                else
                {
                    installedItems.Clear();
                    foreach (var entry in filtered)
                    {
                        var (lv, upd) = ComputeUpdate(entry);
                        string srcName = mergedMods.FirstOrDefault(r => string.Equals(r.ModId, entry.ModId, StringComparison.OrdinalIgnoreCase))?.SourceName ?? "";
                        installedItems.Add(new InstalledRowVm { Entry = entry, LatestVersion = lv, HasUpdate = upd, IsOfficial = IsEntryOfficial(entry), SourceName = srcName });
                    }
                }
                InstalledEmpty.Visibility = installedItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                SyncNewsInstallStates();
            }
            finally
            {
                isRefreshingUi = prev;
            }
        }

        private void SyncNewsInstallStates()
        {
            if (newsItems.Count == 0) return;
            var installed = ModInstallService.LoadInstalled();
            foreach (var vm in newsItems)
            {
                var rec = mergedMods.FirstOrDefault(r => string.Equals(r.ModId, vm.ModId, StringComparison.OrdinalIgnoreCase))
                       ?? mergedMods.FirstOrDefault(r => string.Equals(r.Mod.Name, vm.Name, StringComparison.OrdinalIgnoreCase));
                bool isInst = false;
                if (rec != null)
                {
                    var latest = rec.Mod.Versions?.Keys.OrderByDescending(v => v, Comparer<string>.Create(ModInstallService.CompareVersions)).FirstOrDefault() ?? vm.Item.Version;
                    var (inst, _, _) = ModInstallService.GetInstallState(rec.ModId, rec.Mod, latest, installed, config.GameDir);
                    isInst = inst;
                }
                if (!isInst)
                {
                    isInst = installed.Mods.Values.Any(e =>
                        string.Equals(e.ModId, vm.ModId, StringComparison.OrdinalIgnoreCase) ||
                        (!string.IsNullOrWhiteSpace(vm.Name) && string.Equals(e.Name, vm.Name, StringComparison.OrdinalIgnoreCase)));
                }
                vm.IsInstalled = isInst;
            }
        }

        private void SyncCatalogInstallStates()
        {
            if (catalogItems.Count == 0) return;
            bool prev = isRefreshingUi;
            isRefreshingUi = true;
            try
            {
                var installed = ModInstallService.LoadInstalled();
                foreach (var vm in catalogItems)
                {
                    var (isInst, _, instVer) = ModInstallService.GetInstallState(vm.ModId, vm.Raw, vm.LatestVersion, installed, config.GameDir);
                    bool enabled = !isInst
                        ? false
                        : vm.Raw.IsCore
                            ? ModInstallService.IsCoreEnabled(vm.Raw.CoreType, config.GameDir)
                            : (!installed.Mods.TryGetValue(vm.ModId, out var ie) || ie.IsEnabled);
                    vm.IsInstalled = isInst;
                    vm.InstalledVersion = instVer;
                    vm.IsEnabled = enabled;
                    vm.NotifyActions();
                }
            }
            finally
            {
                isRefreshingUi = prev;
            }
        }

        private void InstalledSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (InstalledSearchPlaceholder != null)
                InstalledSearchPlaceholder.Visibility = string.IsNullOrEmpty(InstalledSearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            RefreshInstalled();
        }

        private void RefreshProfilesCombo()
        {
            profiles = ModInstallService.LoadProfiles();
            if (ProfileToggleBtn.Template?.FindName("ProfileActiveLabel", ProfileToggleBtn) is TextBlock lbl)
                lbl.Text = profiles.ActiveProfile;
            else
                ProfileToggleBtn.Loaded += (_, _) =>
                {
                    if (ProfileToggleBtn.Template?.FindName("ProfileActiveLabel", ProfileToggleBtn) is TextBlock l)
                        l.Text = profiles.ActiveProfile;
                };

            ProfilePopupList.Children.Clear();
            var names = profiles.ProfilesV2.Keys
                .Union(profiles.Profiles.Keys, StringComparer.OrdinalIgnoreCase)
                .OrderBy(k => k)
                .ToList();
            foreach (string name in names)
            {
                bool isActive = string.Equals(name, profiles.ActiveProfile, StringComparison.OrdinalIgnoreCase);
                string captured = name;

                var rowBorder = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Background = isActive ? new SolidColorBrush(Color.FromArgb(0x29, 0xF9, 0x73, 0x16)) : Brushes.Transparent,
                    Margin = new Thickness(0, 1, 0, 1),
                    Padding = new Thickness(8, 3, 3, 3),
                    Cursor = System.Windows.Input.Cursors.Hand
                };
                rowBorder.MouseEnter += (_, _) =>
                {
                    if (!isActive) rowBorder.Background = (Brush)FindResource("ControlBgHover");
                };
                rowBorder.MouseLeave += (_, _) =>
                {
                    if (!isActive) rowBorder.Background = Brushes.Transparent;
                };

                var dp = new DockPanel { VerticalAlignment = VerticalAlignment.Center };

                // Per-profile ⋮ menu button INSIDE the dropdown row
                var dotsBtn = new Button
                {
                    Width = 24,
                    Height = 24,
                    Style = (Style)FindResource("HeaderIconBtn"),
                    Content = new TextBlock { Text = "\u22EE", FontSize = 14, FontWeight = FontWeights.Bold, Margin = new Thickness(0, -2, 0, 0) },
                    ToolTip = "Profile options"
                };
                var cm = new ContextMenu();
                var renameItem = new MenuItem { Header = "Rename" };
                renameItem.Click += (_, _) =>
                {
                    ProfileToggleBtn.IsChecked = false;
                    RenameProfileByName(captured);
                };
                var deleteItem = new MenuItem
                {
                    Header = "Delete",
                    Foreground = (Brush)FindResource("DangerRed"),
                    IsEnabled = !string.Equals(captured, "Default", StringComparison.OrdinalIgnoreCase) && profiles.Profiles.Count > 1
                };
                deleteItem.Click += (_, _) =>
                {
                    ProfileToggleBtn.IsChecked = false;
                    DeleteProfileByName(captured);
                };
                cm.Items.Add(renameItem);
                cm.Items.Add(deleteItem);

                dotsBtn.Click += (_, e) =>
                {
                    e.Handled = true;
                    cm.PlacementTarget = dotsBtn;
                    cm.IsOpen = true;
                };
                DockPanel.SetDock(dotsBtn, Dock.Right);
                dp.Children.Add(dotsBtn);

                var nameTxt = new TextBlock
                {
                    Text = name,
                    FontSize = 12.5,
                    Foreground = isActive ? (Brush)FindResource("CatActiveText") : (Brush)FindResource("TextSecondary"),
                    FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
                    VerticalAlignment = VerticalAlignment.Center
                };
                dp.Children.Add(nameTxt);
                rowBorder.Child = dp;

                rowBorder.MouseLeftButtonUp += (_, _) =>
                {
                    ProfileToggleBtn.IsChecked = false;
                    if (!isActive)
                    {
                        bool disableUnmanaged = false;
                        var unmanaged = ModInstallService.GetUnmanagedEnabledMods(captured, config.GameDir);
                        if (unmanaged.Count > 0)
                        {
                            string sample = string.Join("\n• ", unmanaged.Take(8).Select(u => u.Name));
                            if (unmanaged.Count > 8) sample += $"\n• ...and {unmanaged.Count - 8} more";
                            disableUnmanaged = ConfirmDarkDialog(
                                "Unmanaged Mods Found",
                                $"Profile '{captured}' does not track {unmanaged.Count} manually installed/unmanaged mod(s):\n• {sample}\n\nKeep them enabled (recommended) or disable them?",
                                "Disable Unmanaged",
                                "Keep Enabled",
                                "DangerRed");
                        }
                        ModInstallService.ApplyProfile(captured, config.GameDir, disableUnmanaged: disableUnmanaged, reason: "UserSwitchProfile");
                        hasUnsavedProfileChanges = false;
                        UpdateSaveProfileButton();
                        RefreshProfilesCombo();
                        UpdateEnvironmentBadges();
                        RefreshInstalled();
                        SyncCatalogInstallStates();
                        SetStatus(disableUnmanaged
                            ? $"Switched to profile: {captured} (disabled {unmanaged.Count} unmanaged)"
                            : $"Switched to profile: {captured} (kept manual mods enabled)");
                    }
                };
                ProfilePopupList.Children.Add(rowBorder);
            }

            // Tight separator + "+ New Profile"
            ProfilePopupList.Children.Add(new Border
            {
                Height = 1,
                Background = (Brush)FindResource("BorderHairline"),
                Margin = new Thickness(6, 3, 6, 3)
            });

            var newBtn = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = Brushes.Transparent,
                Padding = new Thickness(10, 6, 10, 6),
                Cursor = System.Windows.Input.Cursors.Hand,
                Child = new TextBlock
                {
                    Text = "+ New Profile",
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("AccentBlueHover")
                }
            };
            newBtn.MouseEnter += (_, _) => newBtn.Background = new SolidColorBrush(Color.FromRgb(0x24, 0x28, 0x2F));
            newBtn.MouseLeave += (_, _) => newBtn.Background = Brushes.Transparent;
            newBtn.MouseLeftButtonUp += (_, _) =>
            {
                ProfileToggleBtn.IsChecked = false;
                ProfileNew_Click(this, new RoutedEventArgs());
            };
            ProfilePopupList.Children.Add(newBtn);
        }

        private void RefreshReposList()
        {
            repoItems.Clear();
            foreach (var r in config.Repositories)
            {
                ModInstallService.LastRepoStatuses.TryGetValue((r.Url ?? "").Trim(), out var st);
                repoItems.Add(new RepoRowVm { Source = r, FetchStatus = st });
            }
        }

        private void UpdateFilterHighlights(string src, string gv, string ai, string sort, string q)
        {
            var activeBd = new SolidColorBrush(Color.FromArgb(0xAA, 0xF9, 0x73, 0x16));
            var activeBg = new SolidColorBrush(Color.FromArgb(0x1E, 0xE8, 0x63, 0x1A));
            var normalBd = (Brush)FindResource("BorderHairline");
            var normalBg = (Brush)FindResource("SurfaceSubtle");

            bool srcOn = src != "All Sources";
            bool gvOn = gv != "All Versions";
            bool aiOn = ai != "All AI";
            bool sortOn = sort != "Newest";

            if (SourceFilterBox != null) SourceFilterBox.BorderBrush = srcOn ? activeBd : normalBd;
            if (GameVerFilterBox != null) GameVerFilterBox.BorderBrush = gvOn ? activeBd : normalBd;
            if (AiFilterBox != null) AiFilterBox.BorderBrush = aiOn ? activeBd : normalBd;
            if (ResetFiltersBtn != null)
                ResetFiltersBtn.Visibility = (srcOn || gvOn || aiOn || !string.IsNullOrEmpty(q) || selectedCategory != "All") ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ResetFilters_Click(object sender, RoutedEventArgs e)
        {
            selectedCategory = "All";
            if (SearchBox != null) SearchBox.Text = "";
            if (SourceFilterBox != null) SourceFilterBox.SelectedIndex = 0;
            if (GameVerFilterBox != null) GameVerFilterBox.SelectedIndex = 0;
            if (AiFilterBox != null) AiFilterBox.SelectedIndex = 0;
            if (SortFilterBox != null) SortFilterBox.SelectedIndex = 0;
            ApplyCatalogFilter();
        }

        private void VerifyIntegrity_Click(object sender, RoutedEventArgs e)
        {
            var (ok, report) = ModInstallService.VerifyGameIntegrity(config.GameDir);
            ConfirmDarkDialog(ok ? "Integrity Check Passed" : "Integrity Issues Found", report, "OK", "Close", ok ? "AccentGreen" : "AccentAmber");
            SetStatus(ok ? "Game integrity verified OK" : "Integrity check found missing files", warn: !ok);
        }

        private void ExportProfile_Click(object sender, RoutedEventArgs e)
        {
            var store = ModInstallService.LoadProfiles();
            string active = store.ActiveProfile;
            var dlg = new SaveFileDialog
            {
                Title = "Export NOHub Profile",
                FileName = $"{active}.nohubpack.json",
                Filter = "NOHub Profile (*.nohubpack.json)|*.nohubpack.json|JSON (*.json)|*.json"
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                var def = store.ProfilesV2.TryGetValue(active, out var d) ? d : new ProfileDefinition { Name = active };
                var payload = new
                {
                    schema_version = 1,
                    profile = active,
                    exported_at = DateTime.UtcNow.ToString("O"),
                    enabled_mods = (def.Mods ?? new List<ProfileModRecord>())
                        .Where(m => m.IsEnabled && !m.IsCore)
                        .Select(m => new { mod_id = m.ModId, name = m.Name, version = m.Version })
                        .ToList()
                };
                File.WriteAllText(dlg.FileName, System.Text.Json.JsonSerializer.Serialize(payload, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                SetStatus($"Exported profile '{active}' ({payload.enabled_mods.Count} mods)");
            }
            catch (Exception ex)
            {
                SetStatus($"Export failed: {ex.Message}", warn: true);
            }
        }

        private async void ImportProfile_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Import NOHub Profile",
                Filter = "NOHub Profile (*.nohubpack.json)|*.nohubpack.json|JSON (*.json)|*.json"
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(dlg.FileName));
                var root = doc.RootElement;
                string name = root.TryGetProperty("profile", out var pEl) ? (pEl.GetString() ?? "Imported").Trim() : "Imported";
                if (string.IsNullOrWhiteSpace(name)) name = "Imported";
                var store = ModInstallService.LoadProfiles();
                string targetName = name;
                int suffix = 2;
                while (store.ProfilesV2.ContainsKey(targetName))
                    targetName = $"{name} ({suffix++})";

                var enabledIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int installedNew = 0;
                if (root.TryGetProperty("enabled_mods", out var arr) && arr.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    foreach (var el in arr.EnumerateArray())
                    {
                        string mid = el.TryGetProperty("mod_id", out var idEl) ? idEl.GetString() ?? "" : "";
                        string mver = el.TryGetProperty("version", out var vEl) ? vEl.GetString() ?? "" : "";
                        if (string.IsNullOrWhiteSpace(mid)) continue;
                        enabledIds.Add(mid);
                        var manifest = ModInstallService.LoadInstalled();
                        if (!manifest.Mods.ContainsKey(mid))
                        {
                            var rec = mergedMods.FirstOrDefault(r => string.Equals(r.ModId, mid, StringComparison.OrdinalIgnoreCase));
                            if (rec?.Mod?.Versions != null && rec.Mod.Versions.Count > 0)
                            {
                                string vKey = !string.IsNullOrEmpty(mver) && rec.Mod.Versions.ContainsKey(mver)
                                    ? mver
                                    : rec.Mod.Versions.Keys.OrderByDescending(v => v, Comparer<string>.Create(ModInstallService.CompareVersions)).First();
                                var res = await ModInstallService.InstallFromRegistryAsync(rec.ModId, rec.Mod, vKey, rec.Mod.Versions[vKey], config.GameDir, installToActiveProfile: false, verifySha256: true, isOfficialSource: rec.IsOfficial, confirmWarn: ConfirmGuardWarn, skipSecurityScan: true);
                                if (res.Success) installedNew++;
                            }
                        }
                    }
                }

                var records = new List<ProfileModRecord>();
                foreach (var entry in ModInstallService.GetAllInstalledIncludingGameScan(config.GameDir))
                {
                    records.Add(new ProfileModRecord
                    {
                        ModId = entry.ModId,
                        Name = entry.Name,
                        Version = entry.Version,
                        IsCore = entry.IsCore,
                        IsEnabled = entry.IsCore || enabledIds.Contains(entry.ModId)
                    });
                }
                store = ModInstallService.LoadProfiles();
                store.ProfilesV2[targetName] = new ProfileDefinition { Name = targetName, UpdatedAtUtc = DateTime.UtcNow, Mods = records };
                store.Profiles[targetName] = records.Where(r => r.IsEnabled).Select(r => r.ModId).ToList();
                store.ActiveProfile = targetName;
                ModInstallService.SaveProfiles(store);
                ModInstallService.ApplyProfile(targetName, config.GameDir);
                RefreshProfilesCombo();
                RefreshInstalled();
                SyncCatalogInstallStates();
                SetStatus($"Imported profile '{targetName}' ({installedNew} newly installed)");
            }
            catch (Exception ex)
            {
                SetStatus($"Import failed: {ex.Message}", warn: true);
            }
        }

        private void RestoreDisabledMods_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(config.GameDir))
            {
                SetStatus("Set your game folder first", warn: true);
                return;
            }
            var (restored, skipped, failed) = ModInstallService.RestoreDisabledMods(config.GameDir);
            UpdateEnvironmentBadges();
            RefreshInstalled();
            SyncCatalogInstallStates();
            if (restored == 0 && skipped == 0 && failed == 0)
                SetStatus("No .disabled mod files found in BepInEx\\plugins");
            else
                SetStatus($"Restored {restored} .disabled mod(s)" + (skipped > 0 ? $", skipped {skipped} duplicate(s)" : "") + (failed > 0 ? $", {failed} failed" : ""), warn: failed > 0);
        }

        private void OpenGameLog_Click(object sender, RoutedEventArgs e)
        {
            var (ok, msg) = ModInstallService.OpenGameLog(config.GameDir);
            SetStatus(msg, warn: !ok);
        }

        private void UpdateEnvironmentBadges()
        {
            bool bep = ModInstallService.HasBepInEx(config.GameDir);
            string bepVer = ModInstallService.GetBepInExVersion(config.GameDir);
            BepStatusText.Text = bep ? $"✓ BepInEx: OK (v{bepVer})" : "BepInEx: Missing";
            BepStatusText.Foreground = (Brush)FindResource(bep ? "AccentGreen" : "AccentAmber");

            bool bp = ModInstallService.HasBlueprinter(config.GameDir);
            string bpVer = ModInstallService.GetBlueprinterVersion(config.GameDir);
            BpStatusText.Text = bp ? $"✓ Blueprinter: OK (v{bpVer})" : "Blueprinter: Optional";
            BpStatusText.Foreground = (Brush)FindResource(bp ? "AccentGreen" : "TextMuted");

            bool exe = ModInstallService.HasGameExe(config.GameDir);
            GameExeText.Text = exe ? "✓ Nuclear Option Detected" : "NuclearOption.exe Missing";
            GameExeText.Foreground = exe ? new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8)) : (Brush)FindResource("AccentAmber");
        }

        private async void RefreshCatalog_Click(object sender, RoutedEventArgs e) => await RefreshCatalogAsync();
        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (SearchPlaceholder != null)
                SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            ApplyCatalogFilter();
        }
        private void CatalogFilter_Changed(object sender, SelectionChangedEventArgs e) { if (IsLoaded) ApplyCatalogFilter(); }

        private void UpdateAll_Click(object sender, RoutedEventArgs e)
        {
            OpenUpdatesDialog();
        }

        private ModDetailDialog activeDetailDialog;

        private void OpenDetailsForVm(CatalogCardVm vm)
        {
            var dlg = new ModDetailDialog(
                vm.Record,
                mergedMods,
                vm.SelectedVersion,
                config.GameDir,
                onStateChanged: () =>
                {
                    UpdateEnvironmentBadges();
                    RefreshInstalled();
                    SyncCatalogInstallStates();
                },
                onInstallProgress: (modId, busy, label) =>
                {
                    Dispatcher.Invoke(() =>
                    {
                        var target = catalogItems.FirstOrDefault(c => string.Equals(c.ModId, modId, StringComparison.OrdinalIgnoreCase));
                        if (target != null)
                        {
                            target.IsBusy = busy;
                            target.ProgressText = label;
                        }
                        if (busy && !string.IsNullOrEmpty(label))
                            SetStatus($"Installing {vm.Name}: {label}");
                    });
                },
                cardVm: vm)
            {
                Owner = this
            };
            activeDetailDialog = dlg;
            SetModalBackdrop(true);
            try
            {
                dlg.ShowDialog();
            }
            finally
            {
                SetModalBackdrop(false);
                activeDetailDialog = null;
            }
        }

        private void CatalogCard_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.Tag is not CatalogCardVm vm) return;
            OpenDetailsForVm(vm);
        }

        private void CardToggle_Click(object sender, RoutedEventArgs e)
        {
            if (isRefreshingUi) return;
            if (sender is not CheckBox cb || cb.Tag is not CatalogCardVm vm) return;
            if (vm.Raw.IsCore)
                ModInstallService.SetCoreEnabled(vm.Raw.CoreType, vm.IsEnabled, config.GameDir);
            else
                ModInstallService.SetEnabled(vm.ModId, vm.IsEnabled, config.GameDir, syncProfile: false);
            hasUnsavedProfileChanges = true;
            UpdateSaveProfileButton();
            UpdateEnvironmentBadges();
            RefreshInstalled();
            SetStatus($"{vm.Name} {(vm.IsEnabled ? "enabled" : "disabled")} (unsaved)");
        }

        private void CardDelete_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not CatalogCardVm vm) return;
            if (vm.Raw.IsCore)
            {
                if (!ConfirmDarkDialog("Remove Core Component", $"Remove {vm.Name} from your game folder?\nDependent mods may stop working until reinstalled.", "Remove", "Cancel", "DangerRed"))
                    return;
                ModInstallService.UninstallCore(vm.Raw.CoreType, config.GameDir);
            }
            else
            {
                ModInstallService.Uninstall(vm.ModId, config.GameDir);
            }
            UpdateEnvironmentBadges();
            RefreshInstalled();
            SyncCatalogInstallStates();
            SetStatus($"Removed {vm.Name}");
        }

        private void CatalogList_RequestBringIntoView(object sender, RequestBringIntoViewEventArgs e)
        {
            e.Handled = true;
        }

        private async void CatalogInstall_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not CatalogCardVm vm || vm.IsBusy) return;
            await InstallCatalogVmAsync(vm);
        }

        private async Task InstallCatalogVmAsync(CatalogCardVm vm)
        {
            if (string.IsNullOrEmpty(vm.SelectedVersion) || !vm.Raw.Versions.TryGetValue(vm.SelectedVersion, out var ver)) return;

            if (!vm.Raw.IsCore)
            {
                var missingDeps = ModInstallService.GetMissingCoreDependencies(ver, config.GameDir);
                if (missingDeps.Count > 0)
                {
                    string depNames = string.Join(", ", missingDeps);
                    bool installDeps = ConfirmDarkDialog(
                        "Missing Required Dependency",
                        $"{vm.Name} requires: {depNames}.\nInstall missing core component(s) automatically before installing this mod?",
                        "Install All",
                        "Cancel",
                        accentBrushKey: "AccentBlue");
                    if (!installDeps) return;

                    vm.IsBusy = true;
                    foreach (string depId in missingDeps)
                    {
                        var depRec = mergedMods.FirstOrDefault(m => string.Equals(m.ModId, depId, StringComparison.OrdinalIgnoreCase));
                        if (depRec == null) continue;
                        string depVerKey = depRec.Mod.Versions.Keys.OrderByDescending(v => v, Comparer<string>.Create(ModInstallService.CompareVersions)).FirstOrDefault();
                        if (depVerKey == null) continue;
                        var depProg = new Progress<(int Percent, string Label)>(p =>
                        {
                            vm.ProgressText = p.Label;
                            SetStatus($"Installing {depRec.Mod.Name}: {p.Label}");
                        });
                        var depRes = await ModInstallService.InstallFromRegistryAsync(depRec.ModId, depRec.Mod, depVerKey, depRec.Mod.Versions[depVerKey], config.GameDir, depProg, isOfficialSource: depRec.IsOfficial, confirmWarn: ConfirmGuardWarn, skipSecurityScan: true);
                        if (!depRes.Success)
                        {
                            vm.IsBusy = false;
                            SetStatus(depRes.Message, warn: true);
                            return;
                        }
                    }
                    UpdateEnvironmentBadges();
                }
            }

            vm.IsBusy = true;
            vm.ProgressText = "0%";
            SetStatus($"Downloading {vm.Name} v{vm.SelectedVersion}: 0%");
            var progress = new Progress<(int Percent, string Label)>(p =>
            {
                vm.ProgressText = p.Label;
                SetStatus($"Installing {vm.Name}: {p.Label}");
            });
            var res = await ModInstallService.InstallFromRegistryAsync(
                vm.ModId, vm.Raw, vm.SelectedVersion, ver, config.GameDir, progress,
                installToActiveProfile: config.InstallToActiveProfile,
                verifySha256: config.VerifySha256BeforeInstall,
                isOfficialSource: vm.Record.IsOfficial,
                confirmWarn: ConfirmGuardWarn,
                skipSecurityScan: true);
            vm.IsBusy = false;

            if (!res.Success)
            {
                SetStatus(res.Message, warn: true);
                if (res.Report != null && res.Report.Violations.Count > 0)
                {
                    var dlg = new ScanResultDialog(res.Message, res.Report, allowSkip: res.CanOverrideSecurityBlock) { Owner = this };
                    dlg.ShowDialog();
                    if (dlg.UserChoseSkip)
                    {
                        vm.IsBusy = true;
                        res = await ModInstallService.InstallFromRegistryAsync(
                            vm.ModId, vm.Raw, vm.SelectedVersion, ver, config.GameDir, progress,
                            installToActiveProfile: config.InstallToActiveProfile,
                            verifySha256: config.VerifySha256BeforeInstall,
                            isOfficialSource: vm.Record.IsOfficial,
                            confirmWarn: null,
                            skipSecurityScan: true);
                        vm.IsBusy = false;
                        if (!res.Success)
                        {
                            SetStatus(res.Message, warn: true);
                            return;
                        }
                    }
                    else
                    {
                        return;
                    }
                }
                else
                {
                    return;
                }
            }
            SetStatus(res.Message);
            UpdateEnvironmentBadges();
            RefreshInstalled();
            SyncCatalogInstallStates();
            RefreshCatalogUpdateButton();
        }

        // Drag & Drop (unified zone + window drop)
        private void Window_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void DropZone_DragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
                UnifiedDropZone.BorderBrush = (Brush)FindResource("AccentBlueHover");
        }

        private void DropZone_DragLeave(object sender, DragEventArgs e)
        {
            UnifiedDropZone.BorderBrush = (Brush)FindResource("BorderHairline");
        }

        private async void DropZone_Drop(object sender, DragEventArgs e)
        {
            UnifiedDropZone.BorderBrush = (Brush)FindResource("BorderHairline");
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
            e.Handled = true;
            await InstallLocalFilesAsync(files);
        }

        private async void Window_Drop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
            await InstallLocalFilesAsync(files);
        }

        private async void AddLocalMod_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Select mod file (.dll, .zip, .7z, .rar, .nobp)",
                Filter = "Nuclear Option Mods (*.dll;*.zip;*.7z;*.rar;*.tar;*.gz;*.tgz;*.nobp)|*.dll;*.zip;*.7z;*.rar;*.tar;*.gz;*.tgz;*.nobp|All files (*.*)|*.*",
                Multiselect = true
            };
            if (dlg.ShowDialog(this) == true)
                await InstallLocalFilesAsync(dlg.FileNames);
        }

        private bool ConfirmGuardWarn(string message)
        {
            return Dispatcher.Invoke(() =>
                MessageBox.Show(
                    this,
                    message,
                    "NOHub Security Warning",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning,
                    MessageBoxResult.No) == MessageBoxResult.Yes);
        }

        private async Task InstallLocalFilesAsync(string[] files)
        {
            foreach (string f in files)
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext is not (".dll" or ".zip" or ".7z" or ".rar" or ".tar" or ".gz" or ".tgz" or ".nobp")) continue;

                SetStatus($"Installing {Path.GetFileName(f)}…");
                var res = await Task.Run(() => ModInstallService.InstallLocalFile(f, config.GameDir, ConfirmGuardWarn, skipSecurityScan: true));
                if (!res.Success)
                {
                    SetStatus(res.Message, warn: true);
                    var dlg = new ScanResultDialog(res.Message, res.Report, allowSkip: res.CanOverrideSecurityBlock) { Owner = this };
                    dlg.ShowDialog();
                    if (dlg.UserChoseSkip)
                    {
                        res = await Task.Run(() => ModInstallService.InstallLocalFile(f, config.GameDir, null, skipSecurityScan: true));
                        SetStatus(res.Message, warn: !res.Success);
                    }
                }
                else
                {
                    SetStatus(res.Message);
                }
            }
            RefreshInstalled();
            TabInstalledBtn.IsChecked = true;
        }

        // Profiles
        private void ProfileNew_Click(object sender, RoutedEventArgs e)
        {
            string name = PromptText("New Profile", "Enter profile name (e.g. PVP, Testing):", okText: "Create");
            if (string.IsNullOrWhiteSpace(name)) return;
            name = name.Trim();
            profiles = ModInstallService.LoadProfiles();
            if (profiles.ProfilesV2.ContainsKey(name) || profiles.Profiles.ContainsKey(name))
            {
                SetStatus($"Profile '{name}' already exists", warn: true);
                return;
            }
            ModInstallService.SaveProfileSnapshot(name, config.GameDir, mergedMods);
            hasUnsavedProfileChanges = false;
            UpdateSaveProfileButton();
            RefreshProfilesCombo();
            SetStatus($"Created profile: {name}");
        }

        private void RenameProfileByName(string oldName)
        {
            string newName = PromptText("Rename Profile", $"New name for '{oldName}':", oldName, okText: "Rename");
            if (string.IsNullOrWhiteSpace(newName)) return;
            newName = newName.Trim();
            if (string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase)) return;

            profiles = ModInstallService.LoadProfiles();
            if (profiles.ProfilesV2.ContainsKey(newName) || profiles.Profiles.ContainsKey(newName))
            {
                SetStatus($"Profile '{newName}' already exists", warn: true);
                return;
            }
            bool renamed = false;
            if (profiles.ProfilesV2.TryGetValue(oldName, out var def))
            {
                profiles.ProfilesV2.Remove(oldName);
                def.Name = newName;
                profiles.ProfilesV2[newName] = def;
                renamed = true;
            }
            if (profiles.Profiles.TryGetValue(oldName, out var list))
            {
                profiles.Profiles.Remove(oldName);
                profiles.Profiles[newName] = list;
                renamed = true;
            }
            if (renamed)
            {
                if (string.Equals(profiles.ActiveProfile, oldName, StringComparison.OrdinalIgnoreCase))
                    profiles.ActiveProfile = newName;
                ModInstallService.SaveProfiles(profiles);
                RefreshProfilesCombo();
                SetStatus($"Renamed profile to: {newName}");
            }
        }

        private void DeleteProfileByName(string targetName)
        {
            profiles = ModInstallService.LoadProfiles();
            int total = profiles.ProfilesV2.Keys.Union(profiles.Profiles.Keys, StringComparer.OrdinalIgnoreCase).Count();
            if (total <= 1 || string.Equals(targetName, "Default", StringComparison.OrdinalIgnoreCase))
            {
                SetStatus("Cannot delete the Default profile", warn: true);
                return;
            }
            if (!ConfirmDarkDialog("Delete Profile", $"Delete profile '{targetName}'?\nInstalled mods will stay on disk.", "Delete", "Cancel", "DangerRed"))
                return;

            profiles.Profiles.Remove(targetName);
            profiles.ProfilesV2.Remove(targetName);
            bool deletedActive = string.Equals(profiles.ActiveProfile, targetName, StringComparison.OrdinalIgnoreCase);
            string next = deletedActive
                ? (profiles.ProfilesV2.Keys.FirstOrDefault() ?? profiles.Profiles.Keys.First())
                : profiles.ActiveProfile;
            ModInstallService.SaveProfiles(profiles);
            if (deletedActive)
            {
                ModInstallService.ApplyProfile(next, config.GameDir);
                hasUnsavedProfileChanges = false;
                UpdateSaveProfileButton();
            }
            RefreshProfilesCombo();
            UpdateEnvironmentBadges();
            RefreshInstalled();
            ApplyCatalogFilter();
            SetStatus($"Deleted profile '{targetName}'");
        }

        private string PromptText(string title, string label, string initial = "", string okText = "OK")
        {
            var win = new Window
            {
                Title = title, Width = 380, Height = 170, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this, ResizeMode = ResizeMode.NoResize, Background = (Brush)FindResource("WindowBg"),
                Foreground = (Brush)FindResource("TextPrimary"), WindowStyle = WindowStyle.None
            };
            var outer = new Border { BorderBrush = new SolidColorBrush(Color.FromRgb(0x33, 0x4A, 0x70)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12) };
            var sp = new StackPanel { Margin = new Thickness(18) };
            sp.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 6) });
            sp.Children.Add(new TextBlock { Text = label, FontSize = 12, Margin = new Thickness(0, 0, 0, 10), Foreground = (Brush)FindResource("TextSecondary") });
            var tbBorder = new Border { Background = (Brush)FindResource("SurfaceSubtle"), BorderBrush = (Brush)FindResource("BorderHairline"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 5, 8, 5) };
            var tb = new TextBox { Text = initial, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brushes.White, CaretBrush = Brushes.White, FontSize = 13 };
            tbBorder.Child = tb;
            sp.Children.Add(tbBorder);
            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            var cancel = new Button { Content = "Cancel", Width = 78, Margin = new Thickness(0, 0, 8, 0), Style = (Style)FindResource("SecondaryBtn"), IsCancel = true };
            var ok = new Button { Content = okText, Width = 84, Style = (Style)FindResource("PrimaryBtn"), IsDefault = true };
            ok.Click += (_, _) => { win.DialogResult = true; win.Close(); };
            btns.Children.Add(cancel); btns.Children.Add(ok);
            sp.Children.Add(btns);
            outer.Child = sp;
            win.Content = outer;
            win.Loaded += (_, _) => { tb.Focus(); tb.SelectAll(); };
            return win.ShowDialog() == true ? tb.Text : null;
        }

        private bool ConfirmDarkDialog(string title, string message, string confirmText, string cancelText, string accentBrushKey = "AccentAmber")
        {
            var win = new Window
            {
                Title = title, Width = 440, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this, ResizeMode = ResizeMode.NoResize, Background = (Brush)FindResource("WindowBg"),
                Foreground = (Brush)FindResource("TextPrimary"), WindowStyle = WindowStyle.None
            };
            var outer = new Border { BorderBrush = new SolidColorBrush(Color.FromRgb(0x33, 0x4A, 0x70)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12) };
            var sp = new StackPanel { Margin = new Thickness(20) };
            var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            header.Children.Add(new TextBlock { Text = "\uE7BA", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 18, Foreground = (Brush)FindResource(accentBrushKey), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            header.Children.Add(new TextBlock { Text = title, FontSize = 15.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(header);
            sp.Children.Add(new TextBlock { Text = message, FontSize = 12.5, Foreground = (Brush)FindResource("TextSecondary"), TextWrapping = TextWrapping.Wrap, LineHeight = 19, Margin = new Thickness(0, 0, 0, 18) });
            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Content = cancelText, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0), Style = (Style)FindResource("SecondaryBtn"), IsCancel = true };
            var ok = new Button { Content = confirmText, Padding = new Thickness(16, 6, 16, 6), Style = (Style)FindResource("PrimaryBtn"), IsDefault = true };
            if (accentBrushKey == "DangerRed") ok.Background = new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26));
            ok.Click += (_, _) => { win.DialogResult = true; win.Close(); };
            btns.Children.Add(cancel); btns.Children.Add(ok);
            sp.Children.Add(btns);
            outer.Child = sp;
            win.Content = outer;
            return win.ShowDialog() == true;
        }

        private void RefreshCatalogUpdateButton()
        {
            int updatesCount = catalogItems.Count(c => c.HasUpdate);
            if (updatesCount > 0)
            {
                UpdateAllBtn.Visibility = Visibility.Visible;
                UpdateAllBtn.Content = $"Update All ({updatesCount})";
            }
            else
            {
                UpdateAllBtn.Visibility = Visibility.Collapsed;
            }
        }

        private async void InstalledUpdate_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not InstalledRowVm vm || vm.IsUpdating) return;
            var rec = mergedMods.FirstOrDefault(r => string.Equals(r.ModId, vm.ModId, StringComparison.OrdinalIgnoreCase));
            if (rec == null || string.IsNullOrEmpty(vm.LatestVersion) || !rec.Mod.Versions.TryGetValue(vm.LatestVersion, out var ver))
                return;

            vm.IsUpdating = true;
            vm.UpdateProgressText = "0%";
            var catalogVm = catalogItems.FirstOrDefault(c => string.Equals(c.ModId, vm.ModId, StringComparison.OrdinalIgnoreCase));
            if (catalogVm != null) { catalogVm.IsBusy = true; catalogVm.ProgressText = "0%"; }

            var progress = new Progress<(int Percent, string Label)>(p =>
            {
                vm.UpdateProgressText = p.Label;
                if (catalogVm != null) catalogVm.ProgressText = p.Label;
                SetStatus($"Updating {vm.Name}: {p.Label}");
            });

            var res = await ModInstallService.InstallFromRegistryAsync(
                rec.ModId, rec.Mod, vm.LatestVersion, ver, config.GameDir, progress,
                installToActiveProfile: config.InstallToActiveProfile,
                verifySha256: config.VerifySha256BeforeInstall,
                isOfficialSource: rec.IsOfficial,
                confirmWarn: ConfirmGuardWarn,
                skipSecurityScan: true);

            vm.IsUpdating = false;
            if (catalogVm != null) catalogVm.IsBusy = false;

            if (!res.Success)
            {
                SetStatus(res.Message, warn: true);
                if (res.Report != null && res.Report.Violations.Count > 0)
                {
                    var dlg = new ScanResultDialog(res.Message, res.Report, allowSkip: res.CanOverrideSecurityBlock) { Owner = this };
                    dlg.ShowDialog();
                    if (dlg.UserChoseSkip)
                    {
                        vm.IsUpdating = true;
                        if (catalogVm != null) catalogVm.IsBusy = true;
                        res = await ModInstallService.InstallFromRegistryAsync(
                            rec.ModId, rec.Mod, vm.LatestVersion, ver, config.GameDir, progress,
                            installToActiveProfile: config.InstallToActiveProfile,
                            verifySha256: config.VerifySha256BeforeInstall,
                            isOfficialSource: rec.IsOfficial,
                            confirmWarn: null,
                            skipSecurityScan: true);
                        vm.IsUpdating = false;
                        if (catalogVm != null) catalogVm.IsBusy = false;
                        SetStatus(res.Success ? $"Updated {vm.Name} to v{vm.LatestVersion}" : res.Message, warn: !res.Success);
                    }
                }
            }
            else
            {
                SetStatus($"Updated {vm.Name} to v{vm.LatestVersion}");
            }

            UpdateEnvironmentBadges();
            RefreshInstalled();
            SyncCatalogInstallStates();
            RefreshCatalogUpdateButton();
        }

        private void InstalledToggle_Click(object sender, RoutedEventArgs e)
        {
            if (isRefreshingUi) return;
            if (sender is not CheckBox cb || cb.Tag is not InstalledRowVm vm) return;
            ModInstallService.SetEntryEnabled(vm.Entry, vm.IsEnabled, config.GameDir);
            hasUnsavedProfileChanges = true;
            UpdateSaveProfileButton();
            UpdateEnvironmentBadges();
            SyncCatalogInstallStates();
            SetStatus($"{vm.Name} {(vm.IsEnabled ? "enabled" : "disabled")} (unsaved)");
        }

        private void InstalledMoreMenu_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not InstalledRowVm vm) return;
            var cm = new ContextMenu { PlacementTarget = btn, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            var folderItem = new MenuItem { Header = "Open Folder" };
            folderItem.Click += (_, _) =>
            {
                btn.Tag = vm;
                InstalledFolder_Click(btn, new RoutedEventArgs());
            };
            cm.Items.Add(folderItem);
            if (vm.RemoveVisibility == Visibility.Visible)
            {
                var removeItem = new MenuItem { Header = "Remove Mod", Foreground = new SolidColorBrush(Color.FromRgb(0xFC, 0xA5, 0xA5)) };
                removeItem.Click += (_, _) =>
                {
                    btn.Tag = vm;
                    InstalledRemove_Click(btn, new RoutedEventArgs());
                };
                cm.Items.Add(removeItem);
            }
            cm.IsOpen = true;
        }

        private void InstalledFolder_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not InstalledRowVm vm) return;
            string first = vm.Entry.Files.FirstOrDefault();
            if (string.IsNullOrEmpty(first)) return;
            string abs = Path.Combine(config.GameDir, first);
            try
            {
                if (File.Exists(abs)) Process.Start("explorer.exe", $"/select,\"{abs}\"");
                else if (Directory.Exists(Path.GetDirectoryName(abs))) Process.Start("explorer.exe", $"\"{Path.GetDirectoryName(abs)}\"");
            }
            catch { }
        }

        private void InstalledRemove_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not InstalledRowVm vm) return;
            if (vm.Entry.IsCore)
            {
                if (!ConfirmDarkDialog("Remove Core Component", $"Remove {vm.Name} from your game folder?\nDependent mods may stop working until reinstalled.", "Remove", "Cancel", "DangerRed"))
                    return;
            }
            ModInstallService.UninstallEntry(vm.Entry, config.GameDir);
            UpdateEnvironmentBadges();
            RefreshInstalled();
            ApplyCatalogFilter();
            SetStatus($"Removed {vm.Name}");
        }

        // Settings & Multi-Repo
        private void BrowseGame_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Select NuclearOption.exe",
                Filter = "NuclearOption.exe|NuclearOption.exe|Executables (*.exe)|*.exe"
            };
            if (dlg.ShowDialog(this) != true) return;
            config.GameDir = Path.GetDirectoryName(dlg.FileName);
            ModInstallService.SaveConfig(config);
            SettingsGameDir.Text = config.GameDir;
            UpdateEnvironmentBadges();
            SetStatus("Game directory saved");
        }

        private async void AddRepo_Click(object sender, RoutedEventArgs e)
        {
            string url = (AddRepoUrlBox.Text ?? "").Trim();
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || !url.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                SetStatus("Repository URL must start with https:// and end with .json", warn: true);
                return;
            }
            if (config.Repositories.Count(r => !r.IsOfficial && !r.IsManaged) >= 3)
            {
                SetStatus("Maximum 3 custom repositories allowed (4 total with Official).", warn: true);
                return;
            }
            if (config.Repositories.Any(r => string.Equals(r.Url, url, StringComparison.OrdinalIgnoreCase)))
            {
                SetStatus("Repository already added", warn: true);
                return;
            }

            bool confirmed = ConfirmDarkDialog(
                "Third-Party Repository Warning",
                "Warning: Third-party repositories are not officially verified by NOHub. Use them at your own risk.\n\nBuilt-in ModScanner will still scan downloaded .dll files before installation.",
                "Add Anyway",
                "Cancel",
                "AccentAmber");
            if (!confirmed) return;

            string name = new Uri(url).Host;
            try
            {
                var segs = new Uri(url).Segments;
                if (segs.Length >= 3) name = $"{segs[1].Trim('/')}/{segs[2].Trim('/')}";
            }
            catch { }

            config.Repositories.Add(new RepositorySource { Name = name, Url = url, IsEnabled = true, IsOfficial = false });
            ModInstallService.SaveConfig(config);
            AddRepoUrlBox.Text = "";
            RefreshReposList();
            await RefreshCatalogAsync();
        }

        private async void ToggleRepo_Click(object sender, RoutedEventArgs e)
        {
            ModInstallService.SaveConfig(config);
            await RefreshCatalogAsync();
        }

        private async void RemoveRepo_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not RepoRowVm vm || vm.Source.IsOfficial) return;
            config.Repositories.Remove(vm.Source);
            ModInstallService.SaveConfig(config);
            RefreshReposList();
            await RefreshCatalogAsync();
        }

        private void AppSetting_Changed(object sender, RoutedEventArgs e)
        {
            config.AutoCheckUpdatesOnLaunch = ChkAutoUpdate.IsChecked == true;
            config.MinimizeToTrayOnClose = ChkMinimizeTray.IsChecked == true;
            config.InstallToActiveProfile = ChkActiveProfile.IsChecked == true;
            config.VerifySha256BeforeInstall = true;
            ModInstallService.SaveConfig(config);
            SetStatus("Application settings saved");
        }

        private void ShowAntivirusRemovedNoticeDialog()
        {
            bool accepted = false;
            int secondsLeft = 5;

            var dlg = new Window
            {
                Owner = this,
                Title = "Important Security Notice — NOHub v2.2.2",
                Width = 560,
                SizeToContent = SizeToContent.Height,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            dlg.Closing += (_, e) =>
            {
                if (!accepted) e.Cancel = true;
            };

            var outer = new Border
            {
                Background = (Brush)FindResource("WindowBg"),
                BorderBrush = (Brush)FindResource("DangerBorder"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(24, 22, 24, 20),
                Margin = new Thickness(12)
            };
            outer.Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = Colors.Black, Opacity = 0.45, BlurRadius = 24, ShadowDepth = 6
            };

            var sp = new StackPanel();
            sp.Children.Add(new TextBlock
            {
                Text = "Important Security Notice",
                FontSize = 17,
                FontWeight = FontWeights.Bold,
                Foreground = (Brush)FindResource("DangerRed"),
                Margin = new Thickness(0, 0, 0, 12)
            });

            var bodyBox = new Border
            {
                Background = (Brush)FindResource("SurfaceSubtle"),
                BorderBrush = (Brush)FindResource("BorderHairline"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 12, 14, 12),
                Margin = new Thickness(0, 0, 0, 16)
            };
            var bodyStack = new StackPanel();
            bodyStack.Children.Add(new TextBlock
            {
                Text = "The built-in in-app antivirus / security scanner has been completely removed in NOHub v2.2.2 due to frequent user complaints and inaccurate detections (false positives). We sincerely apologize for any inconvenience this caused.",
                FontSize = 12.5,
                Foreground = (Brush)FindResource("TextPrimary"),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 19,
                Margin = new Thickness(0, 0, 0, 10)
            });
            bodyStack.Children.Add(new TextBlock
            {
                Text = "From now on, you take full responsibility for any mods you install from external repositories and sources outside the official NOHub registry — including NOMNOM and local files. Please be careful and only install mods from authors and sources you trust.",
                FontSize = 12.5,
                Foreground = (Brush)FindResource("TextSecondary"),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 19,
                Margin = new Thickness(0, 0, 0, 10)
            });
            bodyStack.Children.Add(new TextBlock
            {
                Text = "Note: Basic SHA-256 integrity checks for official NOHub registry downloads and archive path-boundary protections remain active. This notice will not be shown again once you confirm.",
                FontSize = 11.5,
                Foreground = (Brush)FindResource("TextMuted"),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 17
            });
            bodyBox.Child = bodyStack;
            sp.Children.Add(bodyBox);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var applyBtn = new Button
            {
                Content = $"Apply ({secondsLeft}s)",
                Style = (Style)FindResource("PrimaryBtn"),
                Padding = new Thickness(20, 8, 20, 8),
                IsEnabled = false
            };

            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (_, _) =>
            {
                secondsLeft--;
                if (secondsLeft <= 0)
                {
                    timer.Stop();
                    applyBtn.Content = "Apply";
                    applyBtn.IsEnabled = true;
                }
                else
                {
                    applyBtn.Content = $"Apply ({secondsLeft}s)";
                }
            };
            dlg.Loaded += (_, _) => timer.Start();
            dlg.Closed += (_, _) => timer.Stop();

            applyBtn.Click += (_, _) => { accepted = true; dlg.Close(); };

            btns.Children.Add(applyBtn);
            sp.Children.Add(btns);
            outer.Child = sp;
            dlg.Content = outer;

            SetModalBackdrop(true);
            try { dlg.ShowDialog(); }
            finally { SetModalBackdrop(false); }
        }

        private void AddRepoUrlBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            AddRepoPlaceholder.Visibility = string.IsNullOrEmpty(AddRepoUrlBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OpenRepoHome_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo { FileName = "https://github.com/nonze-inz8/NOHUB", UseShellExecute = true }); } catch { }
        }

        private async void CheckUpdate_Click(object sender, RoutedEventArgs e) => await CheckForUpdatesAsync(silent: false);

        private async void InstallAppUpdate_Click(object sender, RoutedEventArgs e)
        {
            if (pendingAppRelease == null || isUpdatingApp) return;
            await RunAppSelfUpdateAsync(pendingAppRelease);
        }

        private async Task CheckForUpdatesAsync(bool silent)
        {
            if (!silent)
            {
                SettingsUpdateStatus.Text = "Checking…";
                SettingsUpdateStatus.Foreground = (Brush)FindResource("TextSecondary");
            }
            var latest = await ModInstallService.CheckLatestAppReleaseAsync(HubConfig.OfficialRepoSlug);
            if (latest == null || string.IsNullOrEmpty(latest.TagName))
            {
                pendingAppRelease = null;
                InstallAppUpdateBtn.Visibility = Visibility.Collapsed;
                SettingsUpdateStatus.Text = $"✓ Up to date (v{CurrentAppVersion})";
                SettingsUpdateStatus.Foreground = (Brush)FindResource("AccentGreen");
                return;
            }
            if (ModInstallService.CompareVersions(latest.TagName, CurrentAppVersion) > 0)
            {
                pendingAppRelease = latest;
                SettingsUpdateStatus.Text = $"Update available: {latest.TagName}";
                SettingsUpdateStatus.Foreground = (Brush)FindResource("AccentAmber");
                InstallAppUpdateBtn.Content = $"Update to {latest.TagName}";
                InstallAppUpdateBtn.Visibility = Visibility.Visible;

                if (!string.IsNullOrEmpty(latest.DownloadUrl))
                {
                    if (ShowUpdateAvailableDialog(latest))
                        await RunAppSelfUpdateAsync(latest);
                }
            }
            else
            {
                pendingAppRelease = null;
                InstallAppUpdateBtn.Visibility = Visibility.Collapsed;
                SettingsUpdateStatus.Text = $"✓ Up to date (v{CurrentAppVersion})";
                SettingsUpdateStatus.Foreground = (Brush)FindResource("AccentGreen");
            }
        }

        private void SetModalBackdrop(bool active)
        {
            if (active)
            {
                ModalDimOverlay.Visibility = Visibility.Visible;
                MainContentRoot.Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 8, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance };
            }
            else
            {
                ModalDimOverlay.Visibility = Visibility.Collapsed;
                MainContentRoot.Effect = null;
            }
        }

        private bool ShowUpdateAvailableDialog(ModInstallService.AppReleaseInfo release)
        {
            bool accepted = false;
            var dlg = new Window
            {
                Owner = this,
                Title = $"NOHub {release.TagName} Available",
                Width = 520,
                SizeToContent = SizeToContent.Height,
                MaxHeight = 560,
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = (Brush)FindResource("WindowBg"),
                Foreground = (Brush)FindResource("TextPrimary"),
                FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
                UseLayoutRounding = true,
                SnapsToDevicePixels = true
            };

            var root = new StackPanel { Margin = new Thickness(24, 20, 24, 18) };
            var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            header.Children.Add(new System.Windows.Shapes.Path
            {
                Data = (Geometry)FindResource("GeoAlertTriangle"),
                Fill = (Brush)FindResource("AccentAmber"),
                Width = 16, Height = 16, Stretch = Stretch.None,
                Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center
            });
            header.Children.Add(new TextBlock
            {
                Text = $"NOHub {release.TagName} Available",
                FontSize = 16, FontWeight = FontWeights.Bold,
                Foreground = (Brush)FindResource("TextPrimary"), VerticalAlignment = VerticalAlignment.Center
            });
            root.Children.Add(header);

            root.Children.Add(new TextBlock
            {
                Text = $"Version v{CurrentAppVersion} → {release.TagName}",
                FontSize = 12, Foreground = (Brush)FindResource("TextMuted"),
                Margin = new Thickness(0, 0, 0, 12)
            });

            string notes = string.IsNullOrWhiteSpace(release.ReleaseNotes)
                ? "Bug fixes and stability improvements."
                : release.ReleaseNotes.Trim();
            var doc = BuildMarkdownFlowDocument(notes);
            var viewer = new FlowDocumentScrollViewer
            {
                Document = doc,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                MaxHeight = 280,
                IsToolBarVisible = false,
                Background = (Brush)FindResource("SurfaceSubtle"),
                Margin = new Thickness(0)
            };
            root.Children.Add(new Border
            {
                Background = (Brush)FindResource("SurfaceSubtle"),
                BorderBrush = (Brush)FindResource("BorderHairline"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(4),
                Child = viewer,
                Margin = new Thickness(0, 0, 0, 12)
            });

            root.Children.Add(new TextBlock
            {
                Text = "Your settings, installed list, and profiles inside data\\ will be preserved.",
                FontSize = 11.5, Foreground = (Brush)FindResource("TextMuted"),
                Margin = new Thickness(0, 0, 0, 14)
            });

            var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var laterBtn = new Button { Content = "Later", Style = (Style)FindResource("SecondaryBtn"), Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(0, 0, 8, 0) };
            laterBtn.Click += (_, _) => { accepted = false; dlg.Close(); };
            var updateBtn = new Button { Content = "Update & Restart", Style = (Style)FindResource("PrimaryBtn"), Padding = new Thickness(16, 7, 16, 7) };
            updateBtn.Click += (_, _) => { accepted = true; dlg.Close(); };
            footer.Children.Add(laterBtn);
            footer.Children.Add(updateBtn);
            root.Children.Add(footer);

            dlg.Content = new Border
            {
                BorderBrush = (Brush)FindResource("BorderHi"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Background = (Brush)FindResource("WindowBg"),
                Child = root
            };
            dlg.AllowsTransparency = true;
            dlg.Background = Brushes.Transparent;
            SetModalBackdrop(true);
            try
            {
                dlg.ShowDialog();
            }
            finally
            {
                SetModalBackdrop(false);
            }
            return accepted;
        }

        private static System.Windows.Documents.FlowDocument BuildMarkdownFlowDocument(string md)
        {
            var doc = new System.Windows.Documents.FlowDocument
            {
                PagePadding = new Thickness(12, 10, 12, 10),
                FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
                FontSize = 12.5,
                Foreground = new SolidColorBrush(Color.FromRgb(0xC8, 0xCF, 0xDA))
            };
            var lines = (md ?? "").Replace("\r\n", "\n").Split('\n');
            foreach (var raw in lines)
            {
                string line = raw.TrimEnd();
                if (string.IsNullOrWhiteSpace(line)) continue;
                var p = new System.Windows.Documents.Paragraph { Margin = new Thickness(0, 2, 0, 4), LineHeight = 18 };
                if (line.StartsWith("### "))
                {
                    p.Margin = new Thickness(0, 8, 0, 3);
                    p.FontSize = 13;
                    p.FontWeight = FontWeights.SemiBold;
                    p.Foreground = new SolidColorBrush(Color.FromRgb(0xF3, 0xF4, 0xF6));
                    AddInlineMarkdown(p, line[4..].Trim());
                }
                else if (line.StartsWith("## "))
                {
                    p.Margin = new Thickness(0, 4, 0, 6);
                    p.FontSize = 14;
                    p.FontWeight = FontWeights.Bold;
                    p.Foreground = new SolidColorBrush(Color.FromRgb(0xF3, 0xF4, 0xF6));
                    AddInlineMarkdown(p, line[3..].Trim());
                }
                else if (line.StartsWith("# "))
                {
                    p.Margin = new Thickness(0, 2, 0, 6);
                    p.FontSize = 15;
                    p.FontWeight = FontWeights.Bold;
                    p.Foreground = new SolidColorBrush(Color.FromRgb(0xF3, 0xF4, 0xF6));
                    AddInlineMarkdown(p, line[2..].Trim());
                }
                else if (line.TrimStart().StartsWith("- ") || line.TrimStart().StartsWith("* "))
                {
                    p.Margin = new Thickness(12, 1, 0, 3);
                    p.Inlines.Add(new System.Windows.Documents.Run("• ") { Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)) });
                    AddInlineMarkdown(p, line.TrimStart()[2..].Trim());
                }
                else
                {
                    AddInlineMarkdown(p, line.Trim());
                }
                doc.Blocks.Add(p);
            }
            return doc;
        }

        private static void AddInlineMarkdown(System.Windows.Documents.Paragraph p, string text)
        {
            var rx = new System.Text.RegularExpressions.Regex(@"(\*\*[^*]+\*\*|`[^`]+`)");
            int idx = 0;
            foreach (System.Text.RegularExpressions.Match m in rx.Matches(text))
            {
                if (m.Index > idx)
                    p.Inlines.Add(new System.Windows.Documents.Run(text[idx..m.Index]));
                string tok = m.Value;
                if (tok.StartsWith("**") && tok.EndsWith("**") && tok.Length > 4)
                {
                    p.Inlines.Add(new System.Windows.Documents.Bold(new System.Windows.Documents.Run(tok[2..^2]))
                    {
                        Foreground = new SolidColorBrush(Color.FromRgb(0xF3, 0xF4, 0xF6))
                    });
                }
                else if (tok.StartsWith('`') && tok.EndsWith('`') && tok.Length > 2)
                {
                    p.Inlines.Add(new System.Windows.Documents.Run($" {tok[1..^1]} ")
                    {
                        FontFamily = new FontFamily("Consolas"),
                        FontSize = 11.5,
                        Background = new SolidColorBrush(Color.FromRgb(0x20, 0x24, 0x2A)),
                        Foreground = new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB))
                    });
                }
                idx = m.Index + m.Length;
            }
            if (idx < text.Length)
                p.Inlines.Add(new System.Windows.Documents.Run(text[idx..]));
        }

        private async Task RunAppSelfUpdateAsync(ModInstallService.AppReleaseInfo release)
        {
            if (isUpdatingApp || release == null) return;
            isUpdatingApp = true;
            InstallAppUpdateBtn.IsEnabled = false;

            var progWin = new UpdateProgressWindow(release.TagName);
            this.Hide();
            progWin.Show();

            var prog = new Progress<(int Percent, string Label)>(p =>
            {
                progWin.UpdateProgress(p.Percent, p.Label);
            });

            var (ok, message) = await ModInstallService.DownloadAndApplyPortableUpdateAsync(release, prog);
            if (ok)
            {
                progWin.UpdateProgress(100, "Restarting NOHub…");
                await Task.Delay(120);
                isRealExit = true;
                try { trayIcon?.Dispose(); } catch { }
                try { progWin.Close(); } catch { }
                Environment.Exit(0);
            }
            else
            {
                progWin.Close();
                this.Show();
                isUpdatingApp = false;
                InstallAppUpdateBtn.IsEnabled = true;
                InstallAppUpdateBtn.Content = $"Update to {release.TagName}";
                SettingsUpdateStatus.Text = "Update failed";
                SettingsUpdateStatus.Foreground = (Brush)FindResource("DangerRed");
                SetStatus(message, warn: true);
            }
        }

        // -------- Settings Customization: Interactive HSV Color Wheel --------
        private double currentHue = 21.0;
        private double currentSat = 0.90;
        private double currentVal = 0.91;

        private void InitColorWheel()
        {
            // Compact preset + HEX customization mode (no wheel/slider)
        }

        private void ColorWheel_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) { }
        private void ColorWheel_MouseMove(object sender, System.Windows.Input.MouseEventArgs e) { }
        private void ColorWheel_MouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e) { }
        private void ColorBrightnessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) { }

        private void AccentHexBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter)
                ApplyHexFromBox();
        }

        private void AccentHexBox_LostFocus(object sender, RoutedEventArgs e) => ApplyHexFromBox();

        private void ApplyHexFromBox()
        {
            if (TryParseHexColor(AccentHexBox.Text, out Color c))
                ApplyAccentColor(c, saveConfig: true, syncWheel: true);
        }

        private void PresetAccent_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button b && b.Tag is string hex && TryParseHexColor(hex, out Color c))
                ApplyAccentColor(c, saveConfig: true, syncWheel: true);
        }

        private void ThemeRadio_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;
            string next = ThemeLightBtn?.IsChecked == true ? "Light" : "Dark";
            ApplyTheme(next, saveConfig: true);
        }

        private void ApplyTheme(string theme, bool saveConfig)
        {
            bool light = string.Equals(theme, "Light", StringComparison.OrdinalIgnoreCase);
            CatalogCardVm.IsLightTheme = light;
            CatalogCardVm.CategoryBrushCache.Clear();

            var res = Application.Current.Resources;
            if (light)
            {
                // iOS 26 Liquid Glass Light
                res["WindowBg"] = new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF7));
                res["SurfaceCard"] = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
                res["SurfaceCardHover"] = new SolidColorBrush(Color.FromRgb(0xF7, 0xF7, 0xFA));
                res["SurfaceSubtle"] = new SolidColorBrush(Color.FromRgb(0xEC, 0xEC, 0xF2));
                res["ControlBg"] = new SolidColorBrush(Color.FromRgb(0xE5, 0xE5, 0xEA));
                res["ControlBgHover"] = new SolidColorBrush(Color.FromRgb(0xD8, 0xD8, 0xDE));
                res["BorderHairline"] = new SolidColorBrush(Color.FromArgb(0x20, 0x3C, 0x3C, 0x43));
                res["BorderHi"] = new SolidColorBrush(Color.FromArgb(0x36, 0x3C, 0x3C, 0x43));
                res["TextPrimary"] = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E));
                res["TextSecondary"] = new SolidColorBrush(Color.FromRgb(0x48, 0x48, 0x4A));
                res["TextMuted"] = new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93));
                res["CatActiveText"] = new SolidColorBrush(Color.FromRgb(0xC2, 0x41, 0x0C));
                res["CatHoverBg"] = new SolidColorBrush(Color.FromArgb(0x12, 0x3C, 0x3C, 0x43));
                res["ToggleOffTrack"] = new SolidColorBrush(Color.FromRgb(0xD1, 0xD1, 0xD6));
                res["ToggleOffBorder"] = new SolidColorBrush(Color.FromRgb(0xC7, 0xC7, 0xCC));
                res["ToggleOffThumb"] = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
                res["InstalledBadgeBg"] = new SolidColorBrush(Color.FromRgb(0xDC, 0xFC, 0xE7));
                res["InstalledBadgeBorder"] = new SolidColorBrush(Color.FromRgb(0x86, 0xEF, 0xAC));
                res["InstalledBadgeFg"] = new SolidColorBrush(Color.FromRgb(0x15, 0x80, 0x3D));
                res["DangerBg"] = new SolidColorBrush(Color.FromRgb(0xFE, 0xE2, 0xE2));
                res["DangerBgHover"] = new SolidColorBrush(Color.FromRgb(0xFE, 0xCA, 0xCA));
                res["DangerBorder"] = new SolidColorBrush(Color.FromRgb(0xFC, 0xA5, 0xA5));
                res["DangerFg"] = new SolidColorBrush(Color.FromRgb(0xB9, 0x1C, 0x1C));
                res["AmberBadgeBg"] = new SolidColorBrush(Color.FromRgb(0xFE, 0xF3, 0xC7));
                res["AmberBadgeBorder"] = new SolidColorBrush(Color.FromRgb(0xFC, 0xD3, 0x4D));
                res["AmberBadgeFg"] = new SolidColorBrush(Color.FromRgb(0x92, 0x40, 0x0E));
                res["AccentGreen"] = new SolidColorBrush(Color.FromRgb(0x15, 0x80, 0x3D));
                res["ScrollThumbBg"] = new SolidColorBrush(Color.FromArgb(0x48, 0x3C, 0x3C, 0x43));
            }
            else
            {
                res["WindowBg"] = new SolidColorBrush(Color.FromRgb(0x11, 0x13, 0x15));
                res["SurfaceCard"] = new SolidColorBrush(Color.FromRgb(0x17, 0x1A, 0x1E));
                res["SurfaceCardHover"] = new SolidColorBrush(Color.FromRgb(0x1D, 0x21, 0x26));
                res["SurfaceSubtle"] = new SolidColorBrush(Color.FromRgb(0x12, 0x15, 0x18));
                res["ControlBg"] = new SolidColorBrush(Color.FromRgb(0x1C, 0x1F, 0x24));
                res["ControlBgHover"] = new SolidColorBrush(Color.FromRgb(0x24, 0x28, 0x2F));
                res["BorderHairline"] = new SolidColorBrush(Color.FromRgb(0x26, 0x2A, 0x30));
                res["BorderHi"] = new SolidColorBrush(Color.FromRgb(0x38, 0x3E, 0x47));
                res["TextPrimary"] = new SolidColorBrush(Color.FromRgb(0xF3, 0xF4, 0xF6));
                res["TextSecondary"] = new SolidColorBrush(Color.FromRgb(0xB8, 0xBF, 0xC9));
                res["TextMuted"] = new SolidColorBrush(Color.FromRgb(0x76, 0x7F, 0x8C));
                res["CatActiveText"] = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
                res["CatHoverBg"] = new SolidColorBrush(Color.FromArgb(0x0E, 0xFF, 0xFF, 0xFF));
                res["ToggleOffTrack"] = new SolidColorBrush(Color.FromRgb(0x2B, 0x30, 0x38));
                res["ToggleOffBorder"] = new SolidColorBrush(Color.FromRgb(0x3C, 0x42, 0x4D));
                res["ToggleOffThumb"] = new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1));
                res["InstalledBadgeBg"] = new SolidColorBrush(Color.FromRgb(0x14, 0x26, 0x20));
                res["InstalledBadgeBorder"] = new SolidColorBrush(Color.FromRgb(0x28, 0x54, 0x45));
                res["InstalledBadgeFg"] = new SolidColorBrush(Color.FromRgb(0x34, 0xD3, 0x99));
                res["DangerBg"] = new SolidColorBrush(Color.FromRgb(0x28, 0x15, 0x1A));
                res["DangerBgHover"] = new SolidColorBrush(Color.FromRgb(0x3B, 0x1A, 0x22));
                res["DangerBorder"] = new SolidColorBrush(Color.FromRgb(0x5C, 0x24, 0x2E));
                res["DangerFg"] = new SolidColorBrush(Color.FromRgb(0xFC, 0xA5, 0xA5));
                res["AmberBadgeBg"] = new SolidColorBrush(Color.FromRgb(0x25, 0x1C, 0x14));
                res["AmberBadgeBorder"] = new SolidColorBrush(Color.FromRgb(0x59, 0x3B, 0x1F));
                res["AmberBadgeFg"] = new SolidColorBrush(Color.FromRgb(0xFB, 0x92, 0x3C));
                res["AccentGreen"] = new SolidColorBrush(Color.FromRgb(0x34, 0xD3, 0x99));
                res["ScrollThumbBg"] = new SolidColorBrush(Color.FromRgb(0x30, 0x35, 0x3E));
            }
            if (IsLoaded)
            {
                foreach (var c in catalogItems) c.NotifyThemeChanged();
                foreach (var r in installedItems) r.NotifyThemeChanged();
                foreach (var l in logItems) l.NotifyThemeChanged();
                try { ApplyCatalogFilterCore(); } catch { }
                try { RefreshInstalled(); } catch { }
                try { RefreshProfilesCombo(); } catch { }
            }
            if (saveConfig)
            {
                config.Theme = light ? "Light" : "Dark";
                ModInstallService.SaveConfig(config);
            }
        }

        private static void AnimateContentEnter(UIElement el)
        {
            if (el == null) return;
            var tt = new TranslateTransform(0, 6);
            el.RenderTransform = tt;
            var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
            el.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.55, 1.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
            tt.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(6, 0, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
        }

        private void ResetAccentColor_Click(object sender, RoutedEventArgs e)
        {
            ApplyAccentColor(Color.FromRgb(0xE8, 0x63, 0x1A), saveConfig: true, syncWheel: true);
        }

        private void ApplyAccentColor(Color baseCol, bool saveConfig, bool syncWheel)
        {
            ColorToHsv(baseCol, out double h, out double s, out double v);
            currentHue = h;
            currentSat = s;
            currentVal = Math.Clamp(v, 0.35, 1.0);

            Color hoverCol = HsvToColor(h, Math.Max(0, s * 0.88), Math.Min(1.0, v + 0.12));
            double lum = (0.299 * baseCol.R + 0.587 * baseCol.G + 0.114 * baseCol.B) / 255.0;
            Color fgCol = lum > 0.62 ? Color.FromRgb(0x14, 0x10, 0x0D) : Colors.White;

            var res = Application.Current.Resources;
            res["AccentOrange"] = new SolidColorBrush(baseCol);
            res["AccentOrangeHover"] = new SolidColorBrush(hoverCol);
            res["AccentBlue"] = new SolidColorBrush(baseCol);
            res["AccentBlueHover"] = new SolidColorBrush(hoverCol);
            res["AccentForeground"] = new SolidColorBrush(fgCol);
            res["AccentSoftBg"] = new SolidColorBrush(Color.FromArgb(0x20, baseCol.R, baseCol.G, baseCol.B));
            res["AccentSoftBorder"] = new SolidColorBrush(Color.FromArgb(0x48, baseCol.R, baseCol.G, baseCol.B));

            string hex = $"#{baseCol.R:X2}{baseCol.G:X2}{baseCol.B:X2}";
            if (AccentHexBox != null) AccentHexBox.Text = hex;

            if (saveConfig)
            {
                config.AccentColorHex = hex;
                ModInstallService.SaveConfig(config);
            }
        }

        private static bool TryParseHexColor(string input, out Color color)
        {
            color = Color.FromRgb(0xE8, 0x63, 0x1A);
            if (string.IsNullOrWhiteSpace(input)) return false;
            string s = input.Trim();
            if (!s.StartsWith('#')) s = "#" + s;
            if (s.Length != 7) return false;
            try
            {
                color = (Color)ColorConverter.ConvertFromString(s);
                return true;
            }
            catch { return false; }
        }

        private static Color HsvToColor(double h, double s, double v)
        {
            h = (h % 360 + 360) % 360;
            double c = v * s;
            double x = c * (1 - Math.Abs((h / 60.0) % 2 - 1));
            double m = v - c;
            (double r1, double g1, double b1) = h < 60 ? (c, x, 0.0)
                : h < 120 ? (x, c, 0.0)
                : h < 180 ? (0.0, c, x)
                : h < 240 ? (0.0, x, c)
                : h < 300 ? (x, 0.0, c)
                : (c, 0.0, x);
            return Color.FromRgb(
                (byte)Math.Clamp(Math.Round((r1 + m) * 255), 0, 255),
                (byte)Math.Clamp(Math.Round((g1 + m) * 255), 0, 255),
                (byte)Math.Clamp(Math.Round((b1 + m) * 255), 0, 255));
        }

        private static void ColorToHsv(Color col, out double h, out double s, out double v)
        {
            double r = col.R / 255.0, g = col.G / 255.0, b = col.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            double d = max - min;
            v = max;
            s = max == 0 ? 0 : d / max;
            if (d == 0) h = 0;
            else if (max == r) h = 60 * (((g - b) / d) % 6);
            else if (max == g) h = 60 * (((b - r) / d) + 2);
            else h = 60 * (((r - g) / d) + 4);
            if (h < 0) h += 360;
        }

        // Launch buttons (Steam-style split PLAY button + rememberable mode dialog + auto log archiving)
        private void PlayModded_Click(object sender, RoutedEventArgs e) => LaunchGameWithLogArchive(modded: true);

        private void PlayVanilla_Click(object sender, RoutedEventArgs e) => LaunchGameWithLogArchive(modded: false);

        private void PlayMain_Click(object sender, RoutedEventArgs e)
        {
            string mode = (config.DefaultLaunchMode ?? "").Trim();
            if (string.Equals(mode, "Modded", StringComparison.OrdinalIgnoreCase))
            {
                LaunchGameWithLogArchive(modded: true);
                return;
            }
            if (string.Equals(mode, "Vanilla", StringComparison.OrdinalIgnoreCase))
            {
                LaunchGameWithLogArchive(modded: false);
                return;
            }
            ShowSteamLaunchDialog();
        }

        private void PlayDrop_Click(object sender, RoutedEventArgs e)
        {
            string cur = (config.DefaultLaunchMode ?? "").Trim();
            var cm = new ContextMenu
            {
                PlacementTarget = PlayDropBtn,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Top
            };

            var mModded = new MenuItem { Header = "Play Modded" };
            mModded.Click += (_, _) => LaunchGameWithLogArchive(modded: true);
            var mVanilla = new MenuItem { Header = "Play Vanilla" };
            mVanilla.Click += (_, _) => LaunchGameWithLogArchive(modded: false);
            cm.Items.Add(mModded);
            cm.Items.Add(mVanilla);

            if (!string.IsNullOrEmpty(cur))
            {
                var sep = new Separator
                {
                    Margin = new Thickness(6, 4, 6, 4),
                    Height = 1,
                    Background = (Brush)FindResource("BorderHairline")
                };
                sep.Template = new ControlTemplate(typeof(Separator))
                {
                    VisualTree = new FrameworkElementFactory(typeof(Border))
                };
                sep.Template.VisualTree.SetValue(Border.HeightProperty, 1.0);
                sep.Template.VisualTree.SetValue(Border.BackgroundProperty, FindResource("BorderHairline"));
                cm.Items.Add(sep);

                var mReset = new MenuItem
                {
                    Header = $"Reset default ({cur})",
                    Foreground = (Brush)FindResource("TextMuted")
                };
                mReset.Click += (_, _) =>
                {
                    config.DefaultLaunchMode = "";
                    ModInstallService.SaveConfig(config);
                    UpdatePlayButtonTooltip();
                    SetStatus("Launch mode reset — PLAY will ask again.");
                };
                cm.Items.Add(mReset);
            }

            cm.IsOpen = true;
        }

        private void UpdatePlayButtonTooltip()
        {
            if (PlayMainBtn == null) return;
            string mode = (config.DefaultLaunchMode ?? "").Trim();
            PlayMainBtn.ToolTip = mode switch
            {
                "Modded" => "Launch Nuclear Option (Modded) — click ▾ to switch",
                "Vanilla" => "Launch Nuclear Option (Vanilla) — click ▾ to switch",
                _ => "Launch Nuclear Option"
            };
        }

        private void ShowSteamLaunchDialog()
        {
            bool confirmed = false;
            bool chosenModded = true;

            var dlg = new Window
            {
                Owner = this,
                Title = "Launch Nuclear Option",
                Width = 440,
                SizeToContent = SizeToContent.Height,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };

            var outer = new Border
            {
                Background = (Brush)FindResource("WindowBg"),
                BorderBrush = (Brush)FindResource("BorderHi"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(22, 20, 22, 18),
                Margin = new Thickness(12),
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Colors.Black, Opacity = 0.45, BlurRadius = 24, ShadowDepth = 6
                }
            };

            var sp = new StackPanel();
            sp.Children.Add(new TextBlock
            {
                Text = "Select Launch Option",
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = (Brush)FindResource("TextPrimary"),
                Margin = new Thickness(0, 0, 0, 4)
            });
            sp.Children.Add(new TextBlock
            {
                Text = "Choose how you want to start Nuclear Option.",
                FontSize = 12,
                Foreground = (Brush)FindResource("TextMuted"),
                Margin = new Thickness(0, 0, 0, 14)
            });

            Border cardModded = null, cardVanilla = null;
            System.Windows.Shapes.Ellipse dotModded = null, dotVanilla = null;
            Border ringModded = null, ringVanilla = null;

            void SyncSelection()
            {
                var accent = (Brush)FindResource("AccentOrange");
                var softBg = (Brush)FindResource("AccentSoftBg");
                var subBg = (Brush)FindResource("SurfaceSubtle");
                var hairline = (Brush)FindResource("BorderHairline");
                var muted = (Brush)FindResource("TextMuted");

                cardModded.Background = chosenModded ? softBg : subBg;
                cardModded.BorderBrush = chosenModded ? accent : hairline;
                ringModded.BorderBrush = chosenModded ? accent : muted;
                dotModded.Visibility = chosenModded ? Visibility.Visible : Visibility.Collapsed;

                cardVanilla.Background = !chosenModded ? softBg : subBg;
                cardVanilla.BorderBrush = !chosenModded ? accent : hairline;
                ringVanilla.BorderBrush = !chosenModded ? accent : muted;
                dotVanilla.Visibility = !chosenModded ? Visibility.Visible : Visibility.Collapsed;
            }

            Border MakeOptionCard(bool isModded, string title, string subtitle, out Border ring, out System.Windows.Shapes.Ellipse dot)
            {
                ring = new Border
                {
                    Width = 18,
                    Height = 18,
                    CornerRadius = new CornerRadius(9),
                    BorderThickness = new Thickness(1.8),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 12, 0)
                };
                dot = new System.Windows.Shapes.Ellipse
                {
                    Width = 8,
                    Height = 8,
                    Fill = (Brush)FindResource("AccentOrange"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                ring.Child = dot;

                var card = new Border
                {
                    BorderThickness = new Thickness(1.2),
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(14, 11, 14, 11),
                    Margin = new Thickness(0, 0, 0, 8),
                    Cursor = System.Windows.Input.Cursors.Hand
                };
                var row = new DockPanel();
                DockPanel.SetDock(ring, Dock.Left);
                row.Children.Add(ring);
                var txt = new StackPanel();
                txt.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("TextPrimary") });
                txt.Children.Add(new TextBlock { Text = subtitle, FontSize = 11.5, Foreground = (Brush)FindResource("TextMuted"), Margin = new Thickness(0, 2, 0, 0) });
                row.Children.Add(txt);
                card.Child = row;
                card.MouseLeftButtonUp += (_, _) =>
                {
                    chosenModded = isModded;
                    SyncSelection();
                };
                return card;
            }

            cardModded = MakeOptionCard(true, "Play Nuclear Option (Modded)", "Launch with BepInEx and your active profile mods.", out ringModded, out dotModded);
            cardVanilla = MakeOptionCard(false, "Play Nuclear Option (Vanilla)", "Launch clean without any mods loaded.", out ringVanilla, out dotVanilla);
            SyncSelection();
            sp.Children.Add(cardModded);
            sp.Children.Add(cardVanilla);

            var toggleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 8, 0, 16), VerticalAlignment = VerticalAlignment.Center };
            var chkAlways = new CheckBox
            {
                Style = (Style)FindResource("ModToggleSwitch"),
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var lblAlways = new TextBlock
            {
                Text = "Always use this option",
                Foreground = (Brush)FindResource("TextSecondary"),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            lblAlways.MouseLeftButtonUp += (_, _) => chkAlways.IsChecked = chkAlways.IsChecked != true;
            toggleRow.Children.Add(chkAlways);
            toggleRow.Children.Add(lblAlways);
            sp.Children.Add(toggleRow);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancelBtn = new Button
            {
                Content = "Cancel",
                Style = (Style)FindResource("SecondaryBtn"),
                Padding = new Thickness(16, 7, 16, 7),
                Margin = new Thickness(0, 0, 8, 0),
                IsCancel = true
            };
            var playBtn = new Button
            {
                Content = "▶  Play",
                Style = (Style)FindResource("PrimaryBtn"),
                Padding = new Thickness(20, 7, 20, 7),
                IsDefault = true
            };
            cancelBtn.Click += (_, _) => dlg.Close();
            playBtn.Click += (_, _) =>
            {
                confirmed = true;
                dlg.Close();
            };
            btns.Children.Add(cancelBtn);
            btns.Children.Add(playBtn);
            sp.Children.Add(btns);
            outer.Child = sp;
            dlg.Content = outer;

            SetModalBackdrop(true);
            try { dlg.ShowDialog(); }
            finally { SetModalBackdrop(false); }

            if (!confirmed) return;
            if (chkAlways.IsChecked == true)
            {
                config.DefaultLaunchMode = chosenModded ? "Modded" : "Vanilla";
                ModInstallService.SaveConfig(config);
                UpdatePlayButtonTooltip();
            }
            LaunchGameWithLogArchive(chosenModded);
        }

        private bool isAutoRepairingBepInEx;

        private async void AutoRepairBepInExAndLaunch(bool restoreVanillaHoldOnExit)
        {
            isAutoRepairingBepInEx = true;
            try
            {
                SetStatus("BepInEx loader missing — repairing automatically…");
                var bepRec = mergedMods?.FirstOrDefault(r =>
                    string.Equals(r.ModId, "bepinex", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(r.Mod?.CoreType, "bepinex", StringComparison.OrdinalIgnoreCase));

                if (bepRec?.Mod?.Versions == null || bepRec.Mod.Versions.Count == 0)
                {
                    SetStatus("Could not find official BepInEx in Catalog to auto-repair. Sync repositories and try again.", warn: true);
                    if (restoreVanillaHoldOnExit)
                        ServerBrowserService.RestoreVanillaHeldPlugins(config.GameDir);
                    return;
                }

                string verKey = bepRec.Mod.Versions.Keys
                    .OrderByDescending(v => v, Comparer<string>.Create(ModInstallService.CompareVersions))
                    .First();
                var ver = bepRec.Mod.Versions[verKey];
                var prog = new Progress<(int Percent, string Label)>(p => SetStatus($"Repairing BepInEx: {p.Label}"));

                var res = await ModInstallService.InstallFromRegistryAsync(
                    bepRec.ModId, bepRec.Mod, verKey, ver, config.GameDir, prog,
                    installToActiveProfile: true,
                    verifySha256: true,
                    isOfficialSource: bepRec.IsOfficial,
                    skipSecurityScan: true);

                if (!res.Success)
                {
                    SetStatus($"BepInEx auto-repair failed: {res.Message}", warn: true);
                    if (restoreVanillaHoldOnExit)
                        ServerBrowserService.RestoreVanillaHeldPlugins(config.GameDir);
                    return;
                }

                UpdateEnvironmentBadges();
                RefreshInstalled();
                SetStatus("BepInEx repaired — launching game…");
                LaunchGameWithLogArchive(modded: true, restoreVanillaHoldOnExit: restoreVanillaHoldOnExit);
            }
            catch (Exception ex)
            {
                SetStatus($"BepInEx auto-repair error: {ex.Message}", warn: true);
                if (restoreVanillaHoldOnExit)
                    ServerBrowserService.RestoreVanillaHeldPlugins(config.GameDir);
            }
            finally
            {
                isAutoRepairingBepInEx = false;
            }
        }

        private void LaunchGameWithLogArchive(bool modded, bool restoreVanillaHoldOnExit = false)
        {
            string profileName = "Vanilla";
            if (modded)
            {
                try
                {
                    var p = ModInstallService.LoadProfiles();
                    profileName = string.IsNullOrWhiteSpace(p?.ActiveProfile) ? "Default" : p.ActiveProfile;
                }
                catch { profileName = "Default"; }
            }

            if (!restoreVanillaHoldOnExit)
                ServerBrowserService.RestoreVanillaHeldPlugins(config.GameDir);

            // Snapshot previous session's log BEFORE the game clears it on startup
            try
            {
                var (added, _) = GameLogArchiveService.CollectLogs(config.GameDir, profileName);
                if (added > 0 && TabLogsBtn?.IsChecked == true) RefreshLogsView();
            }
            catch { }

            var (ok, msg) = ModInstallService.LaunchGame(config.GameDir, modded);
            if (!ok && modded &&
                (msg.Contains("winhttp.dll", StringComparison.OrdinalIgnoreCase) ||
                 msg.Contains("BepInEx core files", StringComparison.OrdinalIgnoreCase)) &&
                !isAutoRepairingBepInEx)
            {
                AutoRepairBepInExAndLaunch(restoreVanillaHoldOnExit);
                return;
            }
            SetStatus(msg, warn: !ok);

            if (!ok && restoreVanillaHoldOnExit)
                ServerBrowserService.RestoreVanillaHeldPlugins(config.GameDir);

            if (ok)
            {
                string capturedGameDir = config.GameDir;
                string capturedProfile = profileName;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        // Wait for NuclearOption process to appear (up to 30s)
                        Process gameProc = null;
                        for (int i = 0; i < 15; i++)
                        {
                            await Task.Delay(2000);
                            gameProc = Process.GetProcessesByName("NuclearOption").FirstOrDefault();
                            if (gameProc != null) break;
                        }
                        if (gameProc != null)
                        {
                            while (!gameProc.HasExited)
                                await Task.Delay(4000);
                        }
                        else
                        {
                            await Task.Delay(5000);
                        }
                        GameLogArchiveService.CollectLogs(capturedGameDir, capturedProfile);
                        Dispatcher.Invoke(() =>
                        {
                            if (TabLogsBtn?.IsChecked == true) RefreshLogsView();
                        });
                    }
                    catch { }
                    finally
                    {
                        if (restoreVanillaHoldOnExit)
                            ServerBrowserService.RestoreVanillaHeldPlugins(capturedGameDir);
                    }
                });
            }
        }

        // ==================== LOGS TAB ====================
        private readonly ObservableCollection<ArchivedLogVm> logItems = new();
        private List<ArchivedLogEntry> allArchivedLogs = new();
        private ArchivedLogEntry selectedLogEntry;

        private sealed class ArchivedLogVm : INotifyPropertyChanged
        {
            public ArchivedLogEntry Entry { get; set; }
            public string DisplayTitle =>
                string.Equals(Entry.SourceType, "Unity", StringComparison.OrdinalIgnoreCase)
                    ? $"[Unity] {Entry.OriginalName}"
                    : $"[Profile: {Entry.ProfileName}] {Entry.OriginalName}";
            public string TimestampText => Entry.FileLastWriteUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
            public string StatsText =>
                string.Equals(Entry.SourceType, "Unity", StringComparison.OrdinalIgnoreCase)
                    ? $"{Entry.ErrorCount} errors · {Entry.SizeBytes / 1024.0:0.0} KB"
                    : $"{Entry.PluginCount} plugins · {Entry.ErrorCount} errors · {Entry.VersionMismatchCount} version mismatch(es)";

            public Brush StatsBrush => Entry.ErrorCount > 0 || Entry.VersionMismatchCount > 0
                ? (Brush)Application.Current.FindResource("AmberBadgeFg")
                : (Brush)Application.Current.FindResource("InstalledBadgeFg");

            private bool isSelected;
            public bool IsSelected
            {
                get => isSelected;
                set
                {
                    if (isSelected == value) return;
                    isSelected = value;
                    Notify(nameof(IsSelected));
                    Notify(nameof(CardBg));
                    Notify(nameof(CardBorder));
                }
            }

            public Brush CardBg => isSelected
                ? (Brush)Application.Current.FindResource("AccentSoftBg")
                : (Brush)Application.Current.FindResource("SurfaceSubtle");
            public Brush CardBorder => isSelected
                ? (Brush)Application.Current.FindResource("AccentOrange")
                : (Brush)Application.Current.FindResource("BorderHairline");

            public void NotifyThemeChanged()
            {
                Notify(nameof(StatsBrush));
                Notify(nameof(CardBg));
                Notify(nameof(CardBorder));
            }

            public event PropertyChangedEventHandler PropertyChanged;
            private void Notify(string p) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
        }

        private void RefreshLogsView()
        {
            allArchivedLogs = GameLogArchiveService.LoadIndex();
            ApplyLogsFilter();
        }

        private void ApplyLogsFilter()
        {
            if (LogsList == null) return;
            string q = (LogSearchBox?.Text ?? "").Trim();
            string mode = LogFilterBox?.SelectedItem as string ?? "All Logs";

            IEnumerable<ArchivedLogEntry> filtered = allArchivedLogs;
            if (mode == "BepInEx")
                filtered = filtered.Where(e => string.Equals(e.SourceType, "BepInEx", StringComparison.OrdinalIgnoreCase));
            else if (mode == "Unity Player")
                filtered = filtered.Where(e => string.Equals(e.SourceType, "Unity", StringComparison.OrdinalIgnoreCase));
            else if (mode == "Errors Only")
                filtered = filtered.Where(e => e.ErrorCount > 0 || e.VersionMismatchCount > 0);

            if (!string.IsNullOrEmpty(q))
            {
                filtered = filtered.Where(e =>
                    (e.ProfileName?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (e.OriginalName?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (e.Plugins?.Any(p => p.Contains(q, StringComparison.OrdinalIgnoreCase)) ?? false) ||
                    (e.MismatchSummary?.Any(m => m.Contains(q, StringComparison.OrdinalIgnoreCase)) ?? false));
            }

            var list = filtered.ToList();
            string keepId = selectedLogEntry?.Id;

            logItems.Clear();
            foreach (var entry in list)
                logItems.Add(new ArchivedLogVm { Entry = entry, IsSelected = entry.Id == keepId });

            LogsEmpty.Visibility = logItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (logItems.Count == 0)
            {
                SelectLogEntry(null);
            }
            else if (keepId == null || logItems.All(x => x.Entry.Id != keepId))
            {
                logItems[0].IsSelected = true;
                SelectLogEntry(logItems[0].Entry);
            }
            else
            {
                var found = logItems.FirstOrDefault(x => x.Entry.Id == keepId);
                if (found != null) SelectLogEntry(found.Entry);
            }
        }

        private void SelectLogEntry(ArchivedLogEntry entry)
        {
            selectedLogEntry = entry;
            bool has = entry != null;
            LogCopyBtn.IsEnabled = has;
            LogDeleteBtn.IsEnabled = has;
            LogRevealBtn.IsEnabled = has;

            if (!has)
            {
                LogHeaderTitle.Text = "Select a log snapshot";
                LogHeaderMeta.Text = "Archived logs are preserved before the game clears them on launch.";
                LogSummaryPlugins.Text = "Loaded Plugins (0): —";
                LogSummaryErrors.Text = "Errors (0): —";
                LogSummaryMismatches.Text = "Version Mismatches (0): —";
                LogContentBox.Text = "";
                return;
            }

            string title = string.Equals(entry.SourceType, "Unity", StringComparison.OrdinalIgnoreCase)
                ? $"[Unity] {entry.OriginalName}"
                : $"[Profile: {entry.ProfileName}] {entry.OriginalName}";
            LogHeaderTitle.Text = title;
            LogHeaderMeta.Text = $"{entry.FileLastWriteUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss} · {entry.SizeBytes:N0} bytes";

            string pluginsStr = entry.PluginCount == 0
                ? "None detected"
                : string.Join(", ", entry.Plugins.Take(12)) + (entry.PluginCount > 12 ? $" (+{entry.PluginCount - 12} more)" : "");
            LogSummaryPlugins.Text = $"Loaded Plugins ({entry.PluginCount}): {pluginsStr}";
            LogSummaryErrors.Text = $"Errors ({entry.ErrorCount}): {(entry.ErrorCount == 0 ? "None" : "Detected — inspect log below")}";
            string mismatchStr = entry.VersionMismatchCount == 0
                ? "None"
                : string.Join(" | ", entry.MismatchSummary.Take(3));
            LogSummaryMismatches.Text = $"Version Mismatches ({entry.VersionMismatchCount}): {mismatchStr}";

            LogContentBox.Text = GameLogArchiveService.ReadLogContent(entry);
            LogContentBox.ScrollToHome();
        }

        private void LogFilter_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;
            ApplyLogsFilter();
        }

        private void LogItem_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is ArchivedLogVm vm)
            {
                foreach (var item in logItems) item.IsSelected = item == vm;
                SelectLogEntry(vm.Entry);
            }
        }

        private async void CollectLogs_Click(object sender, RoutedEventArgs e)
        {
            string prof = "Default";
            try
            {
                var p = ModInstallService.LoadProfiles();
                prof = string.IsNullOrWhiteSpace(p?.ActiveProfile) ? "Default" : p.ActiveProfile;
            }
            catch { }

            var (added, _) = await Task.Run(() => GameLogArchiveService.CollectLogs(config.GameDir, prof));
            RefreshLogsView();
            SetStatus(added > 0 ? $"Archived {added} new log file(s)." : "Logs are already up to date.");
        }

        private void OpenLogArchive_Click(object sender, RoutedEventArgs e) => GameLogArchiveService.OpenArchiveFolder();

        private void CopySelectedLog_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(LogContentBox.Text)) return;
            try
            {
                Clipboard.SetText(LogContentBox.Text);
                SetStatus("Copied log contents to clipboard.");
            }
            catch { }
        }

        private void OpenSelectedLogFile_Click(object sender, RoutedEventArgs e)
        {
            if (selectedLogEntry != null) GameLogArchiveService.OpenLogFile(selectedLogEntry);
        }

        private void DeleteSelectedLog_Click(object sender, RoutedEventArgs e)
        {
            if (selectedLogEntry == null) return;
            if (GameLogArchiveService.DeleteEntry(selectedLogEntry.Id))
            {
                selectedLogEntry = null;
                RefreshLogsView();
                SetStatus("Deleted archived log.");
            }
        }

        private void RevealSelectedLogInFolder_Click(object sender, RoutedEventArgs e)
        {
            if (selectedLogEntry != null) GameLogArchiveService.RevealInFolder(selectedLogEntry);
        }

        private void OpenGameLogsFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string dir = string.IsNullOrWhiteSpace(config.GameDir) ? "" : Path.Combine(config.GameDir, "BepInEx");
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
                else
                    SetStatus("Game BepInEx folder not found.", warn: true);
            }
            catch { }
        }

        public sealed class ServerRowVm
        {
            public DiscoveredServer Server { get; init; }
            public string Name { get; init; } = "";
            public string KindLabel { get; init; } = "Dedicated";
            public string ModeLabel { get; init; } = "";
            public Visibility ModeVisibility { get; init; } = Visibility.Collapsed;
            public string RegionLabel { get; init; } = "";
            public Visibility RegionVisibility { get; init; } = Visibility.Collapsed;
            public string FriendsLabel { get; init; } = "";
            public Visibility FriendsVisibility { get; init; } = Visibility.Collapsed;
            public string SubtitleText { get; init; } = "";
            public string DescriptionText { get; init; } = "";
            public Visibility DescriptionVisibility { get; init; } = Visibility.Collapsed;
            public string PlayersText { get; init; } = "0 / 0";
            public string PingText { get; init; } = "";
            public Visibility PingVisibility { get; init; } = Visibility.Collapsed;
            public Brush PingBrush { get; init; } = Brushes.Gray;
            public Visibility PasswordVisibility { get; init; } = Visibility.Collapsed;
            public Visibility VanillaVisibility { get; init; } = Visibility.Visible;
            public Visibility ModdedVisibility { get; init; } = Visibility.Collapsed;
            public string ModsButtonText { get; init; } = "Modded";
            public string PlayButtonText { get; init; } = "▶  Play";
            public string PlayButtonToolTip { get; init; } = "Launch game";
            public Brush IconBrush { get; init; } = Brushes.Gray;
        }

        private string srvFilterType = "All";
        private string srvFilterFill = "Any Players";
        private string srvFilterMap = "All Maps";
        private string srvFilterMode = "All Modes";
        private string srvFilterRegion = "All Regions";
        private string srvFilterPing = "Any Ping";
        private string srvFilterPassword = "Any";
        private bool serverListInitialized;

        private void EnsureServerFiltersInitialized()
        {
            if (serverListInitialized) return;
            serverListInitialized = true;
            ServersList.ItemsSource = serverItems;
            SmoothScrollHelper.Attach(ServersScroll);
            UpdateServerFiltersButtonVisual();
        }

        private void UpdateServerFiltersButtonVisual()
        {
            if (ServerFiltersBtn == null) return;
            int activeCount = 0;
            if (srvFilterType != "All") activeCount++;
            if (srvFilterFill != "Any Players") activeCount++;
            if (srvFilterMap != "All Maps") activeCount++;
            if (srvFilterMode != "All Modes") activeCount++;
            if (srvFilterRegion != "All Regions") activeCount++;
            if (srvFilterPing != "Any Ping") activeCount++;
            if (srvFilterPassword != "Any") activeCount++;

            ServerFiltersBtn.Content = activeCount > 0 ? $"Filters ({activeCount}) ▾" : "Filters ▾";
            if (activeCount > 0)
            {
                ServerFiltersBtn.BorderBrush = (Brush)FindResource("AccentOrange");
                ServerFiltersBtn.Background = new SolidColorBrush(Color.FromArgb(0x26, 0xE8, 0x63, 0x1A));
                ServerFiltersBtn.Foreground = (Brush)FindResource("AccentOrangeHover");
            }
            else
            {
                ServerFiltersBtn.BorderBrush = (Brush)FindResource("BorderHi");
                ServerFiltersBtn.Background = (Brush)FindResource("ControlBg");
                ServerFiltersBtn.Foreground = (Brush)FindResource("TextPrimary");
            }
        }

        private void ServerFilters_Click(object sender, RoutedEventArgs e)
        {
            var cm = new ContextMenu
            {
                PlacementTarget = ServerFiltersBtn,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                Background = (Brush)FindResource("SurfaceCard"),
                BorderBrush = (Brush)FindResource("BorderHi"),
                BorderThickness = new Thickness(1)
            };

            void AddCategory(string label, string current, string defaultVal, IEnumerable<string> options, Action<string> onPick)
            {
                bool isActive = !string.Equals(current, defaultVal, StringComparison.OrdinalIgnoreCase);
                var parent = new MenuItem
                {
                    Header = isActive ? $"{label}:  {current}" : label,
                    Foreground = isActive ? (Brush)FindResource("AccentOrangeHover") : (Brush)FindResource("TextPrimary"),
                    FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal
                };
                foreach (var opt in options)
                {
                    bool selected = string.Equals(opt, current, StringComparison.OrdinalIgnoreCase);
                    string captured = opt;
                    var child = new MenuItem
                    {
                        Header = selected ? $"✓  {opt}" : $"     {opt}",
                        Foreground = selected ? (Brush)FindResource("AccentOrangeHover") : (Brush)FindResource("TextPrimary"),
                        FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal
                    };
                    child.Click += (_, _) =>
                    {
                        onPick(captured);
                        UpdateServerFiltersButtonVisual();
                        ApplyServerFilter();
                    };
                    parent.Items.Add(child);
                }
                cm.Items.Add(parent);
            }

            AddCategory("Type", srvFilterType, "All", new[] { "All", "Modded", "Vanilla" }, v => srvFilterType = v);
            AddCategory("Players", srvFilterFill, "Any Players", new[] { "Any Players", "Has Players", "Not Full", "Empty" }, v => srvFilterFill = v);

            var maps = new List<string> { "All Maps" };
            maps.AddRange(allDiscoveredServers
                .Select(s => (s.MapName ?? "").Trim())
                .Where(m => !string.IsNullOrEmpty(m))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(m => m, StringComparer.OrdinalIgnoreCase));
            AddCategory("Map", srvFilterMap, "All Maps", maps, v => srvFilterMap = v);

            AddCategory("Mode", srvFilterMode, "All Modes", new[] { "All Modes", "PvP", "PvE" }, v => srvFilterMode = v);
            AddCategory("Region", srvFilterRegion, "All Regions", new[] { "All Regions", "EU", "US / NA", "ASIA", "RU", "OCE" }, v => srvFilterRegion = v);
            AddCategory("Ping", srvFilterPing, "Any Ping", new[] { "Any Ping", "< 80 ms", "< 150 ms", "< 250 ms" }, v => srvFilterPing = v);
            AddCategory("Password", srvFilterPassword, "Any", new[] { "Any", "No Password", "Locked Only" }, v => srvFilterPassword = v);

            bool anyActive = srvFilterType != "All" || srvFilterFill != "Any Players" || srvFilterMap != "All Maps" ||
                             srvFilterMode != "All Modes" || srvFilterRegion != "All Regions" ||
                             srvFilterPing != "Any Ping" || srvFilterPassword != "Any";
            if (anyActive)
            {
                cm.Items.Add(new Separator { Margin = new Thickness(6, 4, 6, 4) });
                var resetItem = new MenuItem
                {
                    Header = "Reset All Filters",
                    Foreground = (Brush)FindResource("AccentOrangeHover"),
                    FontWeight = FontWeights.SemiBold
                };
                resetItem.Click += (_, _) =>
                {
                    srvFilterType = "All";
                    srvFilterFill = "Any Players";
                    srvFilterMap = "All Maps";
                    srvFilterMode = "All Modes";
                    srvFilterRegion = "All Regions";
                    srvFilterPing = "Any Ping";
                    srvFilterPassword = "Any";
                    UpdateServerFiltersButtonVisual();
                    ApplyServerFilter();
                };
                cm.Items.Add(resetItem);
            }

            cm.IsOpen = true;
        }

        private void ServerFriends_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SteamFriendsDialog(allSteamFriends, allDiscoveredServers, async srv =>
            {
                await PlayServerAsync(srv);
            })
            {
                Owner = this
            };
            SetModalBackdrop(true);
            try { dlg.ShowDialog(); }
            finally { SetModalBackdrop(false); }
        }

        private void SetSteamOfflineUi(bool offline)
        {
            if (SteamOfflinePanel != null)
                SteamOfflinePanel.Visibility = offline ? Visibility.Visible : Visibility.Collapsed;
            if (ServerControlsBar != null)
                ServerControlsBar.Visibility = offline ? Visibility.Collapsed : Visibility.Visible;
            if (ServersScroll != null)
                ServersScroll.Visibility = offline ? Visibility.Collapsed : Visibility.Visible;
            if (offline && ServersLoadingPanel != null)
                ServersLoadingPanel.Visibility = Visibility.Collapsed;
        }

        private async void LaunchSteam_Click(object sender, RoutedEventArgs e)
        {
            var (ok, msg) = ServerBrowserService.LaunchSteam();
            SetStatus(msg, warn: !ok);
            if (!ok) return;
            if (ServersStatusText != null)
                ServersStatusText.Text = "Launching Steam... waiting to reconnect";
            await Task.Delay(4500);
            if (!isLoadingServers)
                await RefreshServersAsync();
        }

        private void RefreshServers_Click(object sender, RoutedEventArgs e)
        {
            _ = RefreshServersAsync();
        }

        private async Task RefreshServersAsync()
        {
            if (isLoadingServers) return;
            isLoadingServers = true;
            EnsureServerFiltersInitialized();
            SetSteamOfflineUi(false);
            if (RefreshServersBtn != null) RefreshServersBtn.IsEnabled = false;
            if (ServersStatusText != null) ServersStatusText.Text = "";
            if (ServersEmptyText != null) ServersEmptyText.Visibility = Visibility.Collapsed;
            if (ServersLoadingPanel != null) ServersLoadingPanel.Visibility = Visibility.Visible;
            if (ServersScroll != null && allDiscoveredServers.Count == 0) ServersScroll.Visibility = Visibility.Collapsed;

            try
            {
                var res = await ServerBrowserService.QueryServersAsync(config.GameDir);
                allDiscoveredServers = res.Servers ?? new List<DiscoveredServer>();
                allSteamFriends = res.Friends ?? new List<SteamFriendInfo>();

                if (ServerFriendsBtn != null)
                {
                    int playingNO = allSteamFriends.Count(f => f.IsPlayingNuclearOption);
                    ServerFriendsBtn.Content = playingNO > 0 ? $"Friends ({playingNO} in NO)" : "Friends";
                    if (playingNO > 0)
                    {
                        ServerFriendsBtn.BorderBrush = (Brush)FindResource("AccentGreen");
                        ServerFriendsBtn.Foreground = (Brush)FindResource("AccentGreen");
                        ServerFriendsBtn.Background = new SolidColorBrush(Color.FromArgb(0x20, 0x22, 0xC5, 0x5E));
                    }
                    else
                    {
                        ServerFriendsBtn.BorderBrush = (Brush)FindResource("BorderHi");
                        ServerFriendsBtn.Foreground = (Brush)FindResource("TextPrimary");
                        ServerFriendsBtn.Background = (Brush)FindResource("ControlBg");
                    }
                }

                if (ServersLoadingPanel != null) ServersLoadingPanel.Visibility = Visibility.Collapsed;

                bool isSteamOffline = !string.IsNullOrWhiteSpace(res.Error) &&
                    allDiscoveredServers.Count == 0 &&
                    res.Error.Contains("Steam", StringComparison.OrdinalIgnoreCase);

                if (isSteamOffline)
                {
                    serverItems.Clear();
                    SetSteamOfflineUi(true);
                    if (ServersStatusText != null) ServersStatusText.Text = "Steam is not running";
                    return;
                }

                SetSteamOfflineUi(false);
                if (ServersScroll != null) ServersScroll.Visibility = Visibility.Visible;

                if (!string.IsNullOrWhiteSpace(res.Error) && allDiscoveredServers.Count == 0)
                {
                    if (ServersStatusText != null) ServersStatusText.Text = res.Error;
                    if (ServersEmptyText != null)
                    {
                        ServersEmptyText.Text = res.Error;
                        ServersEmptyText.Visibility = Visibility.Visible;
                    }
                    serverItems.Clear();
                    return;
                }

                ApplyServerFilter();
                int totalPlayers = allDiscoveredServers.Sum(s => s.Players);
                if (ServersStatusText != null)
                    ServersStatusText.Text = $"{allDiscoveredServers.Count} servers & lobbies • {totalPlayers} players online";
            }
            catch (Exception ex)
            {
                if (ServersLoadingPanel != null) ServersLoadingPanel.Visibility = Visibility.Collapsed;
                if (ServersScroll != null) ServersScroll.Visibility = Visibility.Visible;
                if (ServersStatusText != null) ServersStatusText.Text = $"Scan failed: {ex.Message}";
            }
            finally
            {
                isLoadingServers = false;
                if (RefreshServersBtn != null) RefreshServersBtn.IsEnabled = true;
            }
        }

        private void ServerSearch_Changed(object sender, TextChangedEventArgs e)
        {
            if (ServerSearchPlaceholder != null)
                ServerSearchPlaceholder.Visibility = string.IsNullOrEmpty(ServerSearchBox?.Text) ? Visibility.Visible : Visibility.Collapsed;
            if (IsLoaded) ApplyServerFilter();
        }

        private List<SteamFriendInfo> GetFriendsOnServer(DiscoveredServer srv)
        {
            if (srv == null || allSteamFriends.Count == 0) return new List<SteamFriendInfo>();
            return allSteamFriends
                .Where(f => f.IsPlayingNuclearOption &&
                    ((srv.IsLobby && f.LobbyId != 0 && f.LobbyId == srv.LobbyId) ||
                     (!srv.IsLobby && !string.IsNullOrWhiteSpace(f.ServerIp) && f.ServerIp == srv.Ip &&
                      (f.ServerPort == 0 || f.ServerPort == srv.GamePort))))
                .ToList();
        }

        private void ApplyServerFilter()
        {
            string q = (ServerSearchBox?.Text ?? "").Trim();
            UpdateServerFiltersButtonVisual();

            IEnumerable<DiscoveredServer> filtered = allDiscoveredServers;
            if (srvFilterType == "Modded")
                filtered = filtered.Where(s => s.IsModded);
            else if (srvFilterType == "Vanilla")
                filtered = filtered.Where(s => !s.IsModded);

            if (srvFilterPassword == "No Password")
                filtered = filtered.Where(s => !s.HasPassword);
            else if (srvFilterPassword == "Locked Only")
                filtered = filtered.Where(s => s.HasPassword);

            if (srvFilterFill == "Has Players")
                filtered = filtered.Where(s => s.Players > 0);
            else if (srvFilterFill == "Not Full")
                filtered = filtered.Where(s => s.MaxPlayers == 0 || s.Players < s.MaxPlayers);
            else if (srvFilterFill == "Empty")
                filtered = filtered.Where(s => s.Players == 0);

            if (srvFilterMap != "All Maps")
                filtered = filtered.Where(s => string.Equals((s.MapName ?? "").Trim(), srvFilterMap, StringComparison.OrdinalIgnoreCase));

            if (srvFilterMode != "All Modes")
                filtered = filtered.Where(s => string.Equals(s.Mode ?? "", srvFilterMode, StringComparison.OrdinalIgnoreCase));

            if (srvFilterRegion != "All Regions")
                filtered = filtered.Where(s => string.Equals(s.Region ?? "", srvFilterRegion, StringComparison.OrdinalIgnoreCase));

            if (srvFilterPing != "Any Ping")
            {
                int maxPing = srvFilterPing == "< 80 ms" ? 80 : srvFilterPing == "< 150 ms" ? 150 : 250;
                filtered = filtered.Where(s => s.PingMs > 0 && s.PingMs <= maxPing);
            }

            if (!string.IsNullOrEmpty(q))
            {
                filtered = filtered.Where(s =>
                    (s.CleanName?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (s.MapName?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (s.MissionName?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (s.Description?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false));
            }

            // Sort servers with active Steam friends to the top
            var ordered = filtered
                .OrderByDescending(s => GetFriendsOnServer(s).Count)
                .ThenByDescending(s => s.Players)
                .ThenBy(s => s.IsLobby)
                .ThenBy(s => s.PingMs == 0 ? 9999 : s.PingMs)
                .ToList();

            Brush orangeBrush = (Brush)FindResource("AccentOrangeHover");
            Brush greenBrush = (Brush)FindResource("AccentGreen");
            Brush amberBrush = (Brush)FindResource("AccentAmber");
            Brush mutedBrush = (Brush)FindResource("TextMuted");

            serverItems.Clear();
            foreach (var srv in ordered)
            {
                int declaredCount = ServerBrowserService.GetDeclaredModCount(srv);
                string modsLabel = declaredCount > 0
                    ? $"{declaredCount} {(declaredCount == 1 ? "mod" : "mods")}"
                    : !string.IsNullOrWhiteSpace(srv.ModlistUrl) ? "Mod list" : "Modded";

                var srvFriends = GetFriendsOnServer(srv);
                string friendsLabel = srvFriends.Count == 0
                    ? ""
                    : srvFriends.Count == 1
                        ? $"● {srvFriends[0].Name}"
                        : $"● {srvFriends[0].Name} +{srvFriends.Count - 1}";

                var subParts = new List<string>();
                if (!string.IsNullOrWhiteSpace(srv.MapName)) subParts.Add(srv.MapName);
                if (!string.IsNullOrWhiteSpace(srv.MissionName)) subParts.Add(srv.MissionName);
                if (!srv.IsLobby && !string.IsNullOrWhiteSpace(srv.Ip)) subParts.Add($"{srv.Ip}:{srv.GamePort}");
                string sub = subParts.Count > 0 ? string.Join(" • ", subParts) : (srv.IsLobby ? "Steam P2P Lobby" : "Dedicated Server");

                Brush pingBrush = srv.PingMs <= 0 ? mutedBrush : srv.PingMs < 80 ? greenBrush : srv.PingMs < 150 ? amberBrush : (Brush)FindResource("DangerRed");

                serverItems.Add(new ServerRowVm
                {
                    Server = srv,
                    Name = string.IsNullOrWhiteSpace(srv.CleanName) ? (srv.IsLobby ? "Unnamed Lobby" : "Unnamed Server") : srv.CleanName,
                    KindLabel = srv.IsLobby ? "Lobby" : "Dedicated",
                    ModeLabel = srv.Mode ?? "",
                    ModeVisibility = string.IsNullOrWhiteSpace(srv.Mode) ? Visibility.Collapsed : Visibility.Visible,
                    RegionLabel = srv.Region ?? "",
                    RegionVisibility = string.IsNullOrWhiteSpace(srv.Region) ? Visibility.Collapsed : Visibility.Visible,
                    FriendsLabel = friendsLabel,
                    FriendsVisibility = srvFriends.Count > 0 ? Visibility.Visible : Visibility.Collapsed,
                    SubtitleText = sub,
                    DescriptionText = srv.Description ?? "",
                    DescriptionVisibility = string.IsNullOrWhiteSpace(srv.Description) ? Visibility.Collapsed : Visibility.Visible,
                    PlayersText = $"{srv.Players} / {srv.MaxPlayers}",
                    PingText = srv.PingMs > 0 ? $"{srv.PingMs} ms" : "",
                    PingVisibility = srv.PingMs > 0 ? Visibility.Visible : Visibility.Collapsed,
                    PingBrush = pingBrush,
                    PasswordVisibility = srv.HasPassword ? Visibility.Visible : Visibility.Collapsed,
                    VanillaVisibility = srv.IsModded ? Visibility.Collapsed : Visibility.Visible,
                    ModdedVisibility = srv.IsModded ? Visibility.Visible : Visibility.Collapsed,
                    ModsButtonText = modsLabel,
                    PlayButtonText = srv.HasPassword ? "🔒 Password" : "▶  Play",
                    PlayButtonToolTip = srv.HasPassword ? "Password required to join this server" : "Launch game",
                    IconBrush = srv.IsModded ? orangeBrush : greenBrush
                });
            }

            if (ServersEmptyText != null)
            {
                ServersEmptyText.Text = allDiscoveredServers.Count == 0
                    ? "No servers found."
                    : "No servers match your filters.";
                ServersEmptyText.Visibility = serverItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private async void ServerCard_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.Tag is not ServerRowVm vm || vm.Server == null) return;
            bool chosePlay = await OpenServerDetailDialogAsync(vm.Server, initialTab: 0);
            if (chosePlay)
                await LaunchIntoServerAsync(vm.Server);
        }

        private async void ServerMods_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is not Button btn || btn.Tag is not ServerRowVm vm || vm.Server == null) return;
            bool chosePlay = await OpenServerDetailDialogAsync(vm.Server, initialTab: 1);
            if (chosePlay)
                await LaunchIntoServerAsync(vm.Server);
        }

        private async Task<bool> OpenServerDetailDialogAsync(DiscoveredServer srv, int initialTab = 0)
        {
            SetStatus($"Loading details for {srv.CleanName}...");
            var installed = ModInstallService.LoadInstalled();
            var entries = await ServerBrowserService.ResolveServerModsAsync(srv, mergedMods, installed, config.GameDir);

            var dlg = new ServerDetailDialog(srv, entries, allSteamFriends, config.GameDir, config, () =>
            {
                UpdateEnvironmentBadges();
                RefreshInstalled();
                SyncCatalogInstallStates();
                RefreshCatalogUpdateButton();
            }, initialTab)
            {
                Owner = this
            };

            SetModalBackdrop(true);
            try { dlg.ShowDialog(); }
            finally { SetModalBackdrop(false); }

            return dlg.UserChosePlay;
        }

        private async void ServerPlay_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is not Button btn || btn.Tag is not ServerRowVm vm || vm.Server == null) return;
            await PlayServerAsync(vm.Server);
        }

        private async Task PlayServerAsync(DiscoveredServer srv)
        {
            if (!srv.IsModded)
            {
                await LaunchIntoServerAsync(srv);
                return;
            }

            var installed = ModInstallService.LoadInstalled();
            var entries = await ServerBrowserService.ResolveServerModsAsync(srv, mergedMods, installed, config.GameDir);
            bool hasMissingInstallable = entries.Any(x => x.CatalogRecord != null &&
                (x.Status == ServerModStatus.Missing || x.Status == ServerModStatus.VersionMismatch));

            if (hasMissingInstallable)
            {
                bool chosePlay = await OpenServerDetailDialogAsync(srv, initialTab: 1);
                if (!chosePlay) return;
            }

            await LaunchIntoServerAsync(srv);
        }

        private async Task LaunchIntoServerAsync(DiscoveredServer srv)
        {
            if (Process.GetProcessesByName("NuclearOption").Length > 0)
            {
                SetStatus("Nuclear Option is already running. Close the game first to direct-connect.", warn: true);
                return;
            }

            if (ServerBrowserService.HasBepInExInstalled(config.GameDir))
            {
                if (!ServerBrowserService.IsNosmrInstalled(config.GameDir))
                {
                    SetStatus("Installing direct-connect helper...");
                    await ServerBrowserService.EnsureNosmrInstalledAsync(config.GameDir);
                }

                ServerBrowserService.WriteNosmrConnectFile(config.GameDir, srv);

                if (srv.IsModded)
                {
                    ServerBrowserService.RestoreVanillaHeldPlugins(config.GameDir);
                    LaunchGameWithLogArchive(modded: true);
                    SetStatus($"Launching & connecting to {srv.CleanName}...");
                    return;
                }

                // Vanilla server with BepInEx + NOSMR: temporarily hold non-NOSMR DLLs so game stays Vanilla & auto-connects
                ServerBrowserService.RestoreVanillaHeldPlugins(config.GameDir);
                ServerBrowserService.HoldNonNosmrPluginsForVanilla(config.GameDir);
                LaunchGameWithLogArchive(modded: true, restoreVanillaHoldOnExit: true);
                SetStatus($"Launching Vanilla & connecting to {srv.CleanName}...");
                return;
            }

            // Fallback when BepInEx is not installed at all
            if (srv.IsLobby && srv.LobbyId > 0)
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = $"steam://joinlobby/2168680/{srv.LobbyId}",
                        UseShellExecute = true
                    });
                    SetStatus($"Joining {srv.CleanName}...");
                    return;
                }
                catch { }
            }

            if (!string.IsNullOrWhiteSpace(srv.Ip))
            {
                try { Clipboard.SetText($"{srv.Ip}:{srv.GamePort}"); } catch { }
            }

            LaunchGameWithLogArchive(modded: false);
        }

        private void SetStatus(string text, bool warn = false)
        {
            StatusText.Text = text;
            StatusDot.Fill = (Brush)FindResource(warn ? "AccentAmber" : "AccentGreen");
            if (statusResetTimer == null)
            {
                statusResetTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
                statusResetTimer.Tick += (_, _) =>
                {
                    statusResetTimer.Stop();
                    int enabled = config.Repositories.Count(r => r.IsEnabled);
                    int online = ModInstallService.LastRepoStatuses.Values.Count(s => s.IsOnline);
                    StatusText.Text = mergedMods.Count > 0
                        ? $"{mergedMods.Count} mods · {online}/{enabled} sources online"
                        : "Ready";
                    StatusDot.Fill = (Brush)FindResource(enabled > 0 && online == enabled ? "AccentGreen" : "AccentAmber");
                };
            }
            statusResetTimer.Stop();
            statusResetTimer.Start();
        }
    }
}
