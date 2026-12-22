using Microsoft.Toolkit.Uwp.Notifications;

namespace RetroInboxWidget.Services;

public sealed class NotificationService : IDisposable
{
    private bool _initialized;

    public event Action<string, string>? NotificationActivated;

    public void Initialize()
    {
        if (_initialized) return;
        _initialized = true;

        try
        {
            ToastNotificationManagerCompat.OnActivated += args =>
            {
                var parsed = ToastArguments.Parse(args.Argument);
                if (parsed.TryGetValue("source", out var source) &&
                    parsed.TryGetValue("key", out var key))
                {
                    NotificationActivated?.Invoke(source, key);
                }
            };
        }
        catch
        {
            // Non-packaged toast registration can fail in rare sandboxed sessions.
        }
    }

    public void ShowNewEmailToast(string sourceBadge, string sender, string subject, string itemKey)
    {
        try
        {
            new ToastContentBuilder()
                .AddArgument("source", "gmail")
                .AddArgument("key", itemKey)
                .AddText($"{sourceBadge} - {Truncate(sender, 42)}")
                .AddText(Truncate(subject, 90))
                .SetToastScenario(ToastScenario.Default)
                .Show();
        }
        catch
        {
            // Toast failures must never disrupt background sync.
        }
    }

    public void ShowNewEOfficeToast(string categoryLabel, string sender, string subject, string itemKey)
    {
        try
        {
            new ToastContentBuilder()
                .AddArgument("source", "eoffice")
                .AddArgument("key", itemKey)
                .AddText($"E-Office ({categoryLabel})")
                .AddText(Truncate($"{subject} - {sender}", 96))
                .Show();
        }
        catch
        {
            // Toast failures must never disrupt background sync.
        }
    }

    public void ShowTestToast()
    {
        try
        {
            new ToastContentBuilder()
                .AddArgument("source", "test")
                .AddArgument("key", "test")
                .AddText("Retro Inbox Widget")
                .AddText("Notifications are working properly.")
                .Show();
        }
        catch
        {
            // Ignore in headless/non-interactive sessions.
        }
    }

    private static string Truncate(string text, int maxLen) =>
        string.IsNullOrEmpty(text) ? string.Empty : (text.Length <= maxLen ? text : text[..(maxLen - 3)] + "...");

    public void Dispose()
    {
        try
        {
            ToastNotificationManagerCompat.Uninstall();
        }
        catch
        {
            // Safe cleanup only if desired.
        }
    }
}
