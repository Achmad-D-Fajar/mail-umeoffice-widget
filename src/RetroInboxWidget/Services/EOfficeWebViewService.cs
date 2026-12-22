using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using RetroInboxWidget.Core.Models;
using RetroInboxWidget.Core.Services;

namespace RetroInboxWidget.Services;

public sealed class EOfficeSyncResult
{
    public bool Success { get; init; }
    public bool SessionExpired { get; init; }
    public bool HasMorePages { get; init; }
    public int LastPageFetched { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;
    public IReadOnlyList<EOfficeItem> Items { get; init; } = Array.Empty<EOfficeItem>();
}

public sealed class EOfficeWebViewService
{
    public const string InboxUrl = "https://eofficev2.um.ac.id/inbox_mahasiswa";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly AppPaths _paths;
    private readonly EOfficeClassifier _classifier;
    private CoreWebView2Environment? _sharedEnvironment;
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    public EOfficeWebViewService(AppPaths paths, EOfficeClassifier classifier)
    {
        _paths = paths;
        _classifier = classifier;
    }

    public async Task<CoreWebView2Environment> GetSharedEnvironmentAsync()
    {
        if (_sharedEnvironment is not null)
        {
            return _sharedEnvironment;
        }

        _paths.EnsureDirectories();
        _sharedEnvironment = await CoreWebView2Environment.CreateAsync(
            browserExecutableFolder: null,
            userDataFolder: _paths.WebView2ProfileDir);
        return _sharedEnvironment;
    }

    public async Task<EOfficeSyncResult> SyncFromHiddenWebViewAsync(
        WebView2 hostWebView,
        FilterConfig filters,
        int startPage = 1,
        int pagesToFetch = 2,
        CancellationToken ct = default)
    {
        if (!await _syncLock.WaitAsync(0, ct))
        {
            return new EOfficeSyncResult { Success = false, ErrorMessage = "E-Office sync already running." };
        }

        try
        {
            var env = await GetSharedEnvironmentAsync();
            if (hostWebView.CoreWebView2 is null)
            {
                await hostWebView.EnsureCoreWebView2Async(env);
            }

            var core = hostWebView.CoreWebView2!;
            var navDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            void Handler(object? s, CoreWebView2NavigationCompletedEventArgs e)
            {
                navDone.TrySetResult(e.IsSuccess);
            }

            core.NavigationCompleted += Handler;
            try
            {
                core.Navigate(InboxUrl);
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(25));
                using var reg = timeoutCts.Token.Register(() => navDone.TrySetResult(false));
                await navDone.Task;
            }
            finally
            {
                core.NavigationCompleted -= Handler;
            }

            // Allow client scripts / DataTables to initialize.
            await Task.Delay(1200, ct);

            var pageCheck = await CheckInboxReadyAsync(core);
            if (!pageCheck.Ready)
            {
                return new EOfficeSyncResult
                {
                    Success = false,
                    SessionExpired = true,
                    ErrorMessage = pageCheck.Message
                };
            }

            // Switch DataTables length to 100 entries per page.
            await SetPageLength100Async(core, ct);

            var targetEndPage = Math.Max(startPage, startPage + pagesToFetch - 1);
            var currentPage = 1;
            var collectedRaw = new List<EOfficeRawRow>();
            bool hasMore = true;

            while (currentPage < startPage)
            {
                var moved = await GoToNextPageAsync(core, ct);
                if (!moved)
                {
                    hasMore = false;
                    return new EOfficeSyncResult
                    {
                        Success = true,
                        HasMorePages = false,
                        LastPageFetched = currentPage,
                        Items = Array.Empty<EOfficeItem>()
                    };
                }
                currentPage++;
            }

            while (currentPage <= targetEndPage)
            {
                var rows = await ExtractCurrentRowsAsync(core);
                collectedRaw.AddRange(rows);

                hasMore = await HasNextPageAsync(core);
                if (currentPage >= targetEndPage || !hasMore)
                {
                    break;
                }

                var moved = await GoToNextPageAsync(core, ct);
                if (!moved)
                {
                    hasMore = false;
                    break;
                }
                currentPage++;
            }

            var parsed = EOfficeParser.ParseFromRawRows(collectedRaw, DateTime.UtcNow).ToList();
            _classifier.ClassifyAll(parsed, filters);

            return new EOfficeSyncResult
            {
                Success = true,
                HasMorePages = hasMore,
                LastPageFetched = currentPage,
                Items = parsed
            };
        }
        catch (Exception ex)
        {
            return new EOfficeSyncResult
            {
                Success = false,
                ErrorMessage = ex.Message
            };
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task ClearSessionAsync(WebView2? hostWebView = null)
    {
        try
        {
            if (hostWebView?.CoreWebView2 is not null)
            {
                await hostWebView.CoreWebView2.Profile.ClearBrowsingDataAsync();
            }
        }
        catch
        {
            // Ignore cleanup errors if profile is busy.
        }
    }

    private static async Task<(bool Ready, string Message)> CheckInboxReadyAsync(CoreWebView2 core)
    {
        var currentUrl = core.Source ?? string.Empty;
        if (!currentUrl.Contains("eofficev2.um.ac.id/inbox_mahasiswa", StringComparison.OrdinalIgnoreCase))
        {
            return (false, "E-Office session expired. Sign in via UM SSO to refresh letters.");
        }

        const string script = """
            (() => {
              const table = document.querySelector('#inbox tbody tr');
              const title = document.title || '';
              if (table) return JSON.stringify({ ready: true, msg: '' });
              if (/just a moment|cloudflare|attention required/i.test(title)) {
                return JSON.stringify({ ready: false, msg: 'Browser verification needed. Open Sign in via UM SSO to complete it.' });
              }
              return JSON.stringify({ ready: false, msg: 'E-Office inbox table not loaded. Sign in via UM SSO.' });
            })();
            """;

        var json = UnwrapExecuteScriptString(await core.ExecuteScriptAsync(script));
        if (string.IsNullOrWhiteSpace(json))
        {
            return (false, "Could not read E-Office page state.");
        }

        using var doc = JsonDocument.Parse(json);
        var ready = doc.RootElement.TryGetProperty("ready", out var r) && r.GetBoolean();
        var msg = doc.RootElement.TryGetProperty("msg", out var m) ? m.GetString() ?? string.Empty : string.Empty;
        return (ready, msg);
    }

    private static async Task SetPageLength100Async(CoreWebView2 core, CancellationToken ct)
    {
        const string setScript = """
            (() => {
              const sel = document.querySelector('select[name="inbox_length"]');
              if (!sel) return 'missing';
              if (sel.value === '100') return 'already';
              sel.value = '100';
              sel.dispatchEvent(new Event('change', { bubbles: true }));
              return 'changed';
            })();
            """;

        var state = UnwrapExecuteScriptString(await core.ExecuteScriptAsync(setScript));
        if (state == "changed")
        {
            for (var i = 0; i < 16; i++)
            {
                await Task.Delay(400, ct);
                var countText = UnwrapExecuteScriptString(await core.ExecuteScriptAsync(
                    "String(document.querySelectorAll('#inbox tbody tr').length)"));
                if (int.TryParse(countText, out var count) && count > 10)
                {
                    await Task.Delay(350, ct);
                    break;
                }
            }
        }
    }

    private static async Task<IReadOnlyList<EOfficeRawRow>> ExtractCurrentRowsAsync(CoreWebView2 core)
    {
        const string extractScript = """
            (() => {
              const trs = Array.from(document.querySelectorAll('#inbox tbody tr'));
              const rows = trs.map(tr => {
                const tds = tr.querySelectorAll('td');
                if (tds.length < 4) return null;
                const numEl = tds[1].querySelector('.text-info');
                const fileEl = tds[3].querySelector('a.File') || Array.from(tds[3].querySelectorAll('a')).find(a => /file surat/i.test(a.textContent || ''));
                const lampEl = tds[3].querySelector('a[title="Lampiran Surat"]') || Array.from(tds[3].querySelectorAll('a')).find(a => /lampiran/i.test(a.textContent || ''));
                return {
                  dateHtml: tds[0].innerHTML || '',
                  dateText: (tds[0].innerText || '').trim(),
                  subjectHtml: tds[1].innerHTML || '',
                  subjectText: (tds[1].innerText || '').trim(),
                  letterNumber: numEl ? (numEl.innerText || '').trim() : '',
                  senderText: (tds[2].innerText || '').trim(),
                  fileUrl: fileEl ? (fileEl.getAttribute('href') || '') : '',
                  lampiranUrl: lampEl ? (lampEl.getAttribute('href') || '') : ''
                };
              }).filter(Boolean);
              return JSON.stringify(rows);
            })();
            """;

        var json = UnwrapExecuteScriptString(await core.ExecuteScriptAsync(extractScript));
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<EOfficeRawRow>();
        }

        return JsonSerializer.Deserialize<List<EOfficeRawRow>>(json, JsonOptions) ?? new List<EOfficeRawRow>();
    }

    private static async Task<bool> HasNextPageAsync(CoreWebView2 core)
    {
        var result = UnwrapExecuteScriptString(await core.ExecuteScriptAsync("""
            (() => {
              const next = document.querySelector('#inbox_next');
              if (!next) return 'false';
              return next.classList.contains('disabled') ? 'false' : 'true';
            })();
            """));
        return result == "true";
    }

    private static async Task<bool> GoToNextPageAsync(CoreWebView2 core, CancellationToken ct)
    {
        var beforeSig = UnwrapExecuteScriptString(await core.ExecuteScriptAsync(
            "(() => { const td = document.querySelector('#inbox tbody tr td:nth-child(2)'); return td ? td.innerText.trim() : ''; })()"));

        var clicked = UnwrapExecuteScriptString(await core.ExecuteScriptAsync("""
            (() => {
              const next = document.querySelector('#inbox_next');
              if (!next || next.classList.contains('disabled')) return 'false';
              const link = next.querySelector('a') || next;
              link.click();
              return 'true';
            })();
            """));

        if (clicked != "true")
        {
            return false;
        }

        for (var i = 0; i < 18; i++)
        {
            await Task.Delay(400, ct);
            var afterSig = UnwrapExecuteScriptString(await core.ExecuteScriptAsync(
                "(() => { const td = document.querySelector('#inbox tbody tr td:nth-child(2)'); return td ? td.innerText.trim() : ''; })()"));
            if (!string.IsNullOrEmpty(afterSig) && afterSig != beforeSig)
            {
                await Task.Delay(300, ct);
                return true;
            }
        }

        return false;
    }

    private static string UnwrapExecuteScriptString(string? rawResult)
    {
        if (string.IsNullOrWhiteSpace(rawResult) || rawResult == "null")
        {
            return string.Empty;
        }

        try
        {
            return JsonSerializer.Deserialize<string>(rawResult) ?? string.Empty;
        }
        catch
        {
            return rawResult;
        }
    }
}
