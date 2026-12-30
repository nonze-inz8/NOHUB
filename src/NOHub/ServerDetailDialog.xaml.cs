using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NOHub.Models;
using NOHub.Services;

namespace NOHub
{
    public partial class ServerDetailDialog : Window
    {
        private sealed class ModRowState
        {
            public ServerModEntry Entry { get; init; }
            public Button ActionBtn { get; init; }
            public bool IsBusy { get; set; }
        }

        private readonly DiscoveredServer server;
        private readonly List<ServerModEntry> entries;
        private readonly List<SteamFriendInfo> friends;
        private readonly string gameDir;
        private readonly HubConfig config;
        private readonly Action onStateChanged;
        private readonly List<ModRowState> modRows = new();
        private bool isInstallingAll;

        public bool UserChosePlay { get; private set; }

        public ServerDetailDialog(
            DiscoveredServer server,
            List<ServerModEntry> entries,
            List<SteamFriendInfo> friends,
            string gameDir,
            HubConfig config,
            Action onStateChanged,
            int initialTab = 0)
        {
            InitializeComponent();
            this.server = server;
            this.entries = entries ?? new List<ServerModEntry>();
            this.friends = friends ?? new List<SteamFriendInfo>();
            this.gameDir = gameDir;
            this.config = config;
            this.onStateChanged = onStateChanged;

            HeaderIcon.Fill = (Brush)FindResource(server.IsModded ? "AccentOrangeHover" : "AccentGreen");
            TitleText.Text = string.IsNullOrWhiteSpace(server.CleanName)
                ? (server.IsLobby ? "Unnamed Lobby" : "Unnamed Server")
                : server.CleanName;

            AddBadge(server.IsLobby ? "Lobby" : "Dedicated", null, null);
            if (!string.IsNullOrWhiteSpace(server.Mode))
                AddBadge(server.Mode, Color.FromArgb(0x22, 0x3B, 0x82, 0xF6), Color.FromRgb(0x93, 0xC5, 0xFD));
            if (!string.IsNullOrWhiteSpace(server.Region))
                AddBadge(server.Region, null, null);
            if (server.HasPassword)
                AddBadge("LOCKED", Color.FromArgb(0x28, 0xE5, 0xA8, 0x3B), Color.FromRgb(0xFB, 0xBF, 0x24));
            if (!server.IsModded)
                AddBadge("Vanilla", Color.FromArgb(0x22, 0x22, 0xC5, 0x5E), Color.FromRgb(0x4A, 0xDE, 0x80));
            else
                AddBadge(this.entries.Count > 0 ? $"{this.entries.Count} Mods" : "Modded",
                    Color.FromArgb(0x26, 0xE8, 0x63, 0x1A), Color.FromRgb(0xFB, 0x92, 0x3C));

            var subParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(server.MapName)) subParts.Add(server.MapName);
            if (!string.IsNullOrWhiteSpace(server.MissionName)) subParts.Add(server.MissionName);
            if (server.PingMs > 0) subParts.Add($"{server.PingMs} ms");
            SubtitleText.Text = subParts.Count > 0 ? string.Join(" • ", subParts) : (server.IsLobby ? "Steam P2P Lobby" : "Dedicated Server");

            DescriptionText.Text = string.IsNullOrWhiteSpace(server.Description)
                ? "No mission description provided by this server."
                : server.Description;

            BuildOverviewInfo();
            BuildModsPane();

            bool showModsTab = server.IsModded || this.entries.Count > 0;
            TabsBar.Visibility = showModsTab ? Visibility.Visible : Visibility.Collapsed;
            TabModsBtn.Visibility = showModsTab ? Visibility.Visible : Visibility.Collapsed;
            TabModsBtn.Content = this.entries.Count > 0 ? $"Mods ({this.entries.Count})" : "Mods";

            PlayBtn.Content = server.HasPassword ? "🔒  Play (Password)" : "▶  Play Server";

            if (initialTab == 1 && showModsTab) TabModsBtn.IsChecked = true;
            else TabOverviewBtn.IsChecked = true;

            Loaded += (_, _) =>
            {
                SmoothScrollHelper.Attach(OverviewPane);
                SmoothScrollHelper.Attach(ModsScroll);
            };
        }

        private void AddBadge(string text, Color? bg, Color? fg)
        {
            BadgesPanel.Children.Add(new Border
            {
                Background = bg.HasValue ? new SolidColorBrush(bg.Value) : (Brush)FindResource("ControlBg"),
                BorderBrush = fg.HasValue ? new SolidColorBrush(Color.FromArgb(0x66, fg.Value.R, fg.Value.G, fg.Value.B)) : (Brush)FindResource("BorderHi"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 0, 6, 4),
                Child = new TextBlock
                {
                    Text = text,
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = fg.HasValue ? new SolidColorBrush(fg.Value) : (Brush)FindResource("TextSecondary")
                }
            });
        }

        private void BuildOverviewInfo()
        {
            void AddInfo(string label, string value, bool copyable = false)
            {
                var card = new Border
                {
                    Background = (Brush)FindResource("SurfaceSubtle"),
                    BorderBrush = (Brush)FindResource("BorderHairline"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(12, 9, 12, 9),
                    Margin = new Thickness(0, 0, 8, 8)
                };
                var dock = new DockPanel();
                if (copyable && !string.IsNullOrWhiteSpace(value) && value != "—")
                {
                    var copyBtn = new Button
                    {
                        Content = "Copy",
                        Style = (Style)FindResource("SecondaryBtn"),
                        Height = 24,
                        Padding = new Thickness(9, 0, 9, 0),
                        FontSize = 10.5,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    copyBtn.Click += (_, _) =>
                    {
                        try
                        {
                            Clipboard.SetText(value);
                            FooterStatusText.Text = $"Copied {value}";
                        }
                        catch { }
                    };
                    DockPanel.SetDock(copyBtn, Dock.Right);
                    dock.Children.Add(copyBtn);
                }
                var sp = new StackPanel();
                sp.Children.Add(new TextBlock { Text = label, FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("TextMuted") });
                sp.Children.Add(new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(value) ? "—" : value,
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("TextPrimary"),
                    Margin = new Thickness(0, 2, 0, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                dock.Children.Add(sp);
                card.Child = dock;
                InfoGrid.Children.Add(card);
            }

            AddInfo("MAP", server.MapName);
            AddInfo("MISSION", server.MissionName);
            AddInfo("PLAYERS", $"{server.Players} / {server.MaxPlayers}");
            AddInfo("PING", server.PingMs > 0 ? $"{server.PingMs} ms" : "—");
            AddInfo("UPTIME", ServerBrowserService.FormatUptime(server.StartTime));
            AddInfo("PASSWORD", server.HasPassword ? "Required" : "None");
            AddInfo("ADDRESS", server.IsLobby ? $"Steam Lobby {server.LobbyId}" : $"{server.Ip}:{server.GamePort}", copyable: !server.IsLobby);
            AddInfo("MODE / REGION", string.Join(" • ", new[] { server.Mode, server.Region }.Where(x => !string.IsNullOrWhiteSpace(x))));
            AddInfo("GAME VERSION", server.GameVersion);
        }

        private void BuildModsPane()
        {
            ModsList.Children.Clear();
            modRows.Clear();

            if (entries.Count == 0)
            {
                if (server.IsModded)
                {
                    bool isHashed = !string.IsNullOrWhiteSpace(server.GameVersion) &&
                                    server.GameVersion.Contains('_') &&
                                    Regex.IsMatch(server.GameVersion[(server.GameVersion.IndexOf('_') + 1)..], @"^[0-9a-f]{12}$", RegexOptions.IgnoreCase);
                    ModsEmptyText.Text = isHashed
                        ? "This server uses a one-way hashed mod signature without NOSMR, so individual mod names cannot be read externally.\nCheck the server's Discord or description for its modpack, or launch with your active profile."
                        : "This server is marked as modded, but it does not broadcast a NOSMR/NOMM mod list.\nYou can still launch the game with your active profile.";
                }
                else
                {
                    ModsEmptyText.Text = "Vanilla server — no mods are required to join.";
                }
                ModsEmptyText.Visibility = Visibility.Visible;
                RefreshFooterButtons();
                return;
            }

            ModsEmptyText.Visibility = Visibility.Collapsed;
            foreach (var entry in entries)
            {
                var card = new Border
                {
                    Background = (Brush)FindResource("SurfaceCard"),
                    BorderBrush = (Brush)FindResource("BorderHairline"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(12, 9, 12, 9),
                    Margin = new Thickness(0, 0, 0, 6)
                };

                var dock = new DockPanel();
                var rightHost = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(12, 0, 0, 0)
                };
                DockPanel.SetDock(rightHost, Dock.Right);
                dock.Children.Add(rightHost);

                Button actionBtn = null;
                if (entry.Status == ServerModStatus.Installed)
                {
                    rightHost.Children.Add(new Border
                    {
                        Background = new SolidColorBrush(Color.FromArgb(0x22, 0x22, 0xC5, 0x5E)),
                        BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0x22, 0xC5, 0x5E)),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(5),
                        Padding = new Thickness(9, 4, 9, 4),
                        Child = new TextBlock { Text = "✓ Installed", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("AccentGreen") }
                    });
                }
                else if (entry.Status == ServerModStatus.NotInCatalog)
                {
                    rightHost.Children.Add(new Border
                    {
                        Background = (Brush)FindResource("ControlBg"),
                        BorderBrush = (Brush)FindResource("BorderHi"),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(5),
                        Padding = new Thickness(9, 4, 9, 4),
                        Child = new TextBlock { Text = "Not in catalog", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("TextMuted") }
                    });
                }
                else
                {
                    actionBtn = new Button
                    {
                        Content = entry.Status == ServerModStatus.VersionMismatch ? "↑ Update" : "Install",
                        Style = (Style)FindResource(entry.Status == ServerModStatus.VersionMismatch ? "UpdateBtn" : "PrimaryBtn"),
                        Height = 28,
                        MinWidth = 84,
                        Padding = new Thickness(12, 0, 12, 0),
                        FontSize = 11.5
                    };
                    rightHost.Children.Add(actionBtn);
                }

                var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                titleRow.Children.Add(new TextBlock
                {
                    Text = entry.DisplayName,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("TextPrimary"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                titleRow.Children.Add(new Border
                {
                    Background = (Brush)FindResource("ControlBg"),
                    BorderBrush = (Brush)FindResource("BorderHairline"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(8, 0, 0, 0),
                    Child = new TextBlock
                    {
                        Text = !string.IsNullOrWhiteSpace(entry.RequiredVersion) ? $"v{entry.RequiredVersion}" : "any",
                        FontSize = 10,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = (Brush)FindResource("TextSecondary")
                    }
                });
                left.Children.Add(titleRow);

                string sub = !string.IsNullOrWhiteSpace(entry.Author) ? $"by {entry.Author}" : entry.ModId;
                if (entry.Status == ServerModStatus.VersionMismatch && !string.IsNullOrWhiteSpace(entry.InstalledVersion))
                    sub += $" • installed v{entry.InstalledVersion}";
                else if (entry.Status == ServerModStatus.NotInCatalog)
                    sub = !string.IsNullOrWhiteSpace(entry.Description) ? entry.Description : $"{entry.ModId} • unavailable in NOHub catalog";
                else if (entry.ModId.Equals("NOSMR", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(entry.Description))
                    sub = $"by {entry.Author} • {entry.Description}";

                left.Children.Add(new TextBlock
                {
                    Text = sub,
                    FontSize = 11,
                    Foreground = (Brush)FindResource("TextMuted"),
                    Margin = new Thickness(0, 2, 0, 0),
                    TextWrapping = TextWrapping.Wrap
                });

                dock.Children.Add(left);
                card.Child = dock;
                ModsList.Children.Add(card);

                var state = new ModRowState { Entry = entry, ActionBtn = actionBtn };
                modRows.Add(state);
                if (actionBtn != null)
                    actionBtn.Click += async (_, _) => await InstallSingleAsync(state);
            }

            RefreshFooterButtons();
        }

        private void Tab_Changed(object sender, RoutedEventArgs e)
        {
            if (OverviewPane == null || ModsPane == null) return;
            OverviewPane.Visibility = TabOverviewBtn.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            ModsPane.Visibility = TabModsBtn.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }

        private async Task InstallSingleAsync(ModRowState state)
        {
            if (state.IsBusy || state.Entry.CatalogRecord == null || state.Entry.Status == ServerModStatus.Installed)
                return;

            var rec = state.Entry.CatalogRecord;
            string verKey = !string.IsNullOrWhiteSpace(state.Entry.RequiredVersion) && rec.Mod.Versions.ContainsKey(state.Entry.RequiredVersion)
                ? state.Entry.RequiredVersion
                : rec.Mod.Versions.Keys.OrderByDescending(v => v, Comparer<string>.Create(ModInstallService.CompareVersions)).FirstOrDefault();

            if (verKey == null || !rec.Mod.Versions.TryGetValue(verKey, out var ver))
            {
                FooterStatusText.Text = $"No downloadable version found for {state.Entry.DisplayName}.";
                return;
            }

            state.IsBusy = true;
            state.ActionBtn.IsEnabled = false;
            state.ActionBtn.Content = "0%";
            bool skipGuard = !config.EnableClientSecurityScan;

            var progress = new Progress<(int Percent, string Label)>(p =>
            {
                state.ActionBtn.Content = p.Label;
                FooterStatusText.Text = $"Installing {state.Entry.DisplayName}: {p.Label}";
            });

            try
            {
                var res = await ModInstallService.InstallFromRegistryAsync(
                    rec.ModId, rec.Mod, verKey, ver, gameDir, progress,
                    installToActiveProfile: config.InstallToActiveProfile,
                    verifySha256: config.VerifySha256BeforeInstall,
                    isOfficialSource: rec.IsOfficial,
                    skipSecurityScan: skipGuard);

                if (!res.Success && res.Report != null && res.Report.Violations.Count > 0)
                {
                    var dlg = new ScanResultDialog(res.Message, res.Report, allowSkip: res.CanOverrideSecurityBlock) { Owner = this };
                    dlg.ShowDialog();
                    if (dlg.UserChoseSkip)
                    {
                        res = await ModInstallService.InstallFromRegistryAsync(
                            rec.ModId, rec.Mod, verKey, ver, gameDir, progress,
                            installToActiveProfile: config.InstallToActiveProfile,
                            verifySha256: config.VerifySha256BeforeInstall,
                            isOfficialSource: rec.IsOfficial,
                            confirmWarn: null,
                            skipSecurityScan: true);
                    }
                }

                if (res.Success)
                {
                    state.Entry.Status = ServerModStatus.Installed;
                    state.Entry.InstalledVersion = verKey;
                    state.ActionBtn.Content = "✓ Installed";
                    state.ActionBtn.Style = (Style)FindResource("InstalledBtn");
                    FooterStatusText.Text = $"Installed {state.Entry.DisplayName} v{verKey}.";
                    onStateChanged?.Invoke();
                }
                else
                {
                    state.ActionBtn.IsEnabled = true;
                    state.ActionBtn.Content = "Retry";
                    FooterStatusText.Text = res.Message;
                }
            }
            finally
            {
                state.IsBusy = false;
                RefreshFooterButtons();
            }
        }

        private void RefreshFooterButtons()
        {
            int missingInstallable = modRows.Count(r => r.Entry.CatalogRecord != null &&
                (r.Entry.Status == ServerModStatus.Missing || r.Entry.Status == ServerModStatus.VersionMismatch));
            if (missingInstallable > 0)
            {
                InstallAllBtn.Visibility = Visibility.Visible;
                InstallAllBtn.Content = $"Install All Missing ({missingInstallable})";
            }
            else
            {
                InstallAllBtn.Visibility = Visibility.Collapsed;
            }
        }

        private async void InstallAll_Click(object sender, RoutedEventArgs e)
        {
            if (isInstallingAll) return;
            isInstallingAll = true;
            InstallAllBtn.IsEnabled = false;
            try
            {
                foreach (var r in modRows.Where(r => r.Entry.CatalogRecord != null &&
                    (r.Entry.Status == ServerModStatus.Missing || r.Entry.Status == ServerModStatus.VersionMismatch)).ToList())
                {
                    await InstallSingleAsync(r);
                }
            }
            finally
            {
                isInstallingAll = false;
                InstallAllBtn.IsEnabled = true;
                RefreshFooterButtons();
            }
        }

        private void Window_DragMove(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left && e.ButtonState == MouseButtonState.Pressed)
            {
                try { DragMove(); } catch { }
            }
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && !isInstallingAll) Close();
        }

        private void Play_Click(object sender, RoutedEventArgs e)
        {
            UserChosePlay = true;
            Close();
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            if (!isInstallingAll) Close();
        }
    }
}
