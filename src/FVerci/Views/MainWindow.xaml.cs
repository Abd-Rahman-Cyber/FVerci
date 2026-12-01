using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using CommunityToolkit.Mvvm.Input;
using SkiaSharp;
using SkiaSharp.Views.Windows;
using Verci.Core;
using Verci.Models;
using Verci.Renderers;
using WinRT.Interop;

namespace Verci.Views;

public sealed partial class MainWindow : Window
{
    private const int RemovedMoneyStyleValue = 12;
    private const int RemovedWebStyleValue = 3;
    private const int RemovedNotificationsStyleValue = 14;
    private readonly AppCoordinator _coordinator;
    private readonly DispatcherTimer _previewTimer;
    private AppWindow? _appWindow;
    private System.Drawing.Icon? _trayIconImage;
    private bool _allowClose;
    private bool _suppressUiEvents = true;
    private int _currentNavIndex = -1;
    private string _statusPlayerName = "Spotify";
    // The carousel previews a style independently from the style applied to the
    // lyric overlay. The reference keeps the gallery's Selected badge in place
    // while the hero carousel is browsed.
    private int _browsedStyleIndex = Array.FindIndex(StyleCatalog, item => item.Style == VisualStyle.Ship);
    private VisualStyle? _previousBrowsedStyle;
    private double _styleTransitionStartSec = -10.0;

    private static readonly (VisualStyle Style, string Title, string Desc)[] StyleCatalog =
    [
        (VisualStyle.Ship, "Ship", "Words land one by one on a wall that drifts in 3D."),
        (VisualStyle.Fisheye, "Fisheye", "A tight stack of three words, bulging through a lens."),
        (VisualStyle.Visual, "Visual", "A centred stack, with an icon for every word that has one."),
        (VisualStyle.FisheyeVisual, "Fisheye Visual", "Fisheye, with icons beside the words that have one."),
        (VisualStyle.Codestyle, "Codestyle", "The lyric typed out as code, under a blinking red cursor."),
        (VisualStyle.CodestyleVisual, "Codestyle Visual", "Codestyle, with icons beside the words that have one."),
        (VisualStyle.Branches, "Branches", "A line draws itself, and each word lights a node on it."),
        (VisualStyle.Constellation, "Constellation", "Each line traced as a constellation, star by star."),
        (VisualStyle.NativeDesign, "Native Design", "The song as a message thread, a bubble for every line."),
        (VisualStyle.NativeDesignMap, "Native Design Map", "A walk across San Francisco, with a pin for every line."),
        (VisualStyle.Random, "Random", "A different lyric style for each line.")
    ];

    private static readonly (string Label, LyricTypeface Typeface)[] TypefaceChoices =
    [
        ("SF Pro", LyricTypeface.SfPro),
        ("SF Rounded", LyricTypeface.SfRounded),
        ("New York", LyricTypeface.NewYork),
        ("Helvetica Neue", LyricTypeface.HelveticaNeue),
        ("Avenir Next", LyricTypeface.AvenirNext),
        ("Futura", LyricTypeface.Futura),
        ("Didot", LyricTypeface.Didot)
    ];

    private static readonly SKImage PreviewGrainImage = CreatePreviewGrainImage();

    public MainWindow(AppCoordinator coordinator)
    {
        _coordinator = coordinator;
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarGrid);

        var hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);
        _appWindow = appWindow;
        string iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "FVerci.ico");
        appWindow.SetIcon(iconPath);
        _trayIconImage = new System.Drawing.Icon(iconPath);
        TrayIcon.Icon = _trayIconImage;
        TrayIcon.CustomName = "Verci Recreation";
        appWindow.Resize(new Windows.Graphics.SizeInt32(
            (int)_coordinator.Settings.Current.WindowWidth,
            (int)_coordinator.Settings.Current.WindowHeight));
        appWindow.Closing += OnAppWindowClosing;

        PopulateDropdowns();
        PopulateMonitors();
        LoadSettingsIntoUi();
        BuildStyleCards();
        BuildTrayMenu();
        RefreshStatusUi();

        _coordinator.StateChanged += () => DispatcherQueue.TryEnqueue(RefreshStatusUi);
        _coordinator.Media.DiagnosticsUpdated += () => DispatcherQueue.TryEnqueue(RefreshStatusUi);
        AppLogger.LineLogged += _ => DispatcherQueue.TryEnqueue(RefreshLogBox);

        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _previewTimer.Tick += (_, _) => PreviewCanvas.Invalidate();
        _previewTimer.Start();

        Closed += (_, _) =>
        {
            _previewTimer.Stop();
            TrayIcon.Dispose();
            _trayIconImage?.Dispose();
            _trayIconImage = null;
        };
        RefreshLogBox();
    }

    private void OnToggleLyricsOverlayShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        ToggleLyricsOverlay();
        args.Handled = true;
    }

    private void ToggleLyricsOverlay()
    {
        SetOverlayEnabled(!_coordinator.Settings.Current.OverlayEnabled);
    }

    private void SetOverlayEnabled(bool enabled)
    {
        _suppressUiEvents = true;
        OverlayMasterToggle.IsChecked = enabled;
        ShowLyricsToggle.IsOn = enabled;
        _suppressUiEvents = false;

        _coordinator.Settings.Current.OverlayEnabled = enabled;
        _coordinator.Settings.Save();
        BuildTrayMenu();
    }

    private void BuildStyleCards()
    {
        StylesGrid.Children.Clear();
        StyleDotsPanel.Children.Clear();
        _browsedStyleIndex = Math.Clamp(_browsedStyleIndex, 0, StyleCatalog.Length - 1);
        var browsedItem = StyleCatalog[_browsedStyleIndex];
        StyleCategoryText.Text = GetStyleCategory(browsedItem.Style) == "Native Design"
            ? "Phone screens"
            : GetStyleCategory(browsedItem.Style);
        ActiveStyleTitle.Text = browsedItem.Title;
        ActiveStyleDescription.Text = browsedItem.Desc;
        HeroUseStyleButton.Tag = browsedItem.Style;
        bool isActiveStyle = _coordinator.Settings.Current.VisualStyle == browsedItem.Style;
        HeroUseStyleButton.Content = isActiveStyle ? "Active" : "Use style";
        HeroUseStyleButton.IsEnabled = !isActiveStyle;
        bool selectedPinned = _coordinator.Settings.Current.PinnedStyles.Contains(browsedItem.Style);
        HeroPinStyleButton.Tag = browsedItem.Style;
        HeroPinStyleButton.IsChecked = selectedPinned;
        HeroPinStyleButton.Content = selectedPinned ? "Pinned" : "Pin style";
        PreviewCard.Background = BuildStageBrush(browsedItem.Style);

        for (int i = 0; i < StyleCatalog.Length; i++)
        {
            var (style, title, _) = StyleCatalog[i];
            int row = i / 4;
            int col = i % 4;
            bool isSelected = _coordinator.Settings.Current.VisualStyle == style;
            var stack = new StackPanel { Spacing = 8 };
            var tileGrid = new Grid { Height = 200 };
            tileGrid.Children.Add(BuildStylePreviewTile(style));
            if (isSelected)
            {
                var badge = new Border
                {
                    Background = new SolidColorBrush(Colors.White),
                    CornerRadius = new CornerRadius(18),
                    Padding = new Thickness(11, 4, 11, 4),
                    Margin = new Thickness(0, 12, 12, 0),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top
                };
                badge.Child = new TextBlock { Text = "✓  Selected", FontSize = 12, Foreground = new SolidColorBrush(Colors.Black) };
                tileGrid.Children.Add(badge);
            }

            var select = new Button
            {
                Content = tileGrid,
                Tag = style,
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                MinWidth = 0,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            select.Click += OnSelectStyleClicked;
            stack.Children.Add(select);
            stack.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(4, 0, 0, 0) });
            stack.Children.Add(new TextBlock
            {
                Text = GetStyleCategory(style),
                FontSize = 12,
                Margin = new Thickness(4, -5, 0, 0),
                Foreground = (Brush)Application.Current.Resources["VerciTextSecondaryBrush"]
            });
            Grid.SetRow(stack, row);
            Grid.SetColumn(stack, col);
            StylesGrid.Children.Add(stack);

            bool isBrowsed = _browsedStyleIndex == i;
            var dot = new Button
            {
                Content = "•",
                Tag = style,
                FontSize = 8,
                Padding = new Thickness(0),
                Width = 10,
                Height = 10,
                MinWidth = 10,
                CornerRadius = new CornerRadius(5),
                BorderThickness = new Thickness(0),
                Background = new SolidColorBrush(isBrowsed
                    ? Windows.UI.Color.FromArgb(255, 245, 245, 247)
                    : Windows.UI.Color.FromArgb(150, 210, 220, 235)),
                Foreground = new SolidColorBrush(isBrowsed
                    ? Windows.UI.Color.FromArgb(255, 23, 39, 59)
                    : Windows.UI.Color.FromArgb(255, 82, 97, 115))
            };
            dot.Click += OnStyleDotClicked;
            StyleDotsPanel.Children.Add(dot);
        }
    }

    private static string GetStyleCategory(VisualStyle style) => style switch
    {
        VisualStyle.Ship or VisualStyle.Fisheye or VisualStyle.Visual or VisualStyle.FisheyeVisual => "Kinetic type",
        VisualStyle.NativeDesign or VisualStyle.NativeDesignMap => "Native Design",
        VisualStyle.Random => "Random",
        _ => "Motion scenes"
    };

    private static Brush BuildStageBrush(VisualStyle style)
    {
        var (start, middle, end) = GetStagePalette(style);
        static Windows.UI.Color Parse(string value)
        {
            var color = SKColor.Parse(value);
            return Windows.UI.Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue);
        }
        return new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(1, 1),
            GradientStops = new GradientStopCollection
            {
                new GradientStop { Color = Parse(start), Offset = 0 },
                new GradientStop { Color = Parse(middle), Offset = 0.52 },
                new GradientStop { Color = Parse(end), Offset = 1 }
            }
        };
    }

    private static (string Start, string Middle, string End) GetStagePalette(VisualStyle style) => style switch
    {
        VisualStyle.FisheyeVisual => ("#51253B", "#A74653", "#E8A673"),
        _ => GetStylePalette(style)
    };

    private static (string Start, string Middle, string End) GetStylePalette(VisualStyle style) => style switch
    {
        VisualStyle.Ship => ("#082744", "#17537C", "#B58359"),
        VisualStyle.Fisheye => ("#38105A", "#892877", "#E38D56"),
        VisualStyle.Visual => ("#05463F", "#168B6E", "#C6CB65"),
        VisualStyle.FisheyeVisual => ("#4A174C", "#BD3C70", "#E99D67"),
        VisualStyle.Codestyle => ("#071A30", "#143B59", "#7E2026"),
        VisualStyle.CodestyleVisual => ("#26113F", "#673168", "#B63B63"),
        VisualStyle.Branches => ("#073328", "#0C7253", "#39864E"),
        VisualStyle.Constellation => ("#0D1538", "#383B84", "#A17CBD"),
        VisualStyle.NativeDesign => ("#0C2B57", "#2365A8", "#94C5EF"),
        VisualStyle.NativeDesignMap => ("#172A3C", "#45677C", "#D6C08A"),
        VisualStyle.Random => ("#123B71", "#742A78", "#D18A3E"),
        _ => ("#10243E", "#2A5571", "#8B774C")
    };

    private void PopulateDropdowns()
    {
        TypefaceCombo.ItemsSource = TypefaceChoices.Select(choice => choice.Label).ToArray();
        PositionCombo.ItemsSource = Enum.GetValues<OverlayPosition>();
    }

    private void PopulateMonitors()
    {
        MonitorsPanel.Children.Clear();
        foreach (var d in DisplayHelper.GetDisplays())
        {
            var row = new Grid { Width = 274, Height = 36, HorizontalAlignment = HorizontalAlignment.Left };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            row.Children.Add(new TextBlock
            {
                Text = d.FriendlyName.Split('(')[0].Trim(),
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center
            });
            var toggle = new ToggleSwitch
            {
                Width = 80,
                MinWidth = 52,
                Height = 32,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                OnContent = string.Empty,
                OffContent = string.Empty,
                Tag = d.DeviceName,
                IsOn = _coordinator.Settings.Current.EnabledDisplayIds.Contains(d.DeviceName)
            };
            toggle.Toggled += OnMonitorToggled;
            Grid.SetColumn(toggle, 1);
            row.Children.Add(toggle);
            MonitorsPanel.Children.Add(row);
        }
    }

    private void LoadSettingsIntoUi()
    {
        _suppressUiEvents = true;
        var s = _coordinator.Settings.Current;
        // Apple Design was the old name for the original Native Design card.
        // Keep the saved enum valid, but expose only the original catalog entry.
        if (s.VisualStyle == VisualStyle.AppleDesign)
            s.VisualStyle = VisualStyle.NativeDesign;
        if (s.VisualStyle == VisualStyle.KineticType)
            s.VisualStyle = VisualStyle.Ship;
        if ((int)s.VisualStyle == RemovedMoneyStyleValue)
            s.VisualStyle = VisualStyle.NativeDesign;
        if ((int)s.VisualStyle is RemovedWebStyleValue or RemovedNotificationsStyleValue)
            s.VisualStyle = VisualStyle.NativeDesign;
        if (s.PinnedStyles.Remove(VisualStyle.AppleDesign) && !s.PinnedStyles.Contains(VisualStyle.NativeDesign))
            s.PinnedStyles.Add(VisualStyle.NativeDesign);
        s.PinnedStyles.RemoveAll(style => (int)style is RemovedMoneyStyleValue or RemovedWebStyleValue or RemovedNotificationsStyleValue);
        s.Typeface = NormalizeTypeface(s.Typeface);

        OverlayMasterToggle.IsChecked = s.OverlayEnabled;
        ShowLyricsToggle.IsOn = s.OverlayEnabled;
        MatchAlbumToggle.IsOn = s.MatchAlbumCover;
        LyricColorBox.Text = s.LyricColor;
        HighlightColorBox.Text = s.HighlightColor;
        SecondaryColorBox.Text = s.SecondaryColor;
        UpdateColorSwatches();
        OpacitySlider.Value = Math.Round(s.OverlayOpacity * 100);
        OpacityLabel.Text = $"Overlay Opacity: {(int)OpacitySlider.Value}%";

        TypefaceCombo.SelectedItem = TypefaceChoices.First(choice => choice.Typeface == s.Typeface).Label;
        FontSizeSlider.Value = Math.Clamp(s.FontSize / 28.0, 0.5, 1.5);
        FontSizeLabel.Text = $"{(int)Math.Round(FontSizeSlider.Value * 100)}%";
        PositionCombo.SelectedItem = s.OverlayPosition;

        AlwaysOnTopToggle.IsOn = s.AlwaysOnTop;
        KeepAwakeToggle.IsOn = s.KeepScreenAwake;
        MinimizeTrayToggle.IsOn = s.MinimizeToTray;
        ShowInTrayToggle.IsOn = s.ShowInTray;
        TrayIcon.Visibility = s.ShowInTray ? Visibility.Visible : Visibility.Collapsed;

        _suppressUiEvents = false;
    }

    private void BuildTrayMenu()
    {
        TrayMenu.Items.Clear();

        var toggleOverlay = new MenuFlyoutItem { Text = _coordinator.Settings.Current.OverlayEnabled ? "Hide Overlay" : "Show Overlay" };
        toggleOverlay.Command = new RelayCommand(() =>
        {
            AppLogger.Info("tray: overlay toggle selected");
            ToggleLyricsOverlay();
        });
        TrayMenu.Items.Add(toggleOverlay);

        var previewItem = new MenuFlyoutItem { Text = _coordinator.IsPreviewMode ? "Stop Preview" : "Start Preview" };
        previewItem.Command = new RelayCommand(() =>
        {
            AppLogger.Info("tray: preview toggle selected");
            _coordinator.SetPreviewMode(!_coordinator.IsPreviewMode);
            BuildTrayMenu();
        });
        TrayMenu.Items.Add(previewItem);

        if (_coordinator.Settings.Current.PinnedStyles.Count > 0)
        {
            TrayMenu.Items.Add(new MenuFlyoutSeparator());
            foreach (var style in _coordinator.Settings.Current.PinnedStyles)
            {
                var styleItem = new MenuFlyoutItem { Text = $"Style: {style}" };
                styleItem.Command = new RelayCommand(() =>
                {
                    AppLogger.Info($"tray: style selected ({style})");
                    SetStyle(style);
                });
                TrayMenu.Items.Add(styleItem);
            }
        }

        TrayMenu.Items.Add(new MenuFlyoutSeparator());
        var showWin = new MenuFlyoutItem { Text = "Open Verci" };
        showWin.Command = new RelayCommand(() =>
        {
            AppLogger.Info("tray: Open Verci selected");
            ShowFromTray();
        });
        TrayMenu.Items.Add(showWin);

        var quitItem = new MenuFlyoutItem { Text = "Quit Verci" };
        quitItem.Command = new RelayCommand(() =>
        {
            AppLogger.Info("tray: Quit Verci selected");
            _allowClose = true;
            TrayIcon.Visibility = Visibility.Collapsed;
            Close();
            Application.Current.Exit();
        });
        TrayMenu.Items.Add(quitItem);
    }

    public void ShowFromTray()
    {
        _appWindow?.Show();
        Activate();
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs e)
    {
        var settings = _coordinator.Settings.Current;
        AppLogger.Info($"window: close requested (minimizeToTray={settings.MinimizeToTray}, showInTray={settings.ShowInTray}, explicitQuit={_allowClose})");
        if (!TrayPolicy.ShouldHideOnClose(settings.MinimizeToTray, settings.ShowInTray, _allowClose)) return;
        e.Cancel = true;
        sender.Hide();
        AppLogger.Info("window: hidden to system tray");
    }

    private void RefreshStatusUi()
    {
        var sp = _coordinator.Media.SpotifyStatus;
        var am = _coordinator.Media.AppleMusicStatus;
        var track = _coordinator.Media.CurrentTrack;
        bool spotifyOpen = sp.IsRunning;
        bool appleMusicOpen = am.IsRunning;
        var monochromeSpotifyFill = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 199, 201, 204));
        var colorSpotifyFill = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 30, 215, 96));
        var monochromeSpotifyInk = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 41, 42, 45));
        var colorSpotifyInk = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 7, 17, 11));
        SpotifyLogoCircle.Fill = spotifyOpen ? colorSpotifyFill : monochromeSpotifyFill;
        SpotifyLogoArc1.Stroke = spotifyOpen ? colorSpotifyInk : monochromeSpotifyInk;
        SpotifyLogoArc2.Stroke = spotifyOpen ? colorSpotifyInk : monochromeSpotifyInk;
        SpotifyLogoArc3.Stroke = spotifyOpen ? colorSpotifyInk : monochromeSpotifyInk;

        if (appleMusicOpen)
        {
            AppleLogoTile.Background = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(1, 1),
                GradientStops = new GradientStopCollection
                {
                    new GradientStop { Color = Windows.UI.Color.FromArgb(255, 250, 36, 75), Offset = 0 },
                    new GradientStop { Color = Windows.UI.Color.FromArgb(255, 251, 90, 122), Offset = 1 }
                }
            };
            AppleLogoGlyph.Foreground = new SolidColorBrush(Colors.White);
        }
        else
        {
            AppleLogoTile.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 100, 102, 106));
            AppleLogoGlyph.Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 240, 241, 242));
        }

        if (_coordinator.IsPreviewMode)
        {
            NowPlayingTitle.Text = "Midnight Frame (Preview)";
            NowPlayingArtist.Text = "Verci Demo";
            LyricsStatusLabel.Text = "Preview Mode Active";
            PreviewBadgeText.Text = $"PREVIEW · {_coordinator.Settings.Current.VisualStyle}";
        }
        else if (track is not null)
        {
            NowPlayingTitle.Text = track.Title;
            NowPlayingArtist.Text = track.Artist;
            LyricsStatusLabel.Text = _coordinator.LyricsStatusText;
            PreviewBadgeText.Text = $"LIVE · {track.Source} · {_coordinator.Settings.Current.VisualStyle}";
            int off = _coordinator.Settings.GetSongOffsetMs(track.Artist, track.Title);
            OffsetStatusText.Text = $"Current offset for '{track.Title}': {off:+#;-#;0} ms";
        }
        else
        {
            NowPlayingTitle.Text = "No track playing";
            NowPlayingArtist.Text = "Play Spotify or Apple Music";
            LyricsStatusLabel.Text = _coordinator.LyricsStatusText;
            PreviewBadgeText.Text = $"READY · {_coordinator.Settings.Current.VisualStyle}";
            OffsetStatusText.Text = "No active track";
        }

        DiagDetailsText.Text =
            $"Spotify: {sp.StatusMessage}{(sp.DetectedTrack is not null ? $" ({sp.DetectedTrack})" : "")}\n" +
            $"Apple Music: {am.StatusMessage}{(am.DetectedTrack is not null ? $" ({am.DetectedTrack})" : "")}\n" +
            $"Lyrics Source: {_coordinator.LyricsSourceText}";
        RefreshPlayerStatusPanel();
    }

    private void RefreshLogBox()
    {
        LogTextBox.Text = string.Join(Environment.NewLine, AppLogger.GetRecentLines().TakeLast(40));
    }

    private void OnPaintPreviewSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        canvas.DrawImage(PreviewGrainImage, SKRect.Create(0, 0, e.Info.Width, e.Info.Height));

        var ctx = _coordinator.BuildRenderContext(e.Info.Width, e.Info.Height, usePreviewWhenIdle: true);
        if (ctx.Lines.Count == 0) return;

        // Keep the main preview at the selected lyric size. The reference renders the
        // active lyric at full scale, and size changes should be visible immediately.
        var previewCtx = new RenderContext
        {
            Lines = ctx.Lines,
            Position = ctx.Position,
            Width = ctx.Width,
            Height = ctx.Height,
            LyricColor = ctx.LyricColor,
            HighlightColor = ctx.HighlightColor,
            SecondaryColor = ctx.SecondaryColor,
            Typeface = ctx.Typeface,
            FontSize = ctx.FontSize,
            OverlayPosition = OverlayPosition.MiddleCenter,
            ElapsedSeconds = ctx.ElapsedSeconds,
            IsPreview = ctx.IsPreview
        };

        var browsedStyle = StyleCatalog[_browsedStyleIndex].Style;
        double transitionElapsed = ctx.ElapsedSeconds - _styleTransitionStartSec;
        if (_previousBrowsedStyle is VisualStyle prevStyle && prevStyle != browsedStyle && transitionElapsed is >= 0.0 and < 0.34)
        {
            float t = RendererHelpers.SmoothStep((float)(transitionElapsed / 0.34));
            byte outAlpha = (byte)Math.Round(255f * (1f - t));
            byte inAlpha = (byte)Math.Round(255f * t);

            if (outAlpha > 2)
            {
                using var outLayer = new SKPaint { Color = SKColors.White.WithAlpha(outAlpha) };
                canvas.SaveLayer(outLayer);
                _coordinator.GetRenderer(prevStyle).Render(canvas, previewCtx);
                canvas.Restore();
            }
            if (inAlpha > 2)
            {
                using var inLayer = new SKPaint { Color = SKColors.White.WithAlpha(inAlpha) };
                canvas.SaveLayer(inLayer);
                _coordinator.GetRenderer(browsedStyle).Render(canvas, previewCtx);
                canvas.Restore();
            }
        }
        else
        {
            _previousBrowsedStyle = null;
            _coordinator.GetRenderer(browsedStyle).Render(canvas, previewCtx);
        }
    }

    private static SKImage CreatePreviewGrainImage()
    {
        using var bitmap = new SKBitmap(1000, 600, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        var random = new Random(2010);
        var points = new SKPoint[60000];
        for (int i = 0; i < points.Length; i++)
            points[i] = new SKPoint(random.Next(1000), random.Next(600));
        using (var grain = new SKPaint { IsAntialias = false, Color = new SKColor(255, 245, 255, 22), StrokeWidth = 1f })
            canvas.DrawPoints(SKPointMode.Points, points, grain);
        canvas.Flush();
        return SKImage.FromBitmap(bitmap);
    }

    private static Border BuildStylePreviewTile(VisualStyle style)
    {
        static Windows.UI.Color ParseXamlColor(string value)
        {
            var color = SKColor.Parse(value);
            return Windows.UI.Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue);
        }

        var (start, middle, end) = GetStylePalette(style);
        var brush = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(1, 0.7),
            GradientStops = new GradientStopCollection
            {
                new GradientStop { Color = ParseXamlColor(start), Offset = 0 },
                new GradientStop { Color = ParseXamlColor(middle), Offset = 0.56 },
                new GradientStop { Color = ParseXamlColor(end), Offset = 1 }
            }
        };

        var tile = new Border
        {
            Height = 200,
            CornerRadius = new CornerRadius(18),
            Background = brush,
        };
        var samples = style switch
        {
            VisualStyle.Ship => new[] { ("clock", 12.0, 0.42), ("in", 18.0, 0.74), ("the city", 22.0, 0.98), ("slows down", 18.0, 0.82) },
            VisualStyle.Fisheye => new[] { ("till", 17.0, 0.66), ("the", 25.0, 0.98), ("morning", 18.0, 0.78) },
            VisualStyle.Visual => new[] { ("≋  water,", 18.0, 0.96), ("♨  fire", 17.0, 0.96), ("in", 15.0, 0.68), ("the", 18.0, 0.94) },
            VisualStyle.FisheyeVisual => new[] { ("the moon ☾", 15.0, 0.7), ("car", 28.0, 1.0), ("hear", 14.0, 0.64) },
            VisualStyle.Codestyle => new[] { ("call me(up)", 14.0, 0.28), ("wh▌", 27.0, 1.0) },
            VisualStyle.CodestyleVisual => new[] { ("✦  every word", 17.0, 0.8), ("till the night", 22.0, 1.0) },
            VisualStyle.Branches => new[] { ("·──────●──────·", 19.0, 0.8), ("word  lights  node", 15.0, 0.9) },
            VisualStyle.Constellation => new[] { ("✦     ·      ✧", 19.0, 0.82), ("·   when   ·", 21.0, 1.0), ("✧     ·      ✦", 17.0, 0.7) },
            VisualStyle.NativeDesign => new[] { ("Streetlights hum when you walk in", 13.0, 0.82), ("Every clock in the city slows down", 14.0, 1.0) },
            VisualStyle.NativeDesignMap => new[] { ("●────●────●", 20.0, 1.0), ("San Francisco · 3 stops", 12.0, 0.78) },
            VisualStyle.Random => new[] { ("🎲  random", 14.0, 0.82), ("one style", 20.0, 1.0), ("each lyric", 17.0, 0.82) },
            _ => new[] { ("a line of light", 20.0, 0.94) }
        };

        var stack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        if (style is VisualStyle.NativeDesign or VisualStyle.NativeDesignMap)
        {
            foreach (var (text, size, opacity) in samples)
            {
                var bubble = new Border
                {
                    Background = new SolidColorBrush(style == VisualStyle.NativeDesign
                        ? ParseXamlColor(text.StartsWith("Street", StringComparison.Ordinal) ? "#171B24" : "#1677D2")
                        : ParseXamlColor("#44202A2D")),
                    CornerRadius = new CornerRadius(16),
                    Padding = new Thickness(14, 6, 14, 6),
                    Margin = new Thickness(0, 3, 0, 3)
                };
                bubble.Child = new TextBlock { Text = text, FontSize = size, Opacity = opacity, Foreground = new SolidColorBrush(Colors.White), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextAlignment = TextAlignment.Center };
                stack.Children.Add(bubble);
            }
        }
        else
        {
            foreach (var (text, size, opacity) in samples)
                stack.Children.Add(new TextBlock
                {
                    Text = text,
                    FontFamily = new Microsoft.UI.Xaml.Media.FontFamily(style == VisualStyle.Codestyle ? "Cascadia Code" : style == VisualStyle.Constellation ? "Georgia" : "Segoe UI"),
                    FontSize = size,
                    Opacity = opacity,
                    FontStyle = style is VisualStyle.Fisheye or VisualStyle.FisheyeVisual ? Windows.UI.Text.FontStyle.Italic : Windows.UI.Text.FontStyle.Normal,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Colors.White),
                    TextAlignment = TextAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center
                });
        }
        tile.Child = stack;
        return tile;
    }

    private void OnNavClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || !int.TryParse(btn.Tag?.ToString(), out int idx)) return;
        OpenSettingsSection(idx, toggleIfOpen: true);
    }

    private void OpenSettingsSection(int index, bool toggleIfOpen)
    {
        bool alreadyOpen = SettingsPopover.Visibility == Visibility.Visible && _currentNavIndex == index;
        if (toggleIfOpen && alreadyOpen)
        {
            SettingsPopover.Visibility = Visibility.Collapsed;
            _currentNavIndex = -1;
            UpdateNavigationHighlight();
            return;
        }

        _currentNavIndex = index;
        UpdateNavigationHighlight();
        SectionStyles.Visibility = Visibility.Visible;
        SectionSize.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        SectionTypography.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        SectionDisplays.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        SectionAesthetics.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
        SectionDiagnostics.Visibility = index == 4 ? Visibility.Visible : Visibility.Collapsed;
        SectionPlayerStatus.Visibility = index == 5 ? Visibility.Visible : Visibility.Collapsed;
        SettingsPopover.Width = index >= 4 ? 420 : 320;
        SettingsPopover.Visibility = Visibility.Visible;
        PreviewCard.Visibility = Visibility.Visible;
    }

    private void UpdateNavigationHighlight()
    {
        Button[] navs = [NavSizeBtn, NavTypographyBtn, NavDisplaysBtn, NavAestheticsBtn];
        for (int i = 0; i < navs.Length; i++)
        {
            navs[i].Background = new SolidColorBrush(i == _currentNavIndex
                ? Windows.UI.Color.FromArgb(255, 48, 48, 60)
                : Colors.Transparent);
        }
    }

    private void OnSelectStyleClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is VisualStyle style)
            SetStyle(style);
    }

    private void OnHeroSelectStyleClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is VisualStyle style)
            SetStyle(style);
    }

    private void OnHeroPinStyleClicked(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton btn && btn.Tag is VisualStyle style)
        {
            var pinned = _coordinator.Settings.Current.PinnedStyles;
            if (btn.IsChecked == true && !pinned.Contains(style)) pinned.Add(style);
            else if (btn.IsChecked != true) pinned.Remove(style);
            _coordinator.Settings.Save();
            BuildStyleCards();
            BuildTrayMenu();
        }
    }

    private void OnCycleStyleClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || !int.TryParse(btn.Tag?.ToString(), out int direction)) return;
        _previousBrowsedStyle = StyleCatalog[_browsedStyleIndex].Style;
        _styleTransitionStartSec = _coordinator.BuildRenderContext(100, 100, usePreviewWhenIdle: true).ElapsedSeconds;
        _browsedStyleIndex = (_browsedStyleIndex + direction + StyleCatalog.Length) % StyleCatalog.Length;
        BuildStyleCards();
        PreviewCanvas.Invalidate();
    }

    private void OnStyleDotClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is VisualStyle style)
        {
            int index = Array.FindIndex(StyleCatalog, item => item.Style == style);
            if (index < 0) return;
            _previousBrowsedStyle = StyleCatalog[_browsedStyleIndex].Style;
            _styleTransitionStartSec = _coordinator.BuildRenderContext(100, 100, usePreviewWhenIdle: true).ElapsedSeconds;
            _browsedStyleIndex = index;
            BuildStyleCards();
            PreviewCanvas.Invalidate();
        }
    }

    private void SetStyle(VisualStyle style)
    {
        _coordinator.Settings.Current.VisualStyle = style;
        _coordinator.Settings.Save();
        int index = Array.FindIndex(StyleCatalog, item => item.Style == style);
        if (index >= 0) _browsedStyleIndex = index;
        BuildStyleCards();
        BuildTrayMenu();
        PreviewCanvas.Invalidate();
    }

    private void OnPinStyleClicked(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton btn && btn.Tag is VisualStyle style)
        {
            var pinned = _coordinator.Settings.Current.PinnedStyles;
            if (btn.IsChecked == true && !pinned.Contains(style)) pinned.Add(style);
            else if (btn.IsChecked != true) pinned.Remove(style);
            _coordinator.Settings.Save();
            BuildStyleCards();
            BuildTrayMenu();
        }
    }

    private void OnStatusPillClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.Tag is string player)
        {
            bool samePlayer = _statusPlayerName.Equals(player, StringComparison.OrdinalIgnoreCase);
            bool statusPanelAlreadyOpen = SettingsPopover.Visibility == Visibility.Visible && _currentNavIndex == 5;
            _statusPlayerName = player;
            PlayerStatusHeader.Text = player;
            // Clicking the same player pill toggles the panel. Switching from Spotify
            // to Apple Music (or back) must keep the diagnostics panel open.
            OpenSettingsSection(5, toggleIfOpen: statusPanelAlreadyOpen && samePlayer);
            RefreshPlayerStatusPanel();
        }
    }

    private void RefreshPlayerStatusPanel()
    {
        bool spotify = _statusPlayerName.Equals("Spotify", StringComparison.OrdinalIgnoreCase);
        var diagnostic = spotify ? _coordinator.Media.SpotifyStatus : _coordinator.Media.AppleMusicStatus;
        var track = _coordinator.Media.CurrentTrack;
        bool sameSource = track is not null && (spotify ? track.Source == MediaSource.Spotify : track.Source == MediaSource.AppleMusic);
        bool hasTrack = sameSource && track is not null;
        bool lyricsFound = hasTrack && _coordinator.HasSyncedLyrics;
        bool playing = hasTrack && track!.IsPlaying;
        var lines = sameSource ? _coordinator.CurrentLines : Array.Empty<LyricLine>();

        PlayerStatusHeader.Text = spotify ? "Spotify" : "Apple Music";
        PlayerStatusSummary.Text = $"{(diagnostic.IsActiveSource ? "Synced" : diagnostic.IsRunning ? diagnostic.StatusMessage : "Not open")} · Windows media session";
        SetPlayerCheck(PlayerOpenDot, PlayerOpenText, PlayerOpenDetail, $"{_statusPlayerName} is open",
            diagnostic.IsRunning,
            diagnostic.IsRunning ? "The player app is running." : $"Open {_statusPlayerName}, then start a song.");
        SetPlayerCheck(PlayerReadDot, PlayerReadText, PlayerReadDetail, "Verci can read what’s playing",
            diagnostic.HasSession,
            diagnostic.HasSession ? "Windows is sharing this player’s media session." : diagnostic.IsRunning
                ? "The app is open but has not published a Windows media session yet."
                : "Windows will expose the media session after the player starts.");
        SetPlayerCheck(PlayerTrackDot, PlayerTrackText, PlayerTrackDetail, "What’s playing",
            hasTrack,
            hasTrack ? $"{track!.Title} · {track.Artist}{(playing ? " · Playing" : " · Paused")}" : "No current track from this player. Start playback to show track details.");

        string lyricDetail;
        bool timed = false;
        if (lyricsFound)
        {
            bool anyWordsTimed = lines.Any(line => line.HasWordTiming);
            bool allWordsTimed = lines.All(line => line.HasWordTiming);
            timed = true;
            lyricDetail = allWordsTimed ? "Lyrics found, timed word by word." : anyWordsTimed
                ? "Lyrics found with line and word timing." : "Lyrics found, timed line by line.";
        }
        else
            lyricDetail = hasTrack ? _coordinator.LyricsStatusText : "Lyrics appear after Verci detects a track.";
        SetPlayerCheck(PlayerLyricsDot, PlayerLyricsText, PlayerLyricsDetail, "Lyrics found",
            lyricsFound && timed, lyricDetail);

        if (hasTrack)
        {
            int offset = _coordinator.Settings.GetSongOffsetMs(track!.Artist, track.Title);
            PlayerOffsetText.Text = $"{offset / 1000.0:+0.0;-0.0;0} s · lyrics on their own timing";
        }
        else PlayerOffsetText.Text = "0 s · lyrics on their own timing";
    }

    private static void SetPlayerCheck(Ellipse dot, TextBlock title, TextBlock detail, string label, bool passed, string explanation)
    {
        title.Text = label;
        detail.Text = explanation;
        dot.Fill = new SolidColorBrush(passed ? Windows.UI.Color.FromArgb(255, 66, 190, 114) : Windows.UI.Color.FromArgb(255, 103, 107, 117));
    }

    private async void OnRefreshMediaStatusClicked(object sender, RoutedEventArgs e)
    {
        await _coordinator.Media.RefreshAsync();
        if (_coordinator.Media.CurrentTrack is not null)
            await _coordinator.RetryLyricsAsync();
        RefreshStatusUi();
    }

    private void OnOverlayToggleClicked(object sender, RoutedEventArgs e)
    {
        bool on = OverlayMasterToggle.IsChecked == true;
        SetOverlayEnabled(on);
    }

    private void OnShowLyricsToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        bool on = ShowLyricsToggle.IsOn;
        SetOverlayEnabled(on);
    }

    private void OnMatchAlbumToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _coordinator.Settings.Current.MatchAlbumCover = MatchAlbumToggle.IsOn;
        _coordinator.Settings.Save();
    }

    private void OnColorHexChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        UpdateColorSwatches();
        _coordinator.Settings.Current.LyricColor = LyricColorBox.Text.Trim();
        _coordinator.Settings.Current.HighlightColor = HighlightColorBox.Text.Trim();
        _coordinator.Settings.Current.SecondaryColor = SecondaryColorBox.Text.Trim();
        _coordinator.Settings.Save();
    }

    private void OnColorPickerChanged(ColorPicker sender, ColorChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        string hex = $"#{e.NewColor.R:X2}{e.NewColor.G:X2}{e.NewColor.B:X2}";
        if (sender == LyricColorPicker) LyricColorBox.Text = hex;
        else if (sender == HighlightColorPicker) HighlightColorBox.Text = hex;
        else if (sender == SecondaryColorPicker) SecondaryColorBox.Text = hex;
        UpdateColorSwatches();
        _coordinator.Settings.Current.LyricColor = LyricColorBox.Text.Trim();
        _coordinator.Settings.Current.HighlightColor = HighlightColorBox.Text.Trim();
        _coordinator.Settings.Current.SecondaryColor = SecondaryColorBox.Text.Trim();
        _coordinator.Settings.Save();
    }

    private void OnResetColorsClicked(object sender, RoutedEventArgs e)
    {
        _suppressUiEvents = true;
        LyricColorBox.Text = "#FFFFFF";
        HighlightColorBox.Text = "#FF5F57";
        SecondaryColorBox.Text = "#8E8E98";
        UpdateColorSwatches();
        _suppressUiEvents = false;

        _coordinator.Settings.Current.LyricColor = "#FFFFFF";
        _coordinator.Settings.Current.HighlightColor = "#FF5F57";
        _coordinator.Settings.Current.SecondaryColor = "#8E8E98";
        _coordinator.Settings.Save();
    }

    private void OnPresetClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string raw) return;
        var parts = raw.Split('|');
        if (parts.Length != 3) return;
        _suppressUiEvents = true;
        LyricColorBox.Text = parts[0];
        HighlightColorBox.Text = parts[1];
        SecondaryColorBox.Text = parts[2];
        UpdateColorSwatches();
        _suppressUiEvents = false;
        _coordinator.Settings.Current.LyricColor = parts[0];
        _coordinator.Settings.Current.HighlightColor = parts[1];
        _coordinator.Settings.Current.SecondaryColor = parts[2];
        _coordinator.Settings.Save();
    }

    private void UpdateColorSwatches()
    {
        bool previous = _suppressUiEvents;
        _suppressUiEvents = true;
        LyricColorSwatch.Background = ColorBrushFromHex(LyricColorBox.Text, "#FFFFFF");
        HighlightColorSwatch.Background = ColorBrushFromHex(HighlightColorBox.Text, "#FF5F57");
        SecondaryColorSwatch.Background = ColorBrushFromHex(SecondaryColorBox.Text, "#8E8E98");
        LyricColorPicker.Color = WindowColorFromHex(LyricColorBox.Text, "#FFFFFF");
        HighlightColorPicker.Color = WindowColorFromHex(HighlightColorBox.Text, "#FF5F57");
        SecondaryColorPicker.Color = WindowColorFromHex(SecondaryColorBox.Text, "#8E8E98");
        _suppressUiEvents = previous;
    }

    private static Windows.UI.Color WindowColorFromHex(string value, string fallback)
    {
        var color = SKColor.TryParse(value, out var parsed) ? parsed : SKColor.Parse(fallback);
        return Windows.UI.Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue);
    }

    private static SolidColorBrush ColorBrushFromHex(string value, string fallback)
    {
        var color = SKColor.TryParse(value, out var parsed) ? parsed : SKColor.Parse(fallback);
        return new SolidColorBrush(Windows.UI.Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue));
    }

    private void OnColorAdvancedClicked(object sender, RoutedEventArgs e)
    {
        bool show = AdvancedColorOptions.Visibility != Visibility.Visible;
        AdvancedColorOptions.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (sender is Button button)
            button.Content = show ? "Less" : "More";
    }

    private void OnOpacityChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        OpacityLabel.Text = $"Overlay Opacity: {(int)e.NewValue}%";
        _coordinator.Settings.Current.OverlayOpacity = e.NewValue / 100.0;
        _coordinator.Settings.Save();
    }

    private void OnTypefaceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || TypefaceCombo.SelectedItem is not string label) return;
        var choice = TypefaceChoices.FirstOrDefault(item => item.Label == label);
        if (choice.Label is null) return;
        var tf = choice.Typeface;
        _coordinator.Settings.Current.Typeface = tf;
        _coordinator.Settings.Save();
    }

    private static LyricTypeface NormalizeTypeface(LyricTypeface typeface) => typeface switch
    {
        LyricTypeface.Grotesque or LyricTypeface.SegoeUiVariable => LyricTypeface.SfPro,
        LyricTypeface.Geometric or LyricTypeface.Mulish => LyricTypeface.AvenirNext,
        LyricTypeface.Rounded or LyricTypeface.Nunito => LyricTypeface.SfRounded,
        LyricTypeface.Serif or LyricTypeface.Georgia => LyricTypeface.NewYork,
        LyricTypeface.Arial => LyricTypeface.HelveticaNeue,
        LyricTypeface.Jost => LyricTypeface.Futura,
        LyricTypeface.Didone or LyricTypeface.BodoniModa => LyricTypeface.Didot,
        LyricTypeface.Monospace => LyricTypeface.SfPro,
        _ => typeface
    };

    private void OnFontSizeChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        FontSizeLabel.Text = $"{(int)Math.Round(e.NewValue * 100)}%";
        _coordinator.Settings.Current.FontSize = e.NewValue * 28.0;
        _coordinator.Settings.Save();
    }

    private void OnResetFontSizeClicked(object sender, RoutedEventArgs e)
    {
        FontSizeSlider.Value = 1.0;
        // The slider's ValueChanged handler persists the reset to the normal 100% scale.
    }

    private void OnPositionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || PositionCombo.SelectedItem is not OverlayPosition pos) return;
        _coordinator.Settings.Current.OverlayPosition = pos;
        _coordinator.Settings.Save();
    }

    private void OnMonitorToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || sender is not ToggleSwitch toggle || toggle.Tag is not string dev) return;
        var list = _coordinator.Settings.Current.EnabledDisplayIds;
        if (toggle.IsOn && !list.Contains(dev)) list.Add(dev);
        else if (!toggle.IsOn) list.Remove(dev);
        _coordinator.Settings.Save();
    }

    private void OnAlwaysOnTopToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _coordinator.Settings.Current.AlwaysOnTop = AlwaysOnTopToggle.IsOn;
        _coordinator.Settings.Save();
    }

    private void OnKeepAwakeToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _coordinator.Settings.Current.KeepScreenAwake = KeepAwakeToggle.IsOn;
        _coordinator.Settings.Save();
    }

    private void OnMinimizeTrayToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _coordinator.Settings.Current.MinimizeToTray = MinimizeTrayToggle.IsOn;
        _coordinator.Settings.Save();
    }

    private void OnShowInTrayToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        bool show = ShowInTrayToggle.IsOn;
        _coordinator.Settings.Current.ShowInTray = show;
        TrayIcon.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        _coordinator.Settings.Save();
    }

    private void OnShiftOffsetClicked(object sender, RoutedEventArgs e)
    {
        var track = _coordinator.Media.CurrentTrack;
        if (track is null || sender is not Button btn || !int.TryParse(btn.Tag?.ToString(), out int delta)) return;
        int cur = _coordinator.Settings.GetSongOffsetMs(track.Artist, track.Title);
        int next = delta == 0 ? 0 : cur + delta;
        _coordinator.Settings.SetSongOffsetMs(track.Artist, track.Title, next);
        RefreshStatusUi();
    }

    private void OnMediaPrevClicked(object sender, RoutedEventArgs e) => _ = _coordinator.Media.PreviousTrackAsync();
    private void OnMediaPlayPauseClicked(object sender, RoutedEventArgs e) => _ = _coordinator.Media.TogglePlayPauseAsync();
    private void OnMediaNextClicked(object sender, RoutedEventArgs e) => _ = _coordinator.Media.NextTrackAsync();
    private void OnRetryLyricsClicked(object sender, RoutedEventArgs e) => _ = _coordinator.RetryLyricsAsync();

    private void OnResetSettingsClicked(object sender, RoutedEventArgs e)
    {
        _coordinator.Settings.ResetDefaults();
        LoadSettingsIntoUi();
        BuildStyleCards();
        PopulateMonitors();
        BuildTrayMenu();
    }
}

