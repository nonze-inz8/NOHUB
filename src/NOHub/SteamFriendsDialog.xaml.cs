using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using NOHub.Services;

namespace NOHub
{
    public partial class SteamFriendsDialog : Window
    {
        private readonly Action<DiscoveredServer> onJoinServer;

        public SteamFriendsDialog(
            List<SteamFriendInfo> friends,
            List<DiscoveredServer> servers,
            Action<DiscoveredServer> onJoinServer)
        {
            InitializeComponent();
            this.onJoinServer = onJoinServer;
            friends ??= new List<SteamFriendInfo>();
            servers ??= new List<DiscoveredServer>();

            int playingNO = friends.Count(f => f.IsPlayingNuclearOption);
            SubtitleText.Text = playingNO > 0
                ? $"{playingNO} {(playingNO == 1 ? "friend" : "friends")} playing Nuclear Option • {friends.Count} online"
                : $"{friends.Count} online";

            if (friends.Count == 0)
            {
                EmptyText.Visibility = Visibility.Visible;
            }
            else
            {
                foreach (var f in friends)
                {
                    DiscoveredServer matched = null;
                    if (f.IsPlayingNuclearOption)
                    {
                        if (f.LobbyId != 0)
                            matched = servers.FirstOrDefault(s => s.LobbyId == f.LobbyId);
                        if (matched == null && !string.IsNullOrWhiteSpace(f.ServerIp))
                            matched = servers.FirstOrDefault(s => !s.IsLobby && s.Ip == f.ServerIp && (f.ServerPort == 0 || s.GamePort == f.ServerPort));
                    }
                    BuildFriendRow(f, matched);
                }
            }

            Loaded += (_, _) => SmoothScrollHelper.Attach(FriendsScroll);
        }

        private void BuildFriendRow(SteamFriendInfo f, DiscoveredServer matched)
        {
            var card = new Border
            {
                Background = (Brush)FindResource("SurfaceCard"),
                BorderBrush = f.IsPlayingNuclearOption
                    ? new SolidColorBrush(Color.FromArgb(0x66, 0x22, 0xC5, 0x5E))
                    : (Brush)FindResource("BorderHairline"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 0, 0, 6)
            };

            var dock = new DockPanel();

            if (f.IsPlayingNuclearOption && (f.LobbyId != 0 || matched != null))
            {
                var joinBtn = new Button
                {
                    Content = "▶ Join",
                    Style = (Style)FindResource("PrimaryBtn"),
                    Height = 28,
                    Padding = new Thickness(12, 0, 12, 0),
                    FontSize = 11.5,
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(joinBtn, Dock.Right);
                joinBtn.Click += (_, _) =>
                {
                    if (matched != null && onJoinServer != null)
                    {
                        Close();
                        onJoinServer(matched);
                    }
                    else if (f.LobbyId != 0)
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo
                            {
                                FileName = $"steam://joinlobby/2168680/{f.LobbyId}/{f.SteamId}",
                                UseShellExecute = true
                            });
                        }
                        catch { }
                        Close();
                    }
                };
                dock.Children.Add(joinBtn);
            }
            else if (f.IsPlayingNuclearOption)
            {
                var badge = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(0x22, 0x22, 0xC5, 0x5E)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0x22, 0xC5, 0x5E)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(8, 3, 8, 3),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = "In NO",
                        FontSize = 10.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = (Brush)FindResource("AccentGreen")
                    }
                };
                DockPanel.SetDock(badge, Dock.Right);
                dock.Children.Add(badge);
            }

            var dot = new Ellipse
            {
                Width = 9,
                Height = 9,
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Fill = f.IsPlayingNuclearOption
                    ? (Brush)FindResource("AccentGreen")
                    : f.PlayingAppId > 0
                        ? new SolidColorBrush(Color.FromRgb(0x60, 0xA5, 0xFA))
                        : (Brush)FindResource("TextMuted")
            };
            DockPanel.SetDock(dot, Dock.Left);
            dock.Children.Add(dot);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            info.Children.Add(new TextBlock
            {
                Text = f.Name,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("TextPrimary"),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            string sub = matched != null
                ? $"On: {matched.CleanName}"
                : f.RichPresence;
            info.Children.Add(new TextBlock
            {
                Text = sub,
                FontSize = 11,
                Foreground = f.IsPlayingNuclearOption ? (Brush)FindResource("AccentGreen") : (Brush)FindResource("TextMuted"),
                Margin = new Thickness(0, 1, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            dock.Children.Add(info);
            card.Child = dock;
            FriendsList.Children.Add(card);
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
            if (e.Key == Key.Escape) Close();
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
