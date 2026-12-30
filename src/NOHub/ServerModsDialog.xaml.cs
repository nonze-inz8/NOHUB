using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using NOHub.Models;
using NOHub.Services;

namespace NOHub
{
    public partial class ServerModsDialog : Window
    {
        private sealed class ModRowState
        {
            public ServerModEntry Entry { get; init; }
            public Button ActionBtn { get; init; }
            public Border StatusBadge { get; init; }
            public TextBlock StatusText { get; init; }
            public bool IsBusy { get; set; }
        }

        private readonly DiscoveredServer server;
        private readonly List<ServerModEntry> entries;
        private readonly string gameDir;
        private readonly HubConfig config;
        private readonly Action onStateChanged;
        private readonly List<ModRowState> rows = new();
        private bool isInstallingAll;

        public bool UserChosePlay { get; private set; }

        public ServerModsDialog(
            DiscoveredServer server,
            List<ServerModEntry> entries,
            string gameDir,
            HubConfig config,
            Action onStateChanged)
        {
            InitializeComponent();
            this.server = server;
            this.entries = entries ?? new List<ServerModEntry>();
            this.gameDir = gameDir;
            this.config = config;
            this.onStateChanged = onStateChanged;

            TitleText.Text = string.IsNullOrWhiteSpace(server?.CleanName) ? "Server Mods" : server.CleanName;

            if (this.entries.Count == 0)
            {
                if (server != null && server.IsModded)
                {
                    SubtitleText.Text = string.IsNullOrWhiteSpace(server.GameVersion)
                        ? "Modded server — no NOSMR modlist published."
                        : $"Modded server — version: {server.GameVersion}";
                    bool isHashed = !string.IsNullOrWhiteSpace(server.GameVersion) &&
                                    server.GameVersion.Contains('_') &&
                                    System.Text.RegularExpressions.Regex.IsMatch(
                                        server.GameVersion[(server.GameVersion.IndexOf('_') + 1)..],
                                        @"^[0-9a-f]{12}$",
                                        System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    EmptyText.Text = isHashed
                        ? "This server uses a one-way hashed mod signature without NOSMR, so individual mod names cannot be read externally.\nCheck the server's Discord or description for its modpack, or launch with your active profile."
                        : "This server is marked as modded, but it does not broadcast a NOSMR/NOMM mod list.\nYou can still launch the game with your active profile.";
                }
                else
                {
                    SubtitleText.Text = "Vanilla server";
                    EmptyText.Text = "No mods are required to play on this server.";
                }
                EmptyText.Visibility = Visibility.Visible;
                PlayBtn.Visibility = Visibility.Visible;
            }
            else
            {
                int installedCount = this.entries.Count(e => e.Status == ServerModStatus.Installed);
                int notInCatalogCount = this.entries.Count(e => e.Status == ServerModStatus.NotInCatalog);
                SubtitleText.Text = $"{this.entries.Count} {(this.entries.Count == 1 ? "mod" : "mods")} • {installedCount} installed" +
                    (notInCatalogCount > 0 ? $" • {notInCatalogCount} not in catalog" : "");

                foreach (var entry in this.entries)
                    BuildRow(entry);

                RefreshButtons();
            }

            Loaded += (_, _) => SmoothScrollHelper.Attach(ModsScroll);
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

        private void BuildRow(ServerModEntry entry)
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
            Border statusBadge = null;
            TextBlock statusText = null;

            if (entry.Status == ServerModStatus.Installed)
            {
                statusText = new TextBlock
                {
                    Text = "✓ Installed",
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("AccentGreen")
                };
                statusBadge = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(0x22, 0x22, 0xC5, 0x5E)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0x22, 0xC5, 0x5E)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(9, 4, 9, 4),
                    Child = statusText
                };
                rightHost.Children.Add(statusBadge);
            }
            else if (entry.Status == ServerModStatus.NotInCatalog)
            {
                statusText = new TextBlock
                {
                    Text = "Not in catalog",
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("TextMuted")
                };
                statusBadge = new Border
                {
                    Background = (Brush)FindResource("ControlBg"),
                    BorderBrush = (Brush)FindResource("BorderHi"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(9, 4, 9, 4),
                    Child = statusText
                };
                rightHost.Children.Add(statusBadge);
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

            string verLabel = !string.IsNullOrWhiteSpace(entry.RequiredVersion) ? $"v{entry.RequiredVersion}" : "any";
            titleRow.Children.Add(new Border
            {
                Background = (Brush)FindResource("ControlBg"),
                BorderBrush = (Brush)FindResource("BorderHairline"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 1, 6, 1),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = verLabel,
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
                sub = !string.IsNullOrWhiteSpace(entry.Description)
                    ? entry.Description
                    : $"{entry.ModId} • unavailable in NOHub catalog";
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

            var state = new ModRowState
            {
                Entry = entry,
                ActionBtn = actionBtn,
                StatusBadge = statusBadge,
                StatusText = statusText
            };
            rows.Add(state);

            if (actionBtn != null)
            {
                actionBtn.Click += async (_, _) => await InstallSingleAsync(state);
            }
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
                RefreshButtons();
            }
        }

        private void RefreshButtons()
        {
            int missingInstallable = rows.Count(r => r.Entry.CatalogRecord != null &&
                (r.Entry.Status == ServerModStatus.Missing || r.Entry.Status == ServerModStatus.VersionMismatch));
            if (missingInstallable > 0)
            {
                InstallAllBtn.Visibility = Visibility.Visible;
                InstallAllBtn.Content = $"Install All Missing ({missingInstallable})";
                PlayBtn.Visibility = Visibility.Collapsed;
            }
            else
            {
                InstallAllBtn.Visibility = Visibility.Collapsed;
                PlayBtn.Visibility = Visibility.Visible;
            }

            if (entries.Count > 0)
            {
                int installedCount = entries.Count(e => e.Status == ServerModStatus.Installed);
                int notInCatalogCount = entries.Count(e => e.Status == ServerModStatus.NotInCatalog);
                SubtitleText.Text = $"{entries.Count} {(entries.Count == 1 ? "mod" : "mods")} • {installedCount} installed" +
                    (notInCatalogCount > 0 ? $" • {notInCatalogCount} not in catalog" : "");
            }
        }

        private async void InstallAll_Click(object sender, RoutedEventArgs e)
        {
            if (isInstallingAll) return;
            isInstallingAll = true;
            InstallAllBtn.IsEnabled = false;
            try
            {
                foreach (var r in rows.Where(r => r.Entry.CatalogRecord != null &&
                    (r.Entry.Status == ServerModStatus.Missing || r.Entry.Status == ServerModStatus.VersionMismatch)).ToList())
                {
                    await InstallSingleAsync(r);
                }
            }
            finally
            {
                isInstallingAll = false;
                InstallAllBtn.IsEnabled = true;
                RefreshButtons();
            }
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
