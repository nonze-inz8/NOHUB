using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using NOHub.Models;
using NOHub.Services;

namespace NOHub
{
    public partial class ModDetailDialog : Window
    {
        private readonly MergedModRecord record;
        private readonly List<MergedModRecord> allMods;
        private readonly string gameDir;
        private readonly Action onStateChanged;
        private readonly Action<string, bool, string> onInstallProgress;
        private readonly CatalogCardVm cardVm;
        private Button latestVersionInstallBtn;
        private readonly List<string> screenshots = new();
        private readonly List<Preview3dModelEntry> models3d = new();
        private bool is3dInitialized;
        private bool is3dFullscreen;
        private double savedLeft, savedTop, savedWidth, savedHeight;
        private readonly List<string> sortedVersions = new();
        private string latestVersion = "";
        private static readonly Dictionary<string, Dictionary<string, (string Body, long SizeBytes, string PublishedAt, bool Prerelease)>> ReleaseMetaCache = new(StringComparer.OrdinalIgnoreCase);
        private static readonly HttpClient GhMetaHttp = CreateGhMetaHttp();
        private bool isLoadingChangelogs;

        private static HttpClient CreateGhMetaHttp()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "NOHub/2.1.10");
            c.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/vnd.github+json");
            return c;
        }
        private BitmapImage[] shotCache = Array.Empty<BitmapImage>();
        private int currentShotIdx;
        private string currentFullHash = "";
        private string currentGitHubUrl = "";
        private bool isBusy;

        public bool IsClosing { get; private set; }

        public ModDetailDialog(MergedModRecord record, List<MergedModRecord> allMods, string initialVersion, string gameDir, Action onStateChanged = null, Action<string, bool, string> onInstallProgress = null, CatalogCardVm cardVm = null)
        {
            InitializeComponent();
            this.record = record;
            this.allMods = allMods;
            this.gameDir = gameDir;
            this.onStateChanged = onStateChanged;
            this.onInstallProgress = onInstallProgress;
            this.cardVm = cardVm;
            var mod = record.Mod;

            if (this.cardVm != null)
                this.cardVm.PropertyChanged += CardVm_PropertyChanged;

            if (mod.Preview3dModels != null && mod.Preview3dModels.Count > 0)
            {
                foreach (var pm in mod.Preview3dModels)
                    if (pm != null && IsSafeHttps(pm.Url)) models3d.Add(pm);
            }
            else if (IsSafeHttps(mod.Preview3dUrl))
            {
                models3d.Add(new Preview3dModelEntry { Name = mod.Name, Url = mod.Preview3dUrl });
            }
            if (models3d.Count > 0)
            {
                TabBtn3d.Visibility = Visibility.Visible;
                TabBtn3d.Content = models3d.Count > 1 ? $"3D Models ({models3d.Count})" : "3D Model";
            }

            ModTitle.Text = mod.Name;
            ModCategoryBadge.Text = mod.Category;
            if (mod.IsCore)
            {
                CoreBadge.Visibility = Visibility.Visible;
                CoreBadgeText.Text = string.IsNullOrWhiteSpace(mod.CoreBadge) ? "Core" : mod.CoreBadge;
            }
            // Restore colored category badge matching website
            CategoryBadgeBorder.Background = CatalogCardVm.GetCategoryBrush(mod.Category, 0x26, 0xE8, 0x63, 0x1A, isBg: true);
            CategoryBadgeBorder.BorderBrush = CatalogCardVm.GetCategoryBrush(mod.Category, 0x66, 0xE8, 0x63, 0x1A);
            ModCategoryBadge.Foreground = CatalogCardVm.GetCategoryBrush(mod.Category, 0xFF, 0xFB, 0x92, 0x3C, isFg: true);

            ModAuthorLine.Text = mod.IsCore
                ? $"by {mod.Author}  ·  Official Core  ·  {record.Stats.DownloadsTotal:N0} downloads"
                : $"by {mod.Author}  ·  {record.Stats.DownloadsTotal:N0} downloads";
            ModDescription.Text = string.IsNullOrWhiteSpace(mod.Description) ? "No description provided." : mod.Description;
            AiBadge.Visibility = mod.IsAiAssisted ? Visibility.Visible : Visibility.Collapsed;

            string initials = (mod.Name ?? "M").Trim();
            IconFallback.Text = initials.Length >= 2 ? initials[..2].ToUpperInvariant() : initials.ToUpperInvariant();
            if (IsSafeHttps(mod.Icon))
            {
                _ = LoadIconAsync(mod.Icon);
            }

            screenshots.AddRange((mod.Screenshots ?? new()).Where(IsSafeHttps).Take(10));
            shotCache = new BitmapImage[screenshots.Count];
            if (screenshots.Count > 0)
            {
                TabBtnShots.Visibility = Visibility.Visible;
                TabBtnShots.Content = $"Screenshots ({screenshots.Count})";
                PrevShotBtn.Visibility = screenshots.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
                NextShotBtn.Visibility = screenshots.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
                for (int i = 0; i < screenshots.Count; i++)
                {
                    int idx = i;
                    var img = new Image { Width = 86, Height = 52, Stretch = Stretch.UniformToFill };
                    var thumbBmp = CreateCachedBitmap(screenshots[i], 180);
                    if (thumbBmp != null) img.Source = thumbBmp;
                    var b = new Border
                    {
                        Margin = new Thickness(0, 0, 8, 0),
                        CornerRadius = new CornerRadius(5),
                        BorderBrush = (Brush)FindResource("BorderHairline"),
                        BorderThickness = new Thickness(2),
                        Cursor = Cursors.Hand,
                        ClipToBounds = true,
                        Child = img
                    };
                    b.MouseLeftButtonDown += (_, _) => ShowShot(idx);
                    ThumbStrip.Children.Add(b);
                }
                ShowShot(0);
            }

            sortedVersions.AddRange(mod.Versions.Keys.OrderByDescending(v => v, Comparer<string>.Create(ModInstallService.CompareVersions)));
            latestVersion = ModInstallService.GetPreferredStableVersion(mod);
            TabBtnVersions.Content = $"Versions ({sortedVersions.Count})";

            RefreshState();
            SyncExternalBusyState();

            if (mod.Versions.Values.Any(v => string.IsNullOrWhiteSpace(v.Changelog) || v.SizeBytes <= 0))
                _ = EnrichVersionsFromGitHubAsync();

            Loaded += async (_, _) =>
            {
                SmoothScrollHelper.Attach(PaneDesc);
                SmoothScrollHelper.Attach(PaneShots);
                SmoothScrollHelper.Attach(PaneVersions);
                if (Content is UIElement root)
                {
                    var st = new ScaleTransform(0.96, 0.96);
                    root.RenderTransformOrigin = new Point(0.5, 0.5);
                    root.RenderTransform = st;
                    root.Opacity = 0;
                    var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                    root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
                    st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, 1.0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
                    st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, 1.0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
                }
                await Task.Delay(350);
                if (!IsClosing) isWindowReady = true;
            };
        }

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private bool isShaking;
        private bool isWindowReady;
        private HwndSource hwndSource;

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                int dark = 1, round = 2;
                DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
                DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
                hwndSource = HwndSource.FromHwnd(hwnd);
                hwndSource?.AddHook(WndProc);
            }
            catch { }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_NCACTIVATE = 0x0086;
            if (msg == WM_NCACTIVATE && isWindowReady && !IsClosing && wParam != IntPtr.Zero)
            {
                Dispatcher.BeginInvoke(new Action(ShakeDialog));
            }
            return IntPtr.Zero;
        }

        private void ShakeDialog()
        {
            if (isShaking || IsClosing || !IsLoaded) return;
            isShaking = true;
            double origin = Left;
            var anim = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(140) };
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(origin - 3.5, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(35))));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(origin + 3.5, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(75))));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(origin - 1.5, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110))));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(origin,       KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(140))));
            anim.Completed += (_, _) =>
            {
                BeginAnimation(LeftProperty, null);
                Left = origin;
                isShaking = false;
            };
            BeginAnimation(LeftProperty, anim);
        }

        private void Toggle3dFullscreen_Click(object sender, RoutedEventArgs e)
        {
            Set3dFullscreen(!is3dFullscreen);
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && is3dFullscreen)
            {
                Set3dFullscreen(false);
                e.Handled = true;
            }
        }

        private void Set3dFullscreen(bool enable)
        {
            if (is3dFullscreen == enable) return;
            is3dFullscreen = enable;
            if (enable)
            {
                savedLeft = Left;
                savedTop = Top;
                savedWidth = Width;
                savedHeight = Height;
                HeaderPanel.Visibility = Visibility.Collapsed;
                TabsBar.Visibility = Visibility.Collapsed;
                RightInfoPanel.Visibility = Visibility.Collapsed;
                FooterPanel.Visibility = Visibility.Collapsed;
                BodySpacerCol.Width = new GridLength(0);
                BodyRightCol.Width = new GridLength(0);
                RootGrid.Margin = new Thickness(8);
                WindowState = WindowState.Maximized;
            }
            else
            {
                WindowState = WindowState.Normal;
                Left = savedLeft;
                Top = savedTop;
                Width = savedWidth;
                Height = savedHeight;
                RootGrid.Margin = new Thickness(22, 20, 22, 18);
                HeaderPanel.Visibility = Visibility.Visible;
                TabsBar.Visibility = Visibility.Visible;
                RightInfoPanel.Visibility = Visibility.Visible;
                FooterPanel.Visibility = Visibility.Visible;
                BodySpacerCol.Width = new GridLength(16);
                BodyRightCol.Width = new GridLength(34, GridUnitType.Star);
            }
            try
            {
                string nextText = enable ? "Exit Fullscreen" : "Fullscreen";
                Preview3dWebView?.CoreWebView2?.ExecuteScriptAsync($"(function(){{const b=document.getElementById('fsBtn');if(b)b.textContent='{nextText}';}})();");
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

        private void CardVm_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (IsClosing) return;
            if (e.PropertyName is nameof(CatalogCardVm.IsBusy) or nameof(CatalogCardVm.ProgressText))
            {
                Dispatcher.BeginInvoke(new Action(SyncExternalBusyState));
            }
        }

        private void SyncExternalBusyState()
        {
            if (IsClosing || cardVm == null) return;
            if (cardVm.IsBusy)
            {
                string label = string.IsNullOrEmpty(cardVm.ProgressText) ? "0%" : cardVm.ProgressText;
                InstallBtn.Content = label;
                InstallBtn.Style = (Style)FindResource("PrimaryBtn");
                InstallBtn.IsEnabled = false;
                if (latestVersionInstallBtn != null)
                {
                    latestVersionInstallBtn.Content = label;
                    latestVersionInstallBtn.Style = (Style)FindResource("PrimaryBtn");
                    latestVersionInstallBtn.IsEnabled = false;
                }
            }
            else if (!isBusy)
            {
                RefreshState();
            }
        }

        private async void ModalTab_Checked(object sender, RoutedEventArgs e)
        {
            if (PaneDesc == null || PaneShots == null || Pane3d == null || PaneVersions == null) return;
            PaneDesc.Visibility = TabBtnDesc.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PaneShots.Visibility = TabBtnShots.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            Pane3d.Visibility = TabBtn3d.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            PaneVersions.Visibility = TabBtnVersions.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

            if (TabBtn3d.IsChecked == true && !is3dInitialized && models3d.Count > 0)
            {
                await Initialize3dViewerAsync();
            }
        }

        private async Task Initialize3dViewerAsync()
        {
            is3dInitialized = true;
            try
            {
                // Explicitly check WebView2 Runtime availability first so errors are accurate
                Microsoft.Web.WebView2.Core.CoreWebView2Environment.GetAvailableBrowserVersionString();
                string udf = System.IO.Path.Combine(ModInstallService.AppDataDir, "webview2");
                System.IO.Directory.CreateDirectory(udf);
                Preview3dWebView.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 15, 17, 20);
                var env = await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(null, udf);
                if (IsClosing) return;
                await Preview3dWebView.EnsureCoreWebView2Async(env);
                if (IsClosing) return;
                Preview3dWebView.CoreWebView2.WebMessageReceived += (_, args) =>
                {
                    try
                    {
                        if (args.TryGetWebMessageAsString() == "toggle-fullscreen")
                            Dispatcher.BeginInvoke(new Action(() => Set3dFullscreen(!is3dFullscreen)));
                    }
                    catch { }
                };
                Preview3dFallback.Visibility = Visibility.Collapsed;
                string html = Build3dViewerHtml(models3d);
                Preview3dWebView.NavigateToString(html);
            }
            catch (Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException)
            {
                Preview3dFallback.Text = "Microsoft Edge WebView2 Runtime is not installed — use the 3D Preview button below to open in browser.";
            }
            catch (Exception ex)
            {
                Preview3dFallback.Text = $"3D viewer error: {ex.Message} — use the 3D Preview button below.";
            }
        }

        private static string Build3dViewerHtml(List<Preview3dModelEntry> list)
        {
            string modelsJson = System.Text.Json.JsonSerializer.Serialize(list.Select(m => new { name = m.Name, url = m.Url }));
            bool light = CatalogCardVm.IsLightTheme;
            string bgCss = light
                ? "radial-gradient(circle at 50% 40%, #e5e7eb 0%, #cbd5e1 100%)"
                : "radial-gradient(circle at 50% 40%, #272b33 0%, #16191f 100%)";
            string textCss = light ? "#1c1c1e" : "#f3f4f6";
            string loaderBg = light ? "rgba(226,232,240,0.94)" : "rgba(22,25,31,0.94)";
            string barBg = light ? "#cbd5e1" : "#23272e";
            string barBd = light ? "rgba(60,60,67,0.14)" : "#2e333c";
            string pctColor = light ? "#c2410c" : "#fb923c";
            string tabsBg = light ? "rgba(255,255,255,0.86)" : "rgba(22,25,31,0.88)";
            string tabsBd = light ? "rgba(60,60,67,0.18)" : "#30353e";
            string pillColor = light ? "#3a3a3c" : "#b8bfc9";
            string pillActBg = light ? "rgba(232,99,26,0.15)" : "rgba(249,115,22,0.2)";
            string pillActBd = light ? "rgba(232,99,26,0.55)" : "rgba(249,115,22,0.5)";
            string pillActFg = light ? "#c2410c" : "#fff";
            string fsBg = light ? "rgba(255,255,255,0.84)" : "rgba(22,25,31,0.82)";
            string fsBd = light ? "rgba(60,60,67,0.22)" : "#383e47";
            string fsFg = light ? "#1c1c1e" : "#e5e7eb";
            string fsHovBg = light ? "#ffffff" : "rgba(39,43,51,0.95)";
            return $@"<!DOCTYPE html>
<html>
<head>
<meta charset='utf-8'/>
<script type='module' src='https://ajax.googleapis.com/ajax/libs/model-viewer/3.5.0/model-viewer.min.js'></script>
<style>
  html, body {{ margin:0; padding:0; width:100%; height:100%; background:{bgCss}; overflow:hidden; font-family:Segoe UI, sans-serif; color:{textCss}; }}
  model-viewer {{ width:100%; height:100%; background:transparent; }}
  .loader {{ position:fixed; inset:0; background:{loaderBg}; display:flex; flex-direction:column; align-items:center; justify-content:center; gap:10px; z-index:20; transition:opacity .18s; }}
  .loader.hide {{ opacity:0; pointer-events:none; }}
  .bar {{ width:220px; height:6px; border-radius:99px; background:{barBg}; overflow:hidden; border:1px solid {barBd}; }}
  .fill {{ height:100%; width:0%; background:linear-gradient(90deg,#e8631a,#fb923c); transition:width .1s; }}
  .tabs {{ position:fixed; bottom:10px; left:50%; transform:translateX(-50%); display:flex; gap:6px; background:{tabsBg}; border:1px solid {tabsBd}; border-radius:8px; padding:4px; z-index:15; max-width:94%; overflow-x:auto; }}
  .pill {{ border:1px solid transparent; background:transparent; color:{pillColor}; font-size:11.5px; font-weight:600; padding:4px 10px; border-radius:5px; cursor:pointer; white-space:nowrap; }}
  .pill.active {{ background:{pillActBg}; border-color:{pillActBd}; color:{pillActFg}; }}
  .fs-btn {{ position:fixed; top:10px; right:10px; z-index:25; background:{fsBg}; border:1px solid {fsBd}; color:{fsFg}; font-size:11.5px; font-weight:600; padding:6px 11px; border-radius:6px; cursor:pointer; backdrop-filter:blur(6px); transition:border-color .15s, background .15s; }}
  .fs-btn:hover {{ background:{fsHovBg}; border-color:#f97316; color:{textCss}; }}
</style>
</head>
<body>
  <model-viewer id='mv' camera-controls auto-rotate environment-image='neutral' shadow-intensity='0.85' exposure='1.15'><div slot='progress-bar'></div></model-viewer>
  <button id='fsBtn' class='fs-btn' type='button'>Fullscreen</button>
  <div id='loader' class='loader'><div id='lbl' style='font-size:12.5px'>Loading model… <b id='pct' style='color:{pctColor}'>0%</b></div><div class='bar'><div id='fill' class='fill'></div></div></div>
  <div id='tabs' class='tabs' style='display:none'></div>
  <script>
    const MODELS = {modelsJson};
    const mv = document.getElementById('mv');
    const fsBtn = document.getElementById('fsBtn');
    if (fsBtn) fsBtn.onclick = () => {{ if (window.chrome && window.chrome.webview) window.chrome.webview.postMessage('toggle-fullscreen'); }};
    const loader = document.getElementById('loader');
    const fill = document.getElementById('fill');
    const pct = document.getElementById('pct');
    const tabs = document.getElementById('tabs');
    let cur = '';
    function load(u, name) {{
      cur = u;
      fill.style.width = '0%'; pct.textContent = '0%';
      loader.classList.remove('hide');
      mv.removeAttribute('src');
      requestAnimationFrame(() => {{ if (cur === u) mv.setAttribute('src', u); }});
    }}
    mv.addEventListener('progress', e => {{
      const p = Math.round(Math.min(1, Math.max(0, (e.detail && e.detail.totalProgress) || 0)) * 100);
      pct.textContent = p + '%'; fill.style.width = p + '%';
    }});
    mv.addEventListener('load', () => {{ pct.textContent = '100%'; fill.style.width = '100%'; setTimeout(() => loader.classList.add('hide'), 120); }});
    if (MODELS.length > 1) {{
      tabs.style.display = 'flex';
      MODELS.forEach((m, i) => {{
        const b = document.createElement('button');
        b.className = 'pill' + (i === 0 ? ' active' : '');
        b.textContent = m.name;
        b.onclick = () => {{ document.querySelectorAll('.pill').forEach(x => x.classList.remove('active')); b.classList.add('active'); load(m.url, m.name); }};
        tabs.appendChild(b);
      }});
    }}
    if (MODELS.length) load(MODELS[0].url, MODELS[0].name);
  </script>
</body>
</html>";
        }

        private static BitmapImage CreateCachedBitmap(string url, int decodeWidth)
        {
            if (string.IsNullOrWhiteSpace(url)) return null;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ||
                !uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
                return null;
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = uri;
                bmp.DecodePixelWidth = decodeWidth;
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
                if (bmp.CanFreeze) bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        private static readonly System.Net.Http.HttpClient MediaHttp = CreateMediaHttp();
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, BitmapImage> GlobalImageCache = new(StringComparer.OrdinalIgnoreCase);

        private static System.Net.Http.HttpClient CreateMediaHttp()
        {
            var c = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("NOHub/2.0");
            return c;
        }

        private async System.Threading.Tasks.Task<BitmapImage> LoadBitmapAsync(string url, int decodeWidth)
        {
            if (!IsSafeHttps(url)) return null;
            string cacheKey = $"{decodeWidth}|{url}";
            if (GlobalImageCache.TryGetValue(cacheKey, out var cached))
                return cached;
            try
            {
                byte[] bytes = await MediaHttp.GetByteArrayAsync(url);
                if (bytes == null || bytes.Length < 16) return null;
                var bmp = new BitmapImage();
                using var ms = new System.IO.MemoryStream(bytes);
                bmp.BeginInit();
                bmp.StreamSource = ms;
                bmp.DecodePixelWidth = decodeWidth;
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bmp.EndInit();
                if (bmp.CanFreeze) bmp.Freeze();
                if (GlobalImageCache.Count < 160)
                    GlobalImageCache.TryAdd(cacheKey, bmp);
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        private void MainScreenshot_Click(object sender, MouseButtonEventArgs e) => OpenScreenshotLightbox(currentShotIdx);
        private void ExpandShot_Click(object sender, RoutedEventArgs e) => OpenScreenshotLightbox(currentShotIdx);

        private void OpenScreenshotLightbox(int startIdx)
        {
            if (screenshots.Count == 0) return;
            int idx = (startIdx + screenshots.Count) % screenshots.Count;

            var lb = new Window
            {
                Owner = this,
                Title = "Screenshot Preview",
                WindowStyle = WindowStyle.None,
                WindowState = WindowState.Maximized,
                ResizeMode = ResizeMode.NoResize,
                AllowsTransparency = true,
                Background = new SolidColorBrush(Color.FromArgb(0xEC, 0x0A, 0x0C, 0x0F)),
                Topmost = true
            };

            var img = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var scale = new ScaleTransform(1, 1);
            var pan = new TranslateTransform(0, 0);
            var tg = new TransformGroup();
            tg.Children.Add(scale);
            tg.Children.Add(pan);
            img.RenderTransformOrigin = new Point(0.5, 0.5);
            img.RenderTransform = tg;

            bool dragging = false;
            Point dragStart = default;
            double panStartX = 0, panStartY = 0;

            void ResetZoom() { scale.ScaleX = 1; scale.ScaleY = 1; pan.X = 0; pan.Y = 0; }

            async void LoadLbShot(int i)
            {
                idx = (i + screenshots.Count) % screenshots.Count;
                ResetZoom();
                if (shotCache[idx] != null) img.Source = shotCache[idx];
                var hi = await LoadBitmapAsync(screenshots[idx], 1920);
                if (hi != null) img.Source = hi;
            }

            var grid = new Grid { ClipToBounds = true };
            grid.Children.Add(img);

            grid.MouseWheel += (_, e) =>
            {
                double next = Math.Clamp(scale.ScaleX + (e.Delta > 0 ? 0.25 : -0.25), 1.0, 5.0);
                scale.ScaleX = next;
                scale.ScaleY = next;
                if (next <= 1.01) { pan.X = 0; pan.Y = 0; }
            };
            grid.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount == 2) { ResetZoom(); return; }
                if (scale.ScaleX > 1.01)
                {
                    dragging = true;
                    dragStart = e.GetPosition(grid);
                    panStartX = pan.X;
                    panStartY = pan.Y;
                    grid.CaptureMouse();
                }
            };
            grid.MouseMove += (_, e) =>
            {
                if (!dragging) return;
                var cur = e.GetPosition(grid);
                pan.X = panStartX + (cur.X - dragStart.X);
                pan.Y = panStartY + (cur.Y - dragStart.Y);
            };
            grid.MouseLeftButtonUp += (_, _) =>
            {
                if (!dragging) return;
                dragging = false;
                grid.ReleaseMouseCapture();
            };

            var closeBtn = new Button
            {
                Content = "✕",
                Width = 38, Height = 38, FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 18, 18, 0),
                Style = (Style)FindResource("SecondaryBtn")
            };
            closeBtn.Click += (_, _) => lb.Close();
            grid.Children.Add(closeBtn);

            if (screenshots.Count > 1)
            {
                var prevBtn = new Button { Content = "‹", Width = 42, Height = 56, FontSize = 24, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0), Style = (Style)FindResource("SecondaryBtn") };
                prevBtn.Click += (_, _) => LoadLbShot(idx - 1);
                var nextBtn = new Button { Content = "›", Width = 42, Height = 56, FontSize = 24, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0), Style = (Style)FindResource("SecondaryBtn") };
                nextBtn.Click += (_, _) => LoadLbShot(idx + 1);
                grid.Children.Add(prevBtn);
                grid.Children.Add(nextBtn);
            }

            lb.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) lb.Close();
                else if (e.Key == Key.Left && screenshots.Count > 1) LoadLbShot(idx - 1);
                else if (e.Key == Key.Right && screenshots.Count > 1) LoadLbShot(idx + 1);
            };

            lb.Content = grid;
            LoadLbShot(idx);
            lb.ShowDialog();
        }

        private async System.Threading.Tasks.Task LoadIconAsync(string url)
        {
            var bmp = await LoadBitmapAsync(url, 180);
            if (bmp == null || IsClosing) return;
            await Dispatcher.InvokeAsync(() =>
            {
                if (IsClosing) return;
                IconImgBrush.ImageSource = bmp;
                IconImgLayer.Visibility = Visibility.Visible;
            });
        }

        private async void ShowShot(int idx)
        {
            if (screenshots.Count == 0 || IsClosing) return;
            currentShotIdx = (idx + screenshots.Count) % screenshots.Count;
            int targetIdx = currentShotIdx;

            for (int i = 0; i < ThumbStrip.Children.Count; i++)
            {
                if (ThumbStrip.Children[i] is Border tb)
                {
                    tb.BorderBrush = i == currentShotIdx
                        ? new SolidColorBrush(Color.FromRgb(0xF3, 0xF4, 0xF6))
                        : (Brush)FindResource("BorderHairline");
                    tb.Opacity = i == currentShotIdx ? 1.0 : 0.65;
                }
            }

            if (shotCache[targetIdx] != null)
            {
                MainScreenshotImg.Source = shotCache[targetIdx];
                return;
            }

            MainScreenshotImg.Source = null;
            var bmp = await LoadBitmapAsync(screenshots[targetIdx], 960);
            if (IsClosing) return;
            if (bmp != null)
            {
                shotCache[targetIdx] = bmp;
                if (currentShotIdx == targetIdx)
                    MainScreenshotImg.Source = bmp;
            }
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            IsClosing = true;
            base.OnClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            if (cardVm != null)
                cardVm.PropertyChanged -= CardVm_PropertyChanged;
            if (hwndSource != null)
            {
                hwndSource.RemoveHook(WndProc);
                hwndSource = null;
            }
            try { Preview3dWebView?.Dispose(); } catch { }
            MainScreenshotImg.Source = null;
            IconImgBrush.ImageSource = null;
            ThumbStrip.Children.Clear();
            VersionsList.Children.Clear();
            DepsList.Children.Clear();
            ConflictsList.Children.Clear();
            latestVersionInstallBtn = null;
            shotCache = Array.Empty<BitmapImage>();
            base.OnClosed(e);
        }

        private void PrevShot_Click(object sender, RoutedEventArgs e) => ShowShot(currentShotIdx - 1);
        private void NextShot_Click(object sender, RoutedEventArgs e) => ShowShot(currentShotIdx + 1);

        private static TextBlock BuildPrettyDepText(string dep)
        {
            string s = (dep ?? "").Trim();
            int at = s.IndexOf('@');
            string rawName = at >= 0 ? s[..at] : s;
            string ver = at >= 0 ? s[(at + 1)..] : "";
            string displayName = rawName.ToLowerInvariant() switch
            {
                "bepinex" => "BepInEx",
                "blueprinter" => "Blueprinter",
                _ => rawName
            };

            var tb = new TextBlock
            {
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            tb.Inlines.Add(new Run(displayName) { FontWeight = FontWeights.SemiBold, Foreground = (Brush)Application.Current.FindResource("TextPrimary") });
            if (!string.IsNullOrEmpty(ver))
                tb.Inlines.Add(new Run(" " + ver) { Foreground = (Brush)Application.Current.FindResource("TextMuted") });
            return tb;
        }

        private async Task EnrichVersionsFromGitHubAsync()
        {
            if (record?.Mod?.Versions == null || record.Mod.Versions.Count == 0) return;

            string owner = "", repo = "";
            foreach (var v in record.Mod.Versions.Values)
            {
                var m = System.Text.RegularExpressions.Regex.Match(
                    v?.DownloadUrl ?? "",
                    @"^https://github\.com/([^/]+)/([^/]+)/releases/download/",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    owner = m.Groups[1].Value;
                    repo = m.Groups[2].Value;
                    break;
                }
            }
            if (string.IsNullOrEmpty(owner) || string.IsNullOrEmpty(repo)) return;

            string repoKey = $"{owner}/{repo}".ToLowerInvariant();
            isLoadingChangelogs = true;

            try
            {
                if (!ReleaseMetaCache.TryGetValue(repoKey, out var metaByTag))
                {
                    metaByTag = new Dictionary<string, (string Body, long SizeBytes, string PublishedAt, bool Prerelease)>(StringComparer.OrdinalIgnoreCase);
                    string json = await GhMetaHttp.GetStringAsync($"https://api.github.com/repos/{owner}/{repo}/releases?per_page=30");
                    using var doc = System.Text.Json.JsonDocument.Parse(json);
                    if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array)
                    {
                        foreach (var rel in doc.RootElement.EnumerateArray())
                        {
                            string tag = rel.TryGetProperty("tag_name", out var tEl) ? tEl.GetString() ?? "" : "";
                            if (string.IsNullOrWhiteSpace(tag)) continue;
                            string body = rel.TryGetProperty("body", out var bEl) ? bEl.GetString() ?? "" : "";
                            string pub = rel.TryGetProperty("published_at", out var pEl) ? pEl.GetString() ?? "" : "";
                            bool pre = rel.TryGetProperty("prerelease", out var prEl) && prEl.ValueKind == System.Text.Json.JsonValueKind.True;
                            long size = 0;
                            if (rel.TryGetProperty("assets", out var aEl) && aEl.ValueKind == System.Text.Json.JsonValueKind.Array)
                            {
                                foreach (var asset in aEl.EnumerateArray())
                                {
                                    string an = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
                                    long sz = asset.TryGetProperty("size", out var sEl) ? sEl.GetInt64() : 0;
                                    if (an.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                                        an.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                                        an.EndsWith(".nobp", StringComparison.OrdinalIgnoreCase) ||
                                        an.EndsWith(".7z", StringComparison.OrdinalIgnoreCase) ||
                                        an.EndsWith(".rar", StringComparison.OrdinalIgnoreCase))
                                    {
                                        metaByTag[$"{tag}|{an}"] = (body, sz, pub, pre);
                                        if (size == 0) size = sz;
                                    }
                                }
                            }
                            metaByTag[tag] = (body, size, pub, pre);
                            string trimmed = tag.TrimStart('v', 'V');
                            if (!metaByTag.ContainsKey(trimmed))
                                metaByTag[trimmed] = (body, size, pub, pre);
                        }
                    }
                    ReleaseMetaCache[repoKey] = metaByTag;
                }

                bool updated = false;
                foreach (var (verKey, vo) in record.Mod.Versions)
                {
                    if (vo == null) continue;
                    string tag = "", assetName = "";
                    var m = System.Text.RegularExpressions.Regex.Match(
                        vo.DownloadUrl ?? "",
                        @"/releases/download/([^/]+)/([^/?#]+)",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (m.Success)
                    {
                        tag = Uri.UnescapeDataString(m.Groups[1].Value);
                        assetName = Uri.UnescapeDataString(m.Groups[2].Value);
                    }

                    (string Body, long SizeBytes, string PublishedAt, bool Prerelease) info = default;
                    bool matched = (!string.IsNullOrEmpty(tag) && !string.IsNullOrEmpty(assetName) && metaByTag.TryGetValue($"{tag}|{assetName}", out info))
                                   || (!string.IsNullOrEmpty(tag) && metaByTag.TryGetValue(tag, out info))
                                   || metaByTag.TryGetValue(verKey, out info)
                                   || metaByTag.TryGetValue($"v{verKey}", out info);
                    if (!matched) continue;

                    if (string.IsNullOrWhiteSpace(vo.Changelog) && !string.IsNullOrWhiteSpace(info.Body))
                    {
                        vo.Changelog = info.Body.Trim();
                        updated = true;
                    }
                    if (vo.SizeBytes <= 0 && info.SizeBytes > 0)
                    {
                        vo.SizeBytes = info.SizeBytes;
                        updated = true;
                    }
                    if (string.IsNullOrWhiteSpace(vo.PublishedAt) && !string.IsNullOrWhiteSpace(info.PublishedAt))
                    {
                        vo.PublishedAt = info.PublishedAt;
                        updated = true;
                    }
                    if (info.Prerelease && !vo.IsPrerelease)
                    {
                        vo.IsPrerelease = true;
                        updated = true;
                    }
                }

                isLoadingChangelogs = false;
                if (IsClosing) return;

                string newPreferred = ModInstallService.GetPreferredStableVersion(record.Mod);
                if (!string.IsNullOrEmpty(newPreferred))
                    latestVersion = newPreferred;

                if (updated || metaByTag.Count > 0)
                {
                    Dispatcher.Invoke(() =>
                    {
                        if (!IsClosing) RefreshState();
                    });
                }
            }
            catch
            {
                isLoadingChangelogs = false;
            }
        }

        private void RefreshState()
        {
            if (isBusy) return;
            var manifest = ModInstallService.LoadInstalled();
            var (isInstalled, hasUpdate, instVer) = ModInstallService.GetInstallState(record.ModId, record.Mod, latestVersion, manifest, gameDir);

            bool isLatestInstalled = isInstalled && !hasUpdate && (record.Mod.IsCore || string.Equals(instVer, latestVersion, StringComparison.OrdinalIgnoreCase));
            FolderBtn.Visibility = isInstalled ? Visibility.Visible : Visibility.Collapsed;
            DeleteBtn.Visibility = isInstalled ? Visibility.Visible : Visibility.Collapsed;
            EnableToggle.Visibility = isInstalled ? Visibility.Visible : Visibility.Collapsed;
            if (isInstalled)
            {
                EnableToggle.IsChecked = record.Mod.IsCore
                    ? ModInstallService.IsCoreEnabled(record.Mod.CoreType, gameDir)
                    : (!manifest.Mods.TryGetValue(record.ModId, out var entry) || entry.IsEnabled);
            }

            if (isLatestInstalled)
            {
                InstallBtn.Content = "✓ Installed";
                InstallBtn.Style = (Style)FindResource("InstalledBtn");
                InstallBtn.IsEnabled = false;
            }
            else if (isInstalled && hasUpdate)
            {
                InstallBtn.Content = "↑ Update Latest";
                InstallBtn.Style = (Style)FindResource("UpdateBtn");
                InstallBtn.IsEnabled = true;
            }
            else
            {
                InstallBtn.Content = "Install Latest";
                InstallBtn.Style = (Style)FindResource("PrimaryBtn");
                InstallBtn.IsEnabled = !string.IsNullOrEmpty(latestVersion);
            }

            DepsList.Children.Clear();
            ConflictsList.Children.Clear();

            if (!string.IsNullOrEmpty(latestVersion) && record.Mod.Versions.TryGetValue(latestVersion, out var v))
            {
                currentFullHash = v.Sha256 ?? "";
                currentGitHubUrl = ModInstallService.GetGitHubRepoOrReleaseUrl(v);
                GitHubBtn.Visibility = !string.IsNullOrEmpty(currentGitHubUrl) ? Visibility.Visible : Visibility.Collapsed;

                InfoSource.Text = string.IsNullOrWhiteSpace(record.SourceName)
                    ? (record.IsOfficial ? "NOHub Official" : "Community")
                    : record.SourceName;
                InfoSource.Foreground = (Brush)FindResource(record.IsOfficial ? "AccentGreen" : "TextPrimary");
                InfoCompat.Text = $"Nuclear Option {v.GameVersion}";
                InfoSize.Text = FormatBytes(v.SizeBytes);
                InfoCategory.Text = record.Mod.Category;
                InfoHashShort.Text = currentFullHash.Length >= 16
                    ? $"{currentFullHash[..8]}…{currentFullHash[^5..]}"
                    : (string.IsNullOrEmpty(currentFullHash) ? "—" : currentFullHash);
                InfoUpdated.Text = FormatDate(string.IsNullOrWhiteSpace(record.Mod.UpdatedAt) ? v.PublishedAt : record.Mod.UpdatedAt);

                if (v.Dependencies != null && v.Dependencies.Count > 0)
                {
                    foreach (string dep in v.Dependencies)
                    {
                        string low = dep.ToLowerInvariant();
                        bool ok = low.StartsWith("bepinex") ? ModInstallService.HasBepInEx(gameDir)
                                : low.StartsWith("blueprinter") ? ModInstallService.HasBlueprinter(gameDir)
                                : manifest.Mods.ContainsKey(low.Split('@')[0]);

                        var dp = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                        var pill = new Border
                        {
                            Background = new SolidColorBrush(ok ? Color.FromArgb(0x20, 0x34, 0xD3, 0x99) : Color.FromArgb(0x20, 0xF5, 0x9E, 0x0B)),
                            BorderBrush = new SolidColorBrush(ok ? Color.FromArgb(0x50, 0x34, 0xD3, 0x99) : Color.FromArgb(0x55, 0xF5, 0x9E, 0x0B)),
                            BorderThickness = new Thickness(1),
                            CornerRadius = new CornerRadius(5),
                            Padding = new Thickness(7, 2, 7, 2),
                            VerticalAlignment = VerticalAlignment.Center,
                            Child = new TextBlock
                            {
                                Text = ok ? "✓ Installed" : "Missing",
                                FontSize = 10,
                                FontWeight = FontWeights.SemiBold,
                                Foreground = (Brush)FindResource(ok ? "AccentGreen" : "AccentAmber"),
                                VerticalAlignment = VerticalAlignment.Center
                            }
                        };
                        DockPanel.SetDock(pill, Dock.Right);
                        dp.Children.Add(pill);
                        dp.Children.Add(BuildPrettyDepText(dep));
                        DepsList.Children.Add(dp);
                    }
                }
                else
                {
                    DepsList.Children.Add(new TextBlock { Text = "None required", FontSize = 12, Foreground = (Brush)FindResource("TextMuted") });
                }

                if (v.Conflicts != null && v.Conflicts.Count > 0)
                {
                    ConflictsPanel.Visibility = Visibility.Visible;
                    var activeConflicts = ModInstallService.GetActiveConflicts(v, gameDir);
                    foreach (string c in v.Conflicts)
                    {
                        bool active = activeConflicts.Any(a => a.Equals(c, StringComparison.OrdinalIgnoreCase));
                        ConflictsList.Children.Add(new TextBlock
                        {
                            Text = active ? $"• {c} (INSTALLED — conflict!)" : $"• {c}",
                            FontSize = 12,
                            FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                            Foreground = (Brush)FindResource(active ? "DangerRed" : "TextSecondary"),
                            Margin = new Thickness(0, 1, 0, 1)
                        });
                    }
                }
                else
                {
                    ConflictsPanel.Visibility = Visibility.Collapsed;
                }
            }

            RenderVersionsTab(manifest);
        }

        private void RenderVersionsTab(InstalledManifest manifest)
        {
            VersionsList.Children.Clear();
            latestVersionInstallBtn = null;
            if (sortedVersions.Count == 0)
            {
                VersionsList.Children.Add(new TextBlock { Text = "No releases published yet.", FontSize = 12.5, Foreground = (Brush)FindResource("TextMuted") });
                return;
            }

            for (int i = 0; i < sortedVersions.Count; i++)
            {
                string verKey = sortedVersions[i];
                if (!record.Mod.Versions.TryGetValue(verKey, out var vo)) continue;
                bool isLatest = string.Equals(verKey, latestVersion, StringComparison.OrdinalIgnoreCase);
                bool isPre = vo.IsPrerelease;
                var (isInst, hasUpd, instVer) = ModInstallService.GetInstallState(record.ModId, record.Mod, verKey, manifest, gameDir);
                bool isExactInst = isInst && !hasUpd && (record.Mod.IsCore || string.Equals(instVer, verKey, StringComparison.OrdinalIgnoreCase));

                var card = new Border
                {
                    Background = (Brush)FindResource("SurfaceSubtle"),
                    BorderBrush = isLatest
                        ? (Brush)FindResource("InstalledBadgeBorder")
                        : (Brush)FindResource("BorderHairline"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(14, 12, 14, 12),
                    Margin = new Thickness(0, 0, 0, 10)
                };

                var stack = new StackPanel();
                var head = new DockPanel();

                var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                string ghUrl = ModInstallService.GetGitHubRepoOrReleaseUrl(vo);
                if (!string.IsNullOrEmpty(ghUrl))
                {
                    var ghBtn = new Button
                    {
                        Content = "GitHub",
                        Style = (Style)FindResource("FolderPillBtn"),
                        Height = 28,
                        Padding = new Thickness(10, 0, 10, 0),
                        FontSize = 11.5,
                        Margin = new Thickness(0, 0, 6, 0)
                    };
                    ghBtn.Click += (_, _) => OpenUrl(ghUrl);
                    actions.Children.Add(ghBtn);
                }

                var verInstallBtn = new Button
                {
                    Content = isExactInst ? "✓ Installed" : "Install",
                    Style = (Style)FindResource(isExactInst ? "InstalledBtn" : "PrimaryBtn"),
                    Height = 28,
                    MinWidth = 78,
                    Padding = new Thickness(12, 0, 12, 0),
                    FontSize = 11.5,
                    IsEnabled = !isExactInst && !isBusy
                };
                if (isLatest) latestVersionInstallBtn = verInstallBtn;
                string capturedVer = verKey;
                verInstallBtn.Click += async (_, _) => await InstallVersionAsync(capturedVer, verInstallBtn);
                actions.Children.Add(verInstallBtn);
                DockPanel.SetDock(actions, Dock.Right);
                head.Children.Add(actions);

                var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                left.Children.Add(new TextBlock
                {
                    Text = $"v{verKey}",
                    FontSize = 14.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = (Brush)FindResource("TextPrimary"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 0)
                });
                if (isLatest)
                {
                    left.Children.Add(new Border
                    {
                        Background = (Brush)FindResource("InstalledBadgeBg"),
                        BorderBrush = (Brush)FindResource("InstalledBadgeBorder"),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(6, 1, 6, 1),
                        Margin = new Thickness(0, 0, 6, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock { Text = isPre ? "Latest (Pre-release)" : "Latest", FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("InstalledBadgeFg") }
                    });
                }
                else if (isPre)
                {
                    left.Children.Add(new Border
                    {
                        Background = (Brush)FindResource("AmberBadgeBg"),
                        BorderBrush = (Brush)FindResource("AmberBadgeBorder"),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(6, 1, 6, 1),
                        Margin = new Thickness(0, 0, 6, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock { Text = "Pre-release", FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("AmberBadgeFg") }
                    });
                }
                bool isVerVerified = vo.Verified || !string.IsNullOrWhiteSpace(vo.Signature);
                if (isVerVerified)
                {
                    bool isBinaryOnly = string.Equals(vo.VerificationTier, "binary_only", StringComparison.OrdinalIgnoreCase)
                                        || vo.SourceVerified == false;
                    bool isOffVer = record.IsOfficial && !string.IsNullOrWhiteSpace(vo.Signature);
                    Brush bg = isBinaryOnly
                        ? (Brush)FindResource("AmberBadgeBg")
                        : (isOffVer ? (Brush)FindResource("InstalledBadgeBg") : new SolidColorBrush(Color.FromArgb(0x24, 0x38, 0xBD, 0xF8)));
                    Brush bd = isBinaryOnly
                        ? (Brush)FindResource("AmberBadgeBorder")
                        : (isOffVer ? (Brush)FindResource("InstalledBadgeBorder") : new SolidColorBrush(Color.FromArgb(0x70, 0x38, 0xBD, 0xF8)));
                    Brush fg = isBinaryOnly
                        ? (Brush)FindResource("AmberBadgeFg")
                        : (isOffVer ? (Brush)FindResource("InstalledBadgeFg") : new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8)));
                    string lbl = isBinaryOnly ? "Verified (No Source)" : "Verified";
                    string tip = isBinaryOnly
                        ? "Binary scanned & clean — no source code provided in repository"
                        : (isOffVer ? "NOHub Official — Source & Binary Verified" : "Verified by NOHub Scanner");
                    left.Children.Add(new Border
                    {
                        Background = bg,
                        BorderBrush = bd,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(6, 1, 6, 1),
                        Margin = new Thickness(0, 0, 6, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        ToolTip = tip,
                        Child = new TextBlock
                        {
                            Text = lbl,
                            FontSize = 10,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = fg
                        }
                    });
                }
                left.Children.Add(new Border
                {
                    Background = (Brush)FindResource("ControlBg"),
                    BorderBrush = (Brush)FindResource("BorderHairline"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = $"NO {vo.GameVersion}", FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("TextSecondary") }
                });
                var metaParts = new List<string>();
                if (vo.SizeBytes > 0) metaParts.Add(FormatBytes(vo.SizeBytes));
                string dStr = FormatDate(vo.PublishedAt);
                if (!string.IsNullOrEmpty(dStr) && dStr != "—") metaParts.Add(dStr);
                if (metaParts.Count > 0)
                {
                    left.Children.Add(new TextBlock
                    {
                        Text = string.Join(" · ", metaParts),
                        FontSize = 11,
                        Foreground = (Brush)FindResource("TextMuted"),
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
                head.Children.Add(left);
                stack.Children.Add(head);

                string changelog = string.IsNullOrWhiteSpace(vo.Changelog)
                    ? (isLoadingChangelogs ? "Loading changelog from GitHub…" : "No changelog provided.")
                    : vo.Changelog.Trim();
                stack.Children.Add(new Border
                {
                    BorderBrush = (Brush)FindResource("BorderHairline"),
                    BorderThickness = new Thickness(0, 1, 0, 0),
                    Margin = new Thickness(0, 9, 0, 0),
                    Padding = new Thickness(0, 8, 0, 0),
                    Child = new TextBlock
                    {
                        Text = changelog,
                        FontSize = 12,
                        Foreground = (Brush)FindResource("TextSecondary"),
                        TextWrapping = TextWrapping.Wrap,
                        LineHeight = 18
                    }
                });

                string sha = vo.Sha256 ?? "";
                string shaShort = sha.Length >= 16 ? $"{sha[..8]}…{sha[^5..]}" : (string.IsNullOrEmpty(sha) ? "—" : sha);
                var foot = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                foot.Children.Add(new TextBlock { Text = "SHA-256: ", FontSize = 11, Foreground = (Brush)FindResource("TextMuted"), VerticalAlignment = VerticalAlignment.Center });
                foot.Children.Add(new TextBlock { Text = shaShort, FontSize = 11, FontFamily = new FontFamily("Consolas"), Foreground = (Brush)FindResource("InstalledBadgeFg"), VerticalAlignment = VerticalAlignment.Center });
                if (!string.IsNullOrEmpty(sha))
                {
                    var cp = new Button
                    {
                        Content = "Copy",
                        Style = (Style)FindResource("FolderPillBtn"),
                        Height = 20,
                        Padding = new Thickness(7, 0, 7, 0),
                        FontSize = 10,
                        Margin = new Thickness(8, 0, 0, 0)
                    };
                    cp.Click += (_, _) =>
                    {
                        try { Clipboard.SetText(sha); cp.Content = "Copied"; } catch { }
                    };
                    foot.Children.Add(cp);
                }
                stack.Children.Add(foot);

                card.Child = stack;
                VersionsList.Children.Add(card);
            }
        }

        private async void InstallLatest_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(latestVersion)) return;
            await InstallVersionAsync(latestVersion, InstallBtn);
        }

        private async Task InstallVersionAsync(string verKey, Button activeBtn)
        {
            if (isBusy) return;
            if (string.IsNullOrEmpty(verKey) || !record.Mod.Versions.TryGetValue(verKey, out var ver)) return;

            bool isTargetLatest = string.Equals(verKey, latestVersion, StringComparison.OrdinalIgnoreCase);

            void SetAllProgress(string label)
            {
                if (activeBtn != null) activeBtn.Content = label;
                if (isTargetLatest)
                {
                    InstallBtn.Content = label;
                    if (latestVersionInstallBtn != null && latestVersionInstallBtn != activeBtn)
                        latestVersionInstallBtn.Content = label;
                }
                onInstallProgress?.Invoke(record.ModId, true, label);
            }

            isBusy = true;
            InstallBtn.IsEnabled = false;
            if (isTargetLatest && latestVersionInstallBtn != null)
            {
                latestVersionInstallBtn.IsEnabled = false;
                latestVersionInstallBtn.Style = (Style)FindResource("PrimaryBtn");
            }
            if (activeBtn != null)
            {
                activeBtn.IsEnabled = false;
                activeBtn.Style = (Style)FindResource("PrimaryBtn");
            }
            SetAllProgress("0%");

            try
            {
                var progress = new Progress<(int Percent, string Label)>(p => SetAllProgress(p.Label));
                bool skipGuard = true;
                if (!record.Mod.IsCore)
                {
                    var missingDeps = ModInstallService.GetMissingCoreDependencies(ver, gameDir);
                    foreach (string depId in missingDeps)
                    {
                        var depRec = allMods?.FirstOrDefault(m => string.Equals(m.ModId, depId, StringComparison.OrdinalIgnoreCase));
                        if (depRec == null) continue;
                        string depVerKey = depRec.Mod.Versions.Keys.OrderByDescending(v => v, Comparer<string>.Create(ModInstallService.CompareVersions)).FirstOrDefault();
                        if (depVerKey == null) continue;
                        var depProg = new Progress<(int Percent, string Label)>(p => SetAllProgress($"{depRec.Mod.Name} {p.Label}"));
                        await ModInstallService.InstallFromRegistryAsync(depRec.ModId, depRec.Mod, depVerKey, depRec.Mod.Versions[depVerKey], gameDir, depProg, isOfficialSource: depRec.IsOfficial, skipSecurityScan: skipGuard);
                    }
                }

                var res = await ModInstallService.InstallFromRegistryAsync(record.ModId, record.Mod, verKey, ver, gameDir, progress, isOfficialSource: record.IsOfficial, skipSecurityScan: skipGuard);
                if (!res.Success && res.Report != null && res.Report.Violations.Count > 0)
                {
                    var dlg = new ScanResultDialog(res.Message, res.Report, allowSkip: res.CanOverrideSecurityBlock) { Owner = this };
                    dlg.ShowDialog();
                    if (dlg.UserChoseSkip)
                        await ModInstallService.InstallFromRegistryAsync(record.ModId, record.Mod, verKey, ver, gameDir, progress, isOfficialSource: record.IsOfficial, skipSecurityScan: true);
                }
                onStateChanged?.Invoke();
            }
            finally
            {
                isBusy = false;
                onInstallProgress?.Invoke(record.ModId, false, "");
                RefreshState();
                onStateChanged?.Invoke();
            }
        }

        private void GitHub_Click(object sender, RoutedEventArgs e) => OpenUrl(currentGitHubUrl);

        private static void OpenUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            try { Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true }); } catch { }
        }

        private void CopyHash_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(currentFullHash)) return;
            try
            {
                Clipboard.SetText(currentFullHash);
                CopyHashBtn.ToolTip = "Copied!";
                CopyHashIcon.Opacity = 0.55;
            }
            catch { }
        }

        private void EnableToggle_Click(object sender, RoutedEventArgs e)
        {
            if (record.Mod.IsCore)
                ModInstallService.SetCoreEnabled(record.Mod.CoreType, EnableToggle.IsChecked == true, gameDir);
            else
                ModInstallService.SetEnabled(record.ModId, EnableToggle.IsChecked == true, gameDir);
            onStateChanged?.Invoke();
        }

        private void Folder_Click(object sender, RoutedEventArgs e)
        {
            ModInstallService.OpenModFolder(record.ModId, record.Mod, ModInstallService.LoadInstalled(), gameDir);
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (record.Mod.IsCore)
                ModInstallService.UninstallCore(record.Mod.CoreType, gameDir);
            else
                ModInstallService.Uninstall(record.ModId, gameDir);

            onStateChanged?.Invoke();
            RefreshState();
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            if (IsClosing) return;
            IsClosing = true;
            try { Close(); } catch { }
        }

        private static string FormatBytes(long b) =>
            b >= 1_048_576 ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.0} MB", b / 1_048_576.0) :
            b >= 1024 ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0} KB", b / 1024.0) :
            $"{b} B";

        private static string FormatDate(string iso) =>
            DateTimeOffset.TryParse(iso, out var dt) ? dt.ToLocalTime().ToString("yyyy-MM-dd") : "—";

        private static bool IsSafeHttps(string url) =>
            !string.IsNullOrWhiteSpace(url) && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
    }
}
