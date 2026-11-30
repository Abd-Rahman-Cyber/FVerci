using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using SkiaSharp.Views.Windows;
using Verci.Core;
using WinRT.Interop;

namespace Verci.Views;

/// <summary>
/// Transparent, click-through, always-on-top desktop lyrics overlay window.
/// </summary>
public sealed partial class OverlayWindow : Window
{
    private readonly AppCoordinator _coordinator;
    private readonly DispatcherTimer _renderTimer;

    public OverlayWindow(AppCoordinator coordinator, DisplayInfo display)
    {
        _coordinator = coordinator;
        InitializeComponent();

        var hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);

        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMinimizable = false;
            presenter.IsMaximizable = false;
            presenter.IsAlwaysOnTop = _coordinator.Settings.Current.AlwaysOnTop;
        }

        appWindow.MoveAndResize(new Windows.Graphics.RectInt32(
            display.Left,
            display.Top,
            display.Width,
            display.Height));

        Win32OverlayHelper.ConfigureOverlayWindow(
            hwnd,
            _coordinator.Settings.Current.AlwaysOnTop,
            _coordinator.Settings.Current.OverlayOpacity);

        _renderTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(16) // ~60fps when active
        };
        int idleTickCounter = 0;
        _renderTimer.Tick += (_, _) =>
        {
            bool active = _coordinator.Settings.Current.OverlayEnabled
                && (_coordinator.IsPreviewMode
                    || (_coordinator.HasSyncedLyrics && _coordinator.Media.CurrentTrack?.IsPlaying == true));
            if (!active)
            {
                // Drop to ~4 fps when paused or idle so GPU/CPU stays quiet.
                if (++idleTickCounter % 15 != 0) return;
            }
            else
            {
                idleTickCounter = 0;
            }
            OverlayCanvas.Invalidate();
        };
        _renderTimer.Start();

        Closed += (_, _) => _renderTimer.Stop();
    }

    private void OnPaintSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SkiaSharp.SKColors.Transparent);

        if (!_coordinator.Settings.Current.OverlayEnabled)
            return;

        if (!_coordinator.HasSyncedLyrics && !_coordinator.IsPreviewMode)
            return;

        var ctx = _coordinator.BuildRenderContext(e.Info.Width, e.Info.Height);
        if (ctx.Lines.Count == 0) return;

        _coordinator.GetActiveRenderer().Render(canvas, ctx);
    }
}
