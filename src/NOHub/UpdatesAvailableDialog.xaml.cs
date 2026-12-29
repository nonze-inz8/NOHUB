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
using System.Windows.Media.Imaging;
using NOHub.Models;
using NOHub.Services;

namespace NOHub
{
    public partial class UpdatesAvailableDialog : Window
    {
        private sealed class UpdateRowState
        {
            public CatalogCardVm Vm { get; init; }
            public Button UpdateBtn { get; init; }
            public Border ChangelogPanel { get; init; }
            public TextBlock Chevron { get; init; }
            public bool IsUpdated { get; set; }
            public bool IsBusy { get; set; }
        }

        private readonly List<UpdateRowState> rows = new();
        private readonly string gameDir;
        private readonly HubConfig config;
        private readonly Action onStateChanged;
        private bool isUpdatingAll;

        public UpdatesAvailableDialog(IEnumerable<CatalogCardVm> updatableMods, string gameDir, HubConfig config, Action onStateChanged)
        {
            InitializeComponent();
            this.gameDir = gameDir;
            this.config = config;
            this.onStateChanged = onStateChanged;

            var list = updatableMods.ToList();
            SubtitleText.Text = $"{list.Count} installed {(list.Count == 1 ? "mod has" : "mods have")} an update ready. Click a mod name to view its changelog.";
            UpdateAllBtn.Content = list.Count > 1 ? $"Update All ({list.Count})" : "Update";

            foreach (var vm in list)
                BuildRow(vm);

            Loaded += (_, _) => SmoothScrollHelper.Attach(UpdatesScroll);
        }

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                int dark = 1, round = 2;
                DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
                DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
            }
            catch { }
        }

        private void Window_DragMove(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left && e.ButtonState == MouseButtonState.Pressed)
            {
                try { DragMove(); } catch { }
            }
        }

        private void BuildRow(CatalogCardVm vm)
        {
            string latestVer = vm.LatestVersion;
            vm.Raw.Versions.TryGetValue(latestVer, out var vo);

            var card = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x17, 0x1A, 0x1E)),
                BorderBrush = (Brush)FindResource("BorderHairline"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(0, 0, 0, 8),
                Padding = new Thickness(12, 10, 12, 10)
            };

            var rootStack = new StackPanel();
            var headerDock = new DockPanel { Background = Brushes.Transparent, Cursor = Cursors.Hand };

            var updateBtn = new Button
            {
                Content = "↑ Update",
                Style = (Style)FindResource("UpdateBtn"),
                Height = 30,
                MinWidth = 88,
                Padding = new Thickness(12, 0, 12, 0),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(updateBtn, Dock.Right);
            headerDock.Children.Add(updateBtn);

            var leftGrid = new Grid { Margin = new Thickness(0, 0, 10, 0) };
            leftGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
            leftGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            leftGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var iconBorder = new Border
            {
                Width = 38,
                Height = 38,
                CornerRadius = new CornerRadius(7),
                Background = new SolidColorBrush(Color.FromRgb(0x12, 0x15, 0x18)),
                BorderBrush = (Brush)FindResource("BorderHairline"),
                BorderThickness = new Thickness(1),
                ClipToBounds = true
            };
            var iconGrid = new Grid();
            if (vm.IconSource != null)
            {
                iconGrid.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Background = new ImageBrush(vm.IconSource) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Center }
                });
            }
            else
            {
                iconGrid.Children.Add(new TextBlock
                {
                    Text = vm.Initials,
                    FontSize = 13,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Color.FromRgb(0xD4, 0xD8, 0xDF)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            iconBorder.Child = iconGrid;
            Grid.SetColumn(iconBorder, 0);
            leftGrid.Children.Add(iconBorder);

            var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titleRow.Children.Add(new TextBlock
            {
                Text = vm.Name,
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                Foreground = (Brush)FindResource("TextPrimary"),
                VerticalAlignment = VerticalAlignment.Center
            });
            var chevron = new TextBlock
            {
                Text = "Changelog ▾",
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0xB8, 0xBF, 0xC9)),
                VerticalAlignment = VerticalAlignment.Center
            };
            var changelogPill = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x22, 0x28)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x30, 0x35, 0x3E)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(9, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = chevron
            };
            titleRow.Children.Add(changelogPill);
            infoStack.Children.Add(titleRow);

            var verRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            verRow.Children.Add(new TextBlock
            {
                Text = $"v{vm.InstalledVersion}",
                FontSize = 11.5,
                Foreground = (Brush)FindResource("TextMuted"),
                VerticalAlignment = VerticalAlignment.Center
            });
            verRow.Children.Add(new TextBlock
            {
                Text = "  →  ",
                FontSize = 11.5,
                Foreground = new SolidColorBrush(Color.FromRgb(0xFB, 0x92, 0x3C)),
                VerticalAlignment = VerticalAlignment.Center
            });
            verRow.Children.Add(new TextBlock
            {
                Text = $"v{latestVer}",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("AccentGreen"),
                VerticalAlignment = VerticalAlignment.Center
            });
            if (vo != null)
            {
                verRow.Children.Add(new TextBlock
                {
                    Text = $"  ·  {FormatBytes(vo.SizeBytes)}",
                    FontSize = 11,
                    Foreground = (Brush)FindResource("TextMuted"),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            infoStack.Children.Add(verRow);
            Grid.SetColumn(infoStack, 2);
            leftGrid.Children.Add(infoStack);

            headerDock.Children.Add(leftGrid);
            rootStack.Children.Add(headerDock);

            // Collapsible Changelog Accordion
            var changelogPanel = new Border
            {
                Visibility = Visibility.Collapsed,
                Background = new SolidColorBrush(Color.FromRgb(0x11, 0x13, 0x15)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x26, 0x2A, 0x30)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Margin = new Thickness(0, 10, 0, 0),
                Padding = new Thickness(12, 10, 12, 10)
            };
            var clStack = new StackPanel();
            string metaLine = vo != null
                ? $"v{latestVer}  ·  NO {vo.GameVersion}  ·  {FormatDate(vo.PublishedAt)}"
                : $"v{latestVer}";
            clStack.Children.Add(new TextBlock
            {
                Text = metaLine,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0xFB, 0x92, 0x3C)),
                Margin = new Thickness(0, 0, 0, 5)
            });
            clStack.Children.Add(new TextBlock
            {
                Text = !string.IsNullOrWhiteSpace(vo?.Changelog) ? vo.Changelog.Trim() : "No changelog provided for this release.",
                FontSize = 12,
                Foreground = (Brush)FindResource("TextSecondary"),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 18
            });
            changelogPanel.Child = clStack;
            rootStack.Children.Add(changelogPanel);

            var state = new UpdateRowState
            {
                Vm = vm,
                UpdateBtn = updateBtn,
                ChangelogPanel = changelogPanel,
                Chevron = chevron
            };
            rows.Add(state);

            leftGrid.MouseLeftButtonUp += (_, e) =>
            {
                bool open = changelogPanel.Visibility != Visibility.Visible;
                changelogPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                chevron.Text = open ? "Hide ▴" : "Changelog ▾";
                e.Handled = true;
            };
            leftGrid.MouseEnter += (_, _) => changelogPill.Background = new SolidColorBrush(Color.FromRgb(0x28, 0x2E, 0x37));
            leftGrid.MouseLeave += (_, _) => changelogPill.Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x22, 0x28));

            updateBtn.Click += async (_, e) =>
            {
                e.Handled = true;
                await UpdateSingleAsync(state);
            };

            card.Child = rootStack;
            UpdatesList.Children.Add(card);
        }

        private async Task UpdateSingleAsync(UpdateRowState state)
        {
            if (state.IsBusy || state.IsUpdated) return;
            var vm = state.Vm;
            string latestVer = vm.LatestVersion;
            if (!vm.Raw.Versions.TryGetValue(latestVer, out var ver)) return;

            state.IsBusy = true;
            vm.IsBusy = true;
            state.UpdateBtn.IsEnabled = false;
            state.UpdateBtn.Content = "0%";

            var progress = new Progress<(int Percent, string Label)>(p =>
            {
                state.UpdateBtn.Content = p.Label;
                vm.ProgressText = p.Label;
            });

            var res = await ModInstallService.InstallFromRegistryAsync(
                vm.ModId, vm.Raw, latestVer, ver, gameDir, progress,
                installToActiveProfile: config.InstallToActiveProfile,
                verifySha256: config.VerifySha256BeforeInstall,
                isOfficialSource: vm.Record.IsOfficial,
                skipSecurityScan: !config.EnableClientSecurityScan);

            vm.IsBusy = false;
            state.IsBusy = false;

            if (res.Success)
            {
                state.IsUpdated = true;
                state.UpdateBtn.Content = "✓ Updated";
                state.UpdateBtn.Style = (Style)FindResource("InstalledBtn");
                onStateChanged?.Invoke();
                int remaining = rows.Count(r => !r.IsUpdated);
                UpdateAllBtn.Content = remaining == 0 ? "Done" : $"Update All ({remaining})";
                if (remaining == 0)
                {
                    SkipBtn.Visibility = Visibility.Collapsed;
                    UpdateAllBtn.Style = (Style)FindResource("InstalledBtn");
                }
            }
            else
            {
                state.UpdateBtn.IsEnabled = true;
                state.UpdateBtn.Content = "Retry";
                if (res.Report != null && res.Report.Violations.Count > 0)
                {
                    var dlg = new ScanResultDialog(res.Message, res.Report, allowSkip: res.CanOverrideSecurityBlock) { Owner = this };
                    dlg.ShowDialog();
                    if (dlg.UserChoseSkip)
                    {
                        vm.IsBusy = true;
                        state.IsBusy = true;
                        state.UpdateBtn.IsEnabled = false;
                        var retryRes = await ModInstallService.InstallFromRegistryAsync(
                            vm.Record.ModId, vm.Record.Mod, vm.LatestVersion, vm.Record.Mod.Versions[vm.LatestVersion],
                            config.GameDir, progress,
                            installToActiveProfile: config.InstallToActiveProfile,
                            verifySha256: config.VerifySha256BeforeInstall,
                            isOfficialSource: vm.Record.IsOfficial,
                            confirmWarn: null,
                            skipSecurityScan: true);
                        vm.IsBusy = false;
                        state.IsBusy = false;
                        if (retryRes.Success)
                        {
                            state.IsUpdated = true;
                            state.UpdateBtn.Content = "✓ Updated";
                            state.UpdateBtn.Style = (Style)FindResource("InstalledBtn");
                            onStateChanged?.Invoke();
                            int remaining = rows.Count(r => !r.IsUpdated);
                            UpdateAllBtn.Content = remaining == 0 ? "Done" : $"Update All ({remaining})";
                            if (remaining == 0)
                            {
                                SkipBtn.Visibility = Visibility.Collapsed;
                                UpdateAllBtn.Style = (Style)FindResource("InstalledBtn");
                            }
                        }
                        else
                        {
                            state.UpdateBtn.IsEnabled = true;
                            state.UpdateBtn.Content = "Retry";
                        }
                    }
                }
            }
        }

        private async void UpdateAll_Click(object sender, RoutedEventArgs e)
        {
            if (rows.All(r => r.IsUpdated))
            {
                Close();
                return;
            }
            if (isUpdatingAll) return;
            isUpdatingAll = true;
            UpdateAllBtn.IsEnabled = false;
            SkipBtn.IsEnabled = false;

            try
            {
                foreach (var state in rows.Where(r => !r.IsUpdated))
                    await UpdateSingleAsync(state);
            }
            finally
            {
                isUpdatingAll = false;
                UpdateAllBtn.IsEnabled = true;
                SkipBtn.IsEnabled = true;
            }
        }

        private void Skip_Click(object sender, RoutedEventArgs e)
        {
            if (!isUpdatingAll) Close();
        }

        private static string FormatBytes(long b) =>
            b >= 1_048_576 ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.0} MB", b / 1_048_576.0) :
            b >= 1024 ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0} KB", b / 1024.0) :
            $"{b} B";

        private static string FormatDate(string iso) =>
            DateTimeOffset.TryParse(iso, out var dt) ? dt.ToLocalTime().ToString("yyyy-MM-dd") : "—";
    }
}
