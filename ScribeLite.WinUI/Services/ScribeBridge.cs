using System.Diagnostics;
using System.Text.Json;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace ScribeLite.Services;

public sealed record ScribeLanguage(string Code, string DisplayName);

public sealed record ScribeOutcome(string Text, int Pages, TimeSpan Elapsed);

/// <summary>
/// Runs the vendored Scribe.js OCR engine inside a hidden WebView2 and exposes
/// it as a plain async C# API. All WebView2 calls must happen on the UI thread,
/// every public method here is awaited from the UI context (never ConfigureAwait(false)).
/// </summary>
public sealed class ScribeBridge
{
    private static readonly Dictionary<string, string> DisplayNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["eng"] = "English",
        ["deu"] = "German",
        ["fra"] = "French",
        ["spa"] = "Spanish",
        ["ita"] = "Italian",
        ["por"] = "Portuguese (incl. Brazilian)",
        ["nld"] = "Dutch",
        ["pol"] = "Polish",
        ["rus"] = "Russian",
        ["ukr"] = "Ukrainian",
        ["tur"] = "Turkish",
        ["chi_sim"] = "Chinese (Simplified)",
        ["chi_tra"] = "Chinese (Traditional)",
        ["jpn"] = "Japanese",
        ["kor"] = "Korean",
        ["ara"] = "Arabic",
        ["hin"] = "Hindi",
        ["vie"] = "Vietnamese",
        ["ces"] = "Czech",
        ["slk"] = "Slovak",
        ["ell"] = "Greek",
        ["heb"] = "Hebrew",
        ["tha"] = "Thai",
    };

    private const string HostName = "app.scribe";

    private readonly WebView2 _web;
    private readonly string _engineDir;
    private readonly string _inboxDir;
    private Task? _initTask;

    /// <summary>Raised (on the UI thread) with short human-readable progress text.</summary>
    public event EventHandler<string>? ProgressText;

    public ScribeBridge(WebView2 web)
    {
        _web = web;
        _engineDir = Path.Combine(AppContext.BaseDirectory, "ScribeEngine");
        _inboxDir = Path.Combine(_engineDir, "inbox");
        _web.WebMessageReceived += OnWebMessage;
    }

    /// <summary>Languages available from the bundled tessdata folder (no Windows packs needed).</summary>
    public static IReadOnlyList<ScribeLanguage> BundledLanguages
    {
        get
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "ScribeEngine", "tessdata");
            if (!Directory.Exists(dir)) return Array.Empty<ScribeLanguage>();
            return Directory.GetFiles(dir, "*.traineddata.gz")
                .Select(p => Path.GetFileName(p).Replace(".traineddata.gz", "", StringComparison.OrdinalIgnoreCase))
                .Where(code => code.Length > 0)
                .Select(code => new ScribeLanguage(code, DisplayNameFor(code)))
                .OrderBy(l => l.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public static string DisplayNameFor(string code)
    {
        if (DisplayNames.TryGetValue(code, out var name)) return name;
        return code.Replace('_', ' ');
    }

    public Task EnsureReadyAsync() => _initTask ??= InitAsync();

    private async Task InitAsync()
    {
        Directory.CreateDirectory(_inboxDir);

        string hostPage = Path.Combine(_engineDir, "scribe-host.html");
        if (!File.Exists(hostPage))
            throw new FileNotFoundException($"Scribe engine files missing: {hostPage}");

        await _web.EnsureCoreWebView2Async();
        _web.CoreWebView2.SetVirtualHostNameToFolderMapping(
            HostName, _engineDir, CoreWebView2HostResourceAccessKind.Allow);

        var navigated = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnNav(object? s, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (e.IsSuccess) navigated.TrySetResult(true);
            else navigated.TrySetException(new InvalidOperationException($"Engine page failed to load: {e.WebErrorStatus}"));
        }
        _web.CoreWebView2.NavigationCompleted += OnNav;
        try
        {
            _web.CoreWebView2.Navigate($"https://{HostName}/scribe-host.html");
            await navigated.Task;
        }
        finally
        {
            _web.CoreWebView2.NavigationCompleted -= OnNav;
        }

        // Wait for scribe.init({ocr:true}) inside the page (model + workers load).
        Exception? lastError = null;
        for (int i = 0; i < 120; i++)
        {
            await Task.Delay(1000);
            try
            {
                string raw = await _web.CoreWebView2.ExecuteScriptAsync(
                    "window.scribeBridge ? JSON.stringify(window.scribeBridge.isReady()) : null");
                if (raw == "null") continue;
                using var json = JsonDocument.Parse(raw);
                if (json.RootElement.TryGetProperty("ready", out var ready) && ready.GetBoolean())
                    return;
                if (json.RootElement.TryGetProperty("error", out var err))
                    lastError = new InvalidOperationException($"Scribe engine init failed: {err.GetString()}");
            }
            catch (Exception ex)
            {
                lastError = ex;
            }
        }
        throw lastError ?? new TimeoutException("Timed out waiting for the Scribe engine to initialize.");
    }

    /// <summary>
    /// OCR one file with Scribe.js. The file is staged into the engine inbox (same
    /// origin as the host page) so the page can fetch it; the staging copy is deleted after.
    /// Cancellation applies between steps, not mid-recognition.
    /// </summary>
    public async Task<ScribeOutcome> RecognizeAsync(
        string sourcePath, string fileName, string lang, string mode, CancellationToken ct)
    {
        await EnsureReadyAsync();
        ct.ThrowIfCancellationRequested();

        var sw = Stopwatch.StartNew();
        string stagedName = Guid.NewGuid().ToString("N") + Path.GetExtension(sourcePath);
        string stagedPath = Path.Combine(_inboxDir, stagedName);
        await Task.Run(() => File.Copy(sourcePath, stagedPath, overwrite: false));

        try
        {
            string args = JsonSerializer.Serialize(new
            {
                url = $"https://{HostName}/inbox/{stagedName}",
                fileName,
                lang,
                mode,
            });
            // No ConfigureAwait(false): ExecuteScriptAsync requires the UI thread.
            string raw = await _web.CoreWebView2.ExecuteScriptAsync($"window.scribeBridge.ocr({args})");
            using var json = JsonDocument.Parse(raw);
            var root = json.RootElement;
            if (!root.TryGetProperty("ok", out var ok) || !ok.GetBoolean())
            {
                string error = root.TryGetProperty("error", out var e) ? e.GetString() ?? "Unknown error" : "Unknown error";
                throw new InvalidOperationException(error);
            }
            string text = root.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
            int pages = root.TryGetProperty("pages", out var p) && p.TryGetInt32(out int n) && n > 0 ? n : 1;
            sw.Stop();
            return new ScribeOutcome(Normalize(text), pages, sw.Elapsed);
        }
        finally
        {
            try { File.Delete(stagedPath); } catch { }
        }
    }

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            string raw = e.TryGetWebMessageAsString();
            using var json = JsonDocument.Parse(raw);
            var root = json.RootElement;
            if (!root.TryGetProperty("type", out var type) || type.GetString() != "progress") return;

            string? text = null;
            if (root.TryGetProperty("progress", out var prog) && prog.TryGetDouble(out double d))
                text = $"Reading… {(int)Math.Round(d * 100)}%";
            else if (root.TryGetProperty("message", out var m) && m.GetString() is { Length: > 0 } s)
                text = s;
            else if (root.TryGetProperty("status", out var st) && st.GetString() is { Length: > 0 } s2)
                text = s2;

            if (text is not null) ProgressText?.Invoke(this, text);
        }
        catch
        {
            // progress is cosmetic, so never fail recognition because of it
        }
    }

    private static string Normalize(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var result = new List<string>(lines.Length);
        int blanks = 0;
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                if (++blanks > 2) continue;
                result.Add("");
            }
            else
            {
                blanks = 0;
                result.Add(line.TrimEnd());
            }
        }
        return string.Join("\n", result).Trim();
    }
}
