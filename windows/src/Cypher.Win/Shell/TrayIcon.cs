using System;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using Cypher.Logic.Shell;
using Microsoft.Win32;
using global::Windows.Win32;
using global::Windows.Win32.Foundation;
using Forms = System.Windows.Forms;

namespace Cypher.Win.Shell;

/// <summary>
/// The tray icon and its menu (Mac: <c>StatusMenu</c>). Raises <see cref="CommandChosen"/> and
/// builds no windows. Create on the UI thread after the WPF dispatcher exists.
/// </summary>
/// <remarks>
/// The icon is WinForms' <c>NotifyIcon</c>: it already re-adds itself when Explorer restarts (it
/// listens for the registered "TaskbarCreated" message) and removes itself on Dispose. Its own
/// ContextMenuStrip is not used (dated look, no Windows 11 corners); the menu is a WPF ContextMenu
/// styled in TrayMenuStyle.xaml. Left and right click both open it, like the Mac status item:
/// the menu is Cypher's only tray surface, so there is no other "primary" action for a left click.
/// </remarks>
public sealed class TrayIcon : IDisposable
{
    private const int WM_SETTINGCHANGE = 0x001A;
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    /// <summary>The live instance, for the self-test.</summary>
    public static TrayIcon? Current { get; private set; }

    /// <summary>A menu item was chosen. Raised on the UI thread, after the menu has closed.</summary>
    public event Action<TrayCommand>? CommandChosen;

    public bool LightTaskbar { get; private set; }
    public string? IconName { get; private set; }
    public bool Visible => _icon.Visible;

    private readonly Func<TrayState> _state;
    private readonly Forms.NotifyIcon _icon = new();
    private readonly HwndSource _listener;
    private readonly ContextMenu _menu;
    private readonly Style _itemStyle;
    private readonly Style _separatorStyle;
    /// <summary>
    /// A click on the icon while the menu is open closes the menu on mouse down and would open it
    /// again on mouse up. The Mac status item closes it; so does this, by ignoring that mouse up.
    /// </summary>
    private DateTime _closedAt;
    private bool _disposed;

    /// <param name="state">Read when the menu opens and on <see cref="Refresh"/>.</param>
    public TrayIcon(Func<TrayState> state)
    {
        _state = state;
        var styles = new ResourceDictionary { Source = new Uri("/Cypher;component/Shell/TrayMenuStyle.xaml", UriKind.Relative) };
        _itemStyle = (Style)styles["CypherTrayItem"];
        _separatorStyle = (Style)styles["CypherTraySeparator"];
        _menu = new ContextMenu { Style = (Style)styles["CypherTrayMenu"], Placement = PlacementMode.MousePoint };
        _menu.Opened += (_, _) => TakeForeground();
        _menu.Closed += (_, _) => _closedAt = DateTime.UtcNow;

        // A hidden top-level window: WM_SETTINGCHANGE is broadcast to top-level windows only, so a
        // message-only window would never hear the taskbar switch between light and dark.
        _listener = new HwndSource(new HwndSourceParameters("Cypher tray") { WindowStyle = 0, Width = 0, Height = 0 });
        _listener.AddHook(WndProc);

        _icon.MouseUp += (_, e) =>
        {
            if (e.Button is not (Forms.MouseButtons.Left or Forms.MouseButtons.Right)) return;
            if ((DateTime.UtcNow - _closedAt).TotalMilliseconds < 300) return;
            Open();
        };
        Refresh();
        _icon.Visible = true;
        Current = this;

        // No ghost icon after quitting, even when the composition root forgets to dispose; after
        // a crash, take the icon down before the process goes.
        Dispatcher.CurrentDispatcher.ShutdownStarted += (_, _) => Dispose();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => _icon.Visible = false;
    }

    /// <summary>Re-reads the state and the taskbar theme: icon, tooltip and an open menu follow.</summary>
    public void Refresh()
    {
        if (_disposed) return;
        var state = _state();
        LightTaskbar = TrayIconChoice.IsLightTaskbar(Registry.CurrentUser.OpenSubKey(PersonalizeKey)?.GetValue("SystemUsesLightTheme"));
        var name = TrayIconChoice.Name(LightTaskbar, state.NeedsAttention);
        if (name != IconName)
        {
            var old = _icon.Icon;
            _icon.Icon = LoadIcon(name);
            old?.Dispose();
            IconName = name;
        }
        _icon.Text = TrayMenu.Tooltip(state);
        if (_menu.IsOpen) Fill(state);
    }

    private void Open()
    {
        Refresh();
        Fill(_state());
        _menu.IsOpen = true;
    }

    private void Fill(TrayState state)
    {
        _menu.Items.Clear();
        foreach (var item in TrayMenu.Items(state))
        {
            if (!item.Visible) continue;
            if (item.IsSeparator)
            {
                _menu.Items.Add(new Separator { Style = _separatorStyle });
                continue;
            }
            // A TextBlock header, so an underscore in a shortcut name is shown, not taken as an access key.
            var entry = new MenuItem { Header = new TextBlock { Text = item.Text }, IsEnabled = item.Enabled, Style = _itemStyle };
            var command = item.Command;
            if (command != TrayCommand.None) entry.Click += (_, _) => CommandChosen?.Invoke(command);
            _menu.Items.Add(entry);
        }
    }

    /// <summary>
    /// The menu only closes on a click elsewhere when our process is in the foreground: the same
    /// rule Microsoft documents for TrackPopupMenu on a notification icon. It also lets a window
    /// opened from the menu come to the front.
    /// </summary>
    private void TakeForeground()
    {
        if (PresentationSource.FromVisual(_menu) is HwndSource source) PInvoke.SetForegroundWindow(new HWND(source.Handle));
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_SETTINGCHANGE && lParam != IntPtr.Zero && Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet") Refresh();
        return IntPtr.Zero;
    }

    /// <summary>
    /// The frame for the tray's size: SM_CXSMICON at the system DPI (16 at 100 percent, 20, 24, 32
    /// at 200 percent), which is what the notification area draws. Each size is drawn for its own
    /// pixel grid by tools/IconBuild, so Windows never scales one.
    /// </summary>
    private static Icon LoadIcon(string name)
    {
        using var packed = new MemoryStream(Convert.FromBase64String(TrayIconData.Deflated[name]));
        using var inflate = new DeflateStream(packed, CompressionMode.Decompress);
        var ico = new MemoryStream();
        inflate.CopyTo(ico);
        ico.Position = 0;
        return new Icon(ico, Forms.SystemInformation.SmallIconSize);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _menu.IsOpen = false;
        _icon.Visible = false;
        _icon.Icon?.Dispose();
        _icon.Dispose();
        _listener.Dispose();
        if (Current == this) Current = null;
    }
}
