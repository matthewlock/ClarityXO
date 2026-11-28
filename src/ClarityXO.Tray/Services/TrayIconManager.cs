// ClarityXO -- System tray icon manager
//
// Manages the system tray icon, context menu, and visual states.
// Uses Hardcodet.NotifyIcon.Wpf for WPF-native tray integration.
//
// Icon states:
//   Enabled  — green, correction is active
//   Disabled — gray, correction is off (user choice or app default)
//   Error    — orange/warning, APO registration issue or paused

using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Hardcodet.Wpf.TaskbarNotification;
using Serilog;

namespace ClarityXO.Tray.Services;

public enum TrayIconState
{
    Enabled,
    Disabled,
    Error,
}

public sealed partial class TrayIconManager : IDisposable
{
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(nint handle);

    private readonly ILogger _log;
    private TaskbarIcon? _trayIcon;
    private TrayIconState _currentState = (TrayIconState)(-1); // force first update
    private Icon? _currentIcon;

    public event Action? ToggleRequested;
    public event Action? OpenRequested;
    public event Action? QuitRequested;

    public TrayIconManager(ILogger logger)
    {
        _log = logger.ForContext<TrayIconManager>();
    }

    /// <summary>
    /// Initialize the tray icon. Must be called from the UI thread.
    /// </summary>
    public void Initialize()
    {
        var contextMenu = new ContextMenu();

        var enableItem = new MenuItem { Header = "Enable / Disable" };
        enableItem.Click += (_, _) => ToggleRequested?.Invoke();
        contextMenu.Items.Add(enableItem);

        contextMenu.Items.Add(new Separator());

        var openItem = new MenuItem { Header = "Open ClarityXO" };
        openItem.Click += (_, _) => OpenRequested?.Invoke();
        contextMenu.Items.Add(openItem);

        contextMenu.Items.Add(new Separator());

        var quitItem = new MenuItem { Header = "Quit" };
        quitItem.Click += (_, _) => QuitRequested?.Invoke();
        contextMenu.Items.Add(quitItem);

        _trayIcon = new TaskbarIcon
        {
            ContextMenu = contextMenu,
            ToolTipText = "ClarityXO",
            MenuActivation = PopupActivationMode.RightClick,
        };

        // Single left-click opens the main window (PRD Section 9.2).
        // Do NOT also handle TrayMouseDoubleClick — it causes double invocation.
        _trayIcon.TrayLeftMouseUp += (_, _) => OpenRequested?.Invoke();

        SetState(TrayIconState.Disabled);
        _log.Information("Tray icon initialized");
    }

    /// <summary>
    /// Update the tray icon to reflect the current state.
    /// No-ops if the state hasn't changed (avoids GDI churn).
    /// </summary>
    public void SetState(TrayIconState state)
    {
        if (_trayIcon == null)
            return;

        // RetryConnect fires on a ThreadPool thread — marshal back to the UI thread
        // before touching any WPF-owned object (TaskbarIcon, Icon, ToolTipText).
        if (!System.Windows.Application.Current.Dispatcher.CheckAccess())
        {
            System.Windows.Application.Current.Dispatcher.Invoke(() => SetState(state));
            return;
        }

        if (state == _currentState)
            return; // no change — avoid GDI allocation

        _currentState = state;

        var (color, tooltip) = state switch
        {
            TrayIconState.Enabled => (Color.FromArgb(255, 76, 175, 80), "ClarityXO \u2014 correction active"),
            TrayIconState.Disabled => (Color.FromArgb(255, 158, 158, 158), "ClarityXO \u2014 correction off"),
            TrayIconState.Error => (Color.FromArgb(255, 255, 152, 0), "ClarityXO \u2014 attention needed"),
            _ => (Color.Gray, "ClarityXO"),
        };

        // Dispose previous icon to prevent GDI handle leak.
        // Icon.FromHandle does NOT take ownership of the HICON — we must
        // destroy it ourselves after replacing it.
        var previousIcon = _currentIcon;

        _currentIcon = CreateIcon(color);
        _trayIcon.Icon = _currentIcon;
        _trayIcon.ToolTipText = tooltip;

        if (previousIcon != null)
        {
            DestroyIcon(previousIcon.Handle);
            previousIcon.Dispose();
        }
    }

    /// <summary>
    /// Show a balloon notification from the tray.
    /// </summary>
    public void ShowNotification(string title, string message, BalloonIcon icon = BalloonIcon.Info)
    {
        _trayIcon?.ShowBalloonTip(title, message, icon);
    }

    /// <summary>
    /// Create a simple colored circle icon. Placeholder until real icon assets
    /// are designed. The icon is 16x16 with a filled circle in the given color.
    /// </summary>
    private static Icon CreateIcon(Color color)
    {
        using var bmp = new Bitmap(16, 16);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(color);
        g.FillEllipse(brush, 1, 1, 14, 14);
        var hIcon = bmp.GetHicon();
        return Icon.FromHandle(hIcon);
    }

    public void Dispose()
    {
        if (_currentIcon != null)
        {
            DestroyIcon(_currentIcon.Handle);
            _currentIcon.Dispose();
            _currentIcon = null;
        }

        _trayIcon?.Dispose();
        _trayIcon = null;
    }
}
