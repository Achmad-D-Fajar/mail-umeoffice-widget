using System.Net;
using System.Text.RegularExpressions;
using Inbox.Core.Models;

namespace Inbox.Services;

public static partial class ReaderHtmlTemplate
{
    [GeneratedRegex(@"<script\b[^<]*(?:(?!<\/script>)<[^<]*)*<\/script>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled)]
    private static partial Regex ScriptTagRegex();

    [GeneratedRegex(@"<iframe\b[^>]*>.*?<\/iframe>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled)]
    private static partial Regex IframeTagRegex();

    [GeneratedRegex(@"\son[a-z]+\s*=\s*(""[^""]*""|'[^']*'|[^\s>]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex EventHandlerAttrRegex();

    [GeneratedRegex(@"javascript\s*:", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex JavascriptUriRegex();

    public static string BuildEmailDocument(GmailItem item, RetroThemeConfig theme, bool preferPlainText = false)
    {
        var safeContent = !preferPlainText && !string.IsNullOrWhiteSpace(item.BodyHtml)
            ? SanitizeHtml(item.BodyHtml)
            : $"<pre class=\"plain-body\">{WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(item.BodyPlain) ? item.Snippet : item.BodyPlain)}</pre>";

        var css = BuildStylesheet(theme);

        return $$"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
              <meta charset="utf-8" />
              <meta name="viewport" content="width=device-width, initial-scale=1" />
              <meta name="description" content="Inbox message reader view" />
              <title>{{WebUtility.HtmlEncode(item.Subject)}}</title>
              <style>
            {{css}}
              </style>
            </head>
            <body>
              <main class="reader-shell">
                <article class="mail-content">
                  {{safeContent}}
                </article>
              </main>
            </body>
            </html>
            """;
    }

    public static string BuildStylesheet(RetroThemeConfig theme)
    {
        var uiFont = CssSafeFont(theme.UiFontFamily, "Segoe UI");
        var monoFont = CssSafeFont(theme.MonoFontFamily, "Consolas");
        var colorScheme = IsDarkHex(theme.Surface) ? "dark" : "light";

        return $$"""
            /* Hallmark · shape: app screen · genre: editorial · theme: {{theme.Name}} (by request) · v2.0.0 */
            /* critique: single-surface warm retro reader sheet with tokenized theme colors, crisp focus rings, and clipped horizontal overflow */

            :root {
              color-scheme: {{colorScheme}};
              --color-surface: {{theme.Surface}};
              --color-surface-alt: {{theme.SurfaceAlt}};
              --color-ink: {{theme.InkPrimary}};
              --color-muted: {{theme.InkMuted}};
              --color-rule: {{theme.Rule}};
              --color-accent: {{theme.Accent}};
              --color-selection: {{theme.SelectionBg}};
              --color-focus: {{theme.FocusRing}};
              --font-ui: "{{uiFont}}", system-ui, sans-serif;
              --font-mono: "{{monoFont}}", ui-monospace, monospace;
            }

            ::selection {
              background: var(--color-selection);
              color: var(--color-ink);
            }

            html {
              scrollbar-color: var(--color-muted) var(--color-surface-alt);
            }

            html,
            body {
              margin: 0;
              padding: 0;
              overflow-x: clip;
              background: var(--color-surface);
              color: var(--color-ink);
              font-family: var(--font-ui);
              font-size: 16px;
              line-height: 1.55;
            }

            .reader-shell {
              max-width: 72ch;
              margin: 0 auto;
              padding: 20px 24px 32px;
            }

            .mail-content {
              overflow-wrap: break-word;
              min-width: 0;
            }

            .mail-content img {
              max-width: 100%;
              height: auto;
            }

            .mail-content table {
              max-width: 100% !important;
              border-collapse: collapse;
            }

            .mail-content a {
              color: var(--color-accent);
              text-decoration: underline;
              text-underline-offset: 2px;
            }

            .mail-content a:focus-visible,
            .mail-content button:focus-visible {
              outline: 2px dotted var(--color-focus);
              outline-offset: 2px;
            }

            .mail-content a:active,
            .mail-content button:active {
              opacity: 0.72;
            }

            .plain-body {
              margin: 0;
              white-space: pre-wrap;
              font-family: var(--font-mono);
              font-size: 0.875rem;
              line-height: 1.55;
              color: var(--color-ink);
            }

            blockquote {
              margin: 12px 0;
              padding-left: 12px;
              border-left: 2px solid var(--color-rule);
              color: var(--color-muted);
            }

            @media (prefers-reduced-motion: reduce) {
              *, *::before, *::after {
                animation-duration: 0.01ms !important;
                transition-duration: 0.01ms !important;
              }
            }
            """;
    }

    public static string SanitizeHtml(string html)
    {
        var cleaned = ScriptTagRegex().Replace(html, string.Empty);
        cleaned = IframeTagRegex().Replace(cleaned, string.Empty);
        cleaned = EventHandlerAttrRegex().Replace(cleaned, string.Empty);
        cleaned = JavascriptUriRegex().Replace(cleaned, "#");
        return cleaned;
    }

    private static bool IsDarkHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return false;
        var s = hex.Trim().TrimStart('#');
        if (s.Length == 8) s = s[2..];
        if (s.Length != 6) return false;
        if (!int.TryParse(s[0..2], System.Globalization.NumberStyles.HexNumber, null, out var r) ||
            !int.TryParse(s[2..4], System.Globalization.NumberStyles.HexNumber, null, out var g) ||
            !int.TryParse(s[4..6], System.Globalization.NumberStyles.HexNumber, null, out var b))
        {
            return false;
        }
        return (0.299 * r + 0.587 * g + 0.114 * b) < 128;
    }

    private static string CssSafeFont(string? font, string fallback) =>
        string.IsNullOrWhiteSpace(font) ? fallback : font.Replace("\"", string.Empty).Replace(";", string.Empty).Trim();
}
