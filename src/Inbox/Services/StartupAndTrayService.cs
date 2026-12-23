using System.Drawing;
using System.Drawing.Drawing2D;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace Inbox.Services;

public sealed class StartupAndTrayService : IDisposable
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "Inbox";

    private WinForms.NotifyIcon? _notifyIcon;
    private Icon? _generatedIcon;
    private WinForms.ToolStripMenuItem? _lockMenuItem;
    private bool _disposed;

    public event Action? ShowRequested;
    public event Action? RefreshRequested;
    public event Action? ToggleLockRequested;
    public event Action? SettingsRequested;
    public event Action? ExitRequested;

    public void InitializeTray(bool isLocked)
    {
        if (_notifyIcon is not null) return;

        try
        {
            var streamInfo = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/inbox.ico"));
            if (streamInfo is not null)
            {
                using var s = streamInfo.Stream;
                _generatedIcon = new Icon(s);
            }
        }
        catch { }
        _generatedIcon ??= CreateWarmEnvelopeIcon();

        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("Show Widget", null, (_, _) => ShowRequested?.Invoke());
        menu.Items.Add("Refresh Now", null, (_, _) => RefreshRequested?.Invoke());
        _lockMenuItem = new WinForms.ToolStripMenuItem("Lock Position", null, (_, _) => ToggleLockRequested?.Invoke())
        {
            Checked = isLocked
        };
        menu.Items.Add(_lockMenuItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Settings & Accounts", null, (_, _) => SettingsRequested?.Invoke());
        menu.Items.Add("Exit", null, (_, _) => ExitRequested?.Invoke());

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _generatedIcon,
            Text = "Inbox",
            Visible = true,
            ContextMenuStrip = menu
        };
        _notifyIcon.DoubleClick += (_, _) => ShowRequested?.Invoke();
    }

    public void UpdateLockState(bool isLocked)
    {
        if (_lockMenuItem is not null)
        {
            _lockMenuItem.Checked = isLocked;
        }
    }

    public void UpdateUnreadTooltip(int unreadTotal)
    {
        if (_notifyIcon is null) return;
        _notifyIcon.Text = unreadTotal > 0
            ? $"Inbox ({unreadTotal} unread)"
            : "Inbox";
    }

    public static bool IsAutoStartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(AppName) is string val && !string.IsNullOrWhiteSpace(val);
        }
        catch
        {
            return false;
        }
    }

    public static void SetAutoStart(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null) return;

            if (enabled)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    key.SetValue(AppName, $"\"{exePath}\"");
                }
            }
            else
            {
                key.DeleteValue(AppName, throwOnMissingValue: false);
            }

            using var approved = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run");
            if (approved is not null)
            {
                if (enabled)
                    approved.SetValue(AppName, new byte[] { 0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
                else
                    approved.DeleteValue(AppName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Ignore registry write failures in restricted environments.
        }
    }

    public static bool CreateDesktopShortcut(out string shortcutPath, out string error)
    {
        shortcutPath = string.Empty;
        error = string.Empty;
        try
        {
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
            {
                error = "Could not determine executable path.";
                return false;
            }

            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
            {
                error = "Windows Script Host is unavailable.";
                return false;
            }

            dynamic shell = Activator.CreateInstance(shellType)!;
            var desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            shortcutPath = System.IO.Path.Combine(desktopDir, "Inbox.lnk");
            var shortcut = shell.CreateShortcut(shortcutPath);
            shortcut.TargetPath = exePath;
            shortcut.WorkingDirectory = System.IO.Path.GetDirectoryName(exePath) ?? string.Empty;
            shortcut.IconLocation = $"{exePath},0";
            shortcut.Description = "Inbox (Gmail + UM E-Office)";
            shortcut.Save();
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static Icon CreateWarmEnvelopeIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.None;
            g.Clear(Color.Transparent);

            // Outer warm espresso frame
            using var outerBrush = new SolidBrush(Color.FromArgb(74, 59, 44));
            g.FillRectangle(outerBrush, 2, 6, 28, 20);

            // Inner parchment envelope body
            using var bodyBrush = new SolidBrush(Color.FromArgb(250, 245, 235));
            g.FillRectangle(bodyBrush, 4, 8, 24, 16);

            // Warm terracotta top flap accent
            using var flapPen = new Pen(Color.FromArgb(110, 53, 44), 2);
            g.DrawLine(flapPen, 4, 9, 16, 18);
            g.DrawLine(flapPen, 28, 9, 16, 18);

            // Subtle warm wax seal square in center
            using var sealBrush = new SolidBrush(Color.FromArgb(156, 82, 59));
            g.FillRectangle(sealBrush, 13, 15, 6, 6);
        }

        var hIcon = bmp.GetHicon();
        return Icon.FromHandle(hIcon);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_notifyIcon is not null)
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _notifyIcon = null;
        }

        _generatedIcon?.Dispose();
        _generatedIcon = null;
    }
}
