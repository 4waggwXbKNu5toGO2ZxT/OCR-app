using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using ScribeLite.Models;
using ScribeLite.Services;

namespace ScribeLite;

public sealed partial class MainWindow : Window, INotifyPropertyChanged
{
    private static readonly Regex AcceptedExtensions =
        new(@"\.(png|jpe?g|webp|bmp|gif|tiff?|pdf)$", RegexOptions.IgnoreCase);

    private readonly SemaphoreSlim _processingGate = new(1, 1);
    private CancellationTokenSource? _cts;
    private AppSettings _settings;
    private readonly ScribeBridge _scribe;
    private QueueItem? _selectedItem;
    private Brush? _dropZoneDefaultBrush;
    private DispatcherQueueTimer? _noticeTimer;
    private bool _initialized;
    private bool _tipShowing;

    private ObservableCollection<QueueItem> Items { get; set; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    private Brush _statusPillBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 188, 156, 146));
    public Brush StatusPillBrush
    {
        get => _statusPillBrush;
        set
        {
            _statusPillBrush = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusPillBrush)));
        }
    }

    public MainWindow()
    {
        InitializeComponent();

        _settings = SettingsStore.Load();

        // Window chrome
        Title = "ScribeLite · Local OCR";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"));
        SystemBackdrop = new MicaBackdrop { Kind = MicaKind.BaseAlt };

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = 1000;
            presenter.PreferredMinimumHeight = 640;
        }
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1180, 780));

        // Restore preferences
        RootGrid.RequestedTheme = ThemeFromName(_settings.Theme);
        ThemeCombo.SelectedIndex = _settings.Theme switch { "Light" => 1, "Dark" => 2, _ => 0 };
        ModeButtons.SelectedIndex = _settings.Mode == "speed" ? 0 : 1;

        // OCR engine (Scribe.js in a hidden WebView2)
        _scribe = new ScribeBridge(EngineView);
        _scribe.ProgressText += (_, text) =>
        {
            if (StatusRing.IsActive) StatusText.Text = text;
        };

        // Queue
        QueueList.ItemsSource = Items;
        UpdateQueueHeader();

        _dropZoneDefaultBrush = DropZoneCard.BorderBrush;

        EngineInfo.Text = "Scribe.js engine · starting…";

        if (!_settings.TipDismissed) ShowWelcomeTip();
        _initialized = true;

        PopulateLanguages();
        _ = InitEngineAsync();

        // files passed on the command line (open-with / drag onto exe)
        var launchFiles = Environment.GetCommandLineArgs()
            .Skip(1)
            .Where(a => File.Exists(a))
            .ToList();
        if (launchFiles.Count > 0)
            DispatcherQueue.TryEnqueue(() => AddPaths(launchFiles));
    }

    // Languages and settings

    private ScribeLanguage? SelectedLanguage => LangCombo.SelectedItem as ScribeLanguage;

    private async Task InitEngineAsync()
    {
        try
        {
            await _scribe.EnsureReadyAsync();
            EngineInfo.Text = "Scribe.js 0.15 · runs 100% locally";
        }
        catch (Exception ex)
        {
            EngineInfo.Text = "Scribe.js engine · failed to start";
            SettingsStore.AppendLog($"Scribe engine init failed: {ex}");
            Notice($"OCR engine failed to start: {ex.Message}", InfoBarSeverity.Error);
        }
    }

    private void PopulateLanguages()
    {
        try
        {
            var languages = ScribeBridge.BundledLanguages;
            LangCombo.ItemsSource = languages;

            if (languages.Count > 0)
            {
                var saved = languages.FirstOrDefault(l =>
                                string.Equals(l.Code, _settings.LanguageTag, StringComparison.OrdinalIgnoreCase))
                            ?? languages.FirstOrDefault(l => l.Code == "eng")
                            ?? languages[0];
                LangCombo.SelectedValue = saved.Code;
            }
            else
            {
                EngineInfo.Text = "Scribe.js engine · no language packs bundled";
                Notice(
                    "No OCR language packs found in ScribeEngine/tessdata. Reinstall the app.",
                    InfoBarSeverity.Warning);
            }
        }
        catch (Exception ex)
        {
            Notice($"Could not load OCR languages: {ex.Message}", InfoBarSeverity.Error);
        }
    }

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;
        _settings = _settings with { LanguageTag = LangCombo.SelectedValue as string ?? "" };
        SettingsStore.Save(_settings);
    }

    private void OnModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;
        _settings = _settings with { Mode = ModeButtons.SelectedIndex == 0 ? "speed" : "quality" };
        SettingsStore.Save(_settings);
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;
        string name = ThemeCombo.SelectedIndex switch { 1 => "Light", 2 => "Dark", _ => "System" };
        RootGrid.RequestedTheme = ThemeFromName(name);
        _settings = _settings with { Theme = name };
        SettingsStore.Save(_settings);
    }

    private static ElementTheme ThemeFromName(string name) => name switch
    {
        "Light" => ElementTheme.Light,
        "Dark" => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };

    // Status pill

    private void SetStatus(string state, string text)
    {
        StatusText.Text = text;
        StatusRing.IsActive = state == "busy";

        var color = state switch
        {
            "busy" => HexColor("#FF9A73"),
            "done" => HexColor("#63D48E"),
            "error" => HexColor("#FF7B7B"),
            _ => HexColor("#BC9C92"),
        };
        StatusPillBrush = new SolidColorBrush(color);
    }

    private static Windows.UI.Color HexColor(string hex) => ColorUtil.FromHex(hex);

    private static Brush? TryThemeBrush(string key)
    {
        try
        {
            if (Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush)
                return brush;
        }
        catch
        {
            // fall through to null so the caller keeps the current foreground
        }
        return null;
    }

    // Notifications

    private void Notice(string message, InfoBarSeverity severity = InfoBarSeverity.Informational)
    {
        _tipShowing = false;
        NoticeBar.Title = "";
        NoticeBar.Message = message;
        NoticeBar.Severity = severity;
        NoticeBar.IsOpen = true;

        if (severity == InfoBarSeverity.Informational)
        {
            _noticeTimer ??= DispatcherQueue.CreateTimer();
            _noticeTimer.Stop();
            _noticeTimer.Interval = TimeSpan.FromSeconds(4);
            _noticeTimer.Tick -= OnNoticeTimerTick;
            _noticeTimer.Tick += OnNoticeTimerTick;
            _noticeTimer.Start();
        }
        else
        {
            _noticeTimer?.Stop();
        }
    }

    private void OnNoticeTimerTick(object? sender, object e)
    {
        _noticeTimer?.Stop();
        NoticeBar.IsOpen = false;
    }

    private void OnNoticeClosed(InfoBar sender, object args)
    {
        _noticeTimer?.Stop();
        if (_tipShowing)
        {
            _tipShowing = false;
            _settings = _settings with { TipDismissed = true };
            SettingsStore.Save(_settings);
        }
    }

    private void ShowWelcomeTip()
    {
        _tipShowing = true;
        NoticeBar.Title = "Welcome back, chief";
        NoticeBar.Message = "Drop images or PDFs anywhere in the window, browse, or press Ctrl+V to paste straight from your clipboard.";
        NoticeBar.Severity = InfoBarSeverity.Informational;
        NoticeBar.IsOpen = true;
    }

    // Adding files

    private IntPtr Hwnd => WinRT.Interop.WindowNative.GetWindowHandle(this);

    private void AddPaths(IEnumerable<string> paths)
    {
        var all = paths.ToList();
        var seen = new HashSet<string>(Items.Select(i => i.FilePath), StringComparer.OrdinalIgnoreCase);
        var accepted = all.Where(p =>
        {
            try { return File.Exists(p) && AcceptedExtensions.IsMatch(p); }
            catch { return false; }
        }).Distinct(StringComparer.OrdinalIgnoreCase).Where(p => seen.Add(p)).ToList();

        int skipped = all.Count - accepted.Count;
        if (skipped > 0) Notice($"{skipped} file{(skipped == 1 ? "" : "s")} skipped: unsupported type.");
        if (accepted.Count == 0 && skipped == 0) Notice("No supported files found (images or PDFs).");
        if (accepted.Count == 0) return;

        foreach (var path in accepted)
        {
            long size = 0;
            try { size = new FileInfo(path).Length; } catch { }

            Enqueue(new QueueItem
            {
                FilePath = path,
                DisplayName = System.IO.Path.GetFileName(path),
                IsPdf = path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase),
                SizeBytes = size,
            });
        }
    }

    private void Enqueue(QueueItem item)
    {
        Items.Add(item);
        UpdateQueueHeader();
        // Fire-and-forget with logging so a background failure never goes silent.
        _ = LoadThumbAsync(item);
        _ = ProcessAllAsync().ContinueWith(
            t => SettingsStore.AppendLog($"ProcessAllAsync faulted: {t.Exception}"),
            TaskContinuationOptions.OnlyOnFaulted);
    }

    private async Task LoadThumbAsync(QueueItem item)
    {
        try
        {
            if (item.IsPdf)
            {
                var file = await StorageFile.GetFileFromPathAsync(item.FilePath);
                using var stream = await PdfUtil.RenderPdfThumbAsync(file);
                if (stream is null) return;
                var bitmap = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();
                await bitmap.SetSourceAsync(stream);
                item.Thumb = bitmap;
            }
            else
            {
                var file = await StorageFile.GetFileFromPathAsync(item.FilePath);
                using var stream = await file.OpenReadAsync();
                var bitmap = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage { DecodePixelWidth = 96 };
                await bitmap.SetSourceAsync(stream);
                item.Thumb = bitmap;
            }
        }
        catch
        {
            // thumbnails are cosmetic, so ignore failures
        }
    }

    private void UpdateQueueHeader()
    {
        QueueCountText.Text = Items.Count.ToString();
        ClearBtn.Visibility = Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // Paste, browse, drag and drop

    private async void PasteFromClipboard()
    {
        try
        {
            var content = Clipboard.GetContent();

            if (content.Contains(StandardDataFormats.StorageItems))
            {
                var items = await content.GetStorageItemsAsync();
                var paths = items.OfType<StorageFile>().Select(f => f.Path).ToList();
                if (paths.Count > 0)
                {
                    AddPaths(paths);
                    return;
                }
            }

            if (content.Contains(StandardDataFormats.Bitmap))
            {
                var reference = await content.GetBitmapAsync();
                await AddClipboardBitmapAsync(reference);
                return;
            }

            Notice("Nothing OCR-able in the clipboard. Copy an image or some files first.");
        }
        catch (Exception ex)
        {
            Notice($"Paste failed: {ex.Message}");
        }
    }

    private async Task AddClipboardBitmapAsync(RandomAccessStreamReference reference)
    {
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ScribeLite");
        Directory.CreateDirectory(dir);
        string path = System.IO.Path.Combine(dir, $"paste_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");

        // The clipboard bitmap stream is not a PNG file. Transcode it through
        // BitmapDecoder and BitmapEncoder so the queued .png is valid.
        using (var source = await reference.OpenReadAsync())
        {
            var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(source);
            using var outStream = new FileStream(path, FileMode.Create);
            var encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(
                Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId,
                outStream.AsRandomAccessStream());
            encoder.SetPixelData(
                Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
                Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,
                decoder.OrientedPixelWidth,
                decoder.OrientedPixelHeight,
                decoder.DpiX,
                decoder.DpiY,
                (await decoder.GetPixelDataAsync()).DetachPixelData());
            await encoder.FlushAsync();
        }

        Enqueue(new QueueItem
        {
            FilePath = path,
            DisplayName = $"Pasted image {DateTime.Now:H:mm:ss}",
            IsPdf = false,
            SizeBytes = new FileInfo(path).Length,
        });
        Notice("Pasted image queued.");
    }

    private async void BrowseAsync()
    {
        try
        {
            var picker = new FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
            foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif", ".tif", ".tiff", ".pdf" })
                picker.FileTypeFilter.Add(ext);

            var files = await picker.PickMultipleFilesAsync();
            if (files.Count > 0) AddPaths(files.Select(f => f.Path));
        }
        catch (Exception ex)
        {
            Notice($"Could not open the file picker: {ex.Message}");
        }
    }

    private void OnDropZoneTapped(object sender, TappedRoutedEventArgs e) => BrowseAsync();

    private void OnDropZoneKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter || e.Key == Windows.System.VirtualKey.Space)
        {
            e.Handled = true;
            BrowseAsync();
        }
    }

    private void OnDropZonePointerEnter(object sender, PointerRoutedEventArgs e)
        => DropZoneCard.BorderBrush = new SolidColorBrush(HexColor("#99FF9A73"));

    private void OnDropZonePointerExit(object sender, PointerRoutedEventArgs e)
        => DropZoneCard.BorderBrush = _dropZoneDefaultBrush;

    private void OnRootDragOver(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "Add to OCR queue";
        e.DragUIOverride.IsCaptionVisible = true;
        DropOverlay.Visibility = Visibility.Visible;
        e.Handled = true;
    }

    private void OnRootDragLeave(object sender, DragEventArgs e)
        => DropOverlay.Visibility = Visibility.Collapsed;

    private async void OnRootDrop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        try
        {
            if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            var items = await e.DataView.GetStorageItemsAsync();
            var paths = items.OfType<StorageFile>().Select(f => f.Path).ToList();
            if (paths.Count > 0) AddPaths(paths);
        }
        catch (Exception ex)
        {
            Notice($"Drop failed: {ex.Message}");
        }
    }

    private void OnPasteAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        PasteFromClipboard();
    }

    private void OnBrowseAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        BrowseAsync();
    }

    // Processing

    private async Task ProcessAllAsync()
    {
        if (!await _processingGate.WaitAsync(0)) return;

        try
        {
            using var cts = new CancellationTokenSource();
            _cts = cts;

            while (true)
            {
                var next = Items.FirstOrDefault(i => i.State == JobState.Pending);
                if (next is null) break;

                var language = SelectedLanguage;
                if (language is null)
                {
                    foreach (var item in Items.Where(i => i.State == JobState.Pending).ToList())
                    {
                        item.ErrorText = "No OCR language selected.";
                        item.State = JobState.Error;
                    }
                    if (_selectedItem is not null) ShowItem(_selectedItem);
                    Notice("Pick an OCR language first. None is bundled or selected.", InfoBarSeverity.Warning);
                    break;
                }

                bool quality = ModeButtons.SelectedIndex != 0;
                string langCode = language.Code;

                next.State = JobState.Running;
                CancelBtn.Visibility = Visibility.Visible;
                SetStatus("busy", $"Reading {next.DisplayName}…");

                try
                {
                    var outcome = await _scribe.RecognizeAsync(
                        next.FilePath, next.DisplayName, langCode, quality ? "quality" : "speed", cts.Token);

                    next.Text = outcome.Text;
                    next.Pages = outcome.Pages;
                    next.Duration = outcome.Elapsed;
                    next.LanguageTag = langCode;
                    next.ModeName = quality ? "quality" : "speed";
                    next.State = JobState.Done;

                    SetStatus("done", "Done");
                    if (_selectedItem is null || _selectedItem == next || DetailPanel.Visibility != Visibility.Visible)
                        ShowItem(next);
                }
                catch (OperationCanceledException)
                {
                    next.State = JobState.Canceled;
                    foreach (var item in Items.Where(i => i.State == JobState.Pending).ToList())
                        item.State = JobState.Canceled;
                    SetStatus("idle", "Stopped");
                    if (_selectedItem is not null) ShowItem(_selectedItem);
                    break;
                }
                catch (Exception ex)
                {
                    next.ErrorText = ex.Message;
                    next.State = JobState.Error;
                    SettingsStore.AppendLog($"OCR failed for '{next.FilePath}': {ex}");
                    Notice($"{next.DisplayName}: {ex.Message}", InfoBarSeverity.Error);
                    SetStatus("error", "Failed");
                    if (_selectedItem is null || _selectedItem == next) ShowItem(next);
                }
                finally
                {
                    CancelBtn.Visibility = Visibility.Collapsed;
                    UpdateQueueHeader();
                }
            }

            if (Items.Any() && Items.All(i => i.State is JobState.Done or JobState.Error or JobState.Canceled))
            {
                int done = Items.Count(i => i.State == JobState.Done);
                int failed = Items.Count(i => i.State == JobState.Error);
                SetStatus(failed > 0 ? "error" : "done",
                    failed > 0 ? $"{done} done · {failed} failed" : "Done");
            }
        }
        finally
        {
            _cts = null;
            CancelBtn.Visibility = Visibility.Collapsed;
            _processingGate.Release();
        }
    }

    private void OnCancelClicked(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        Notice("Stopping after the current step…");
    }

    private void OnRemoveItemClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not QueueItem item) return;
        if (item.IsRunning) return;

        Items.Remove(item);
        if (_selectedItem == item) ShowEmptyDetail();
        UpdateQueueHeader();
    }

    private void OnClearClicked(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        Items.Clear();
        ShowEmptyDetail();
        UpdateQueueHeader();
        SetStatus("idle", "Idle");
        Notice("Queue cleared.");
    }

    private void OnQueueSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (QueueList.SelectedItem is QueueItem item) ShowItem(item);
        else if (Items.Count == 0) ShowEmptyDetail();
    }

    // Detail pane

    private void ShowItem(QueueItem item)
    {
        _selectedItem = item;
        if (QueueList.SelectedItem != item) QueueList.SelectedItem = item;

        EmptyState.Visibility = Visibility.Collapsed;
        DetailPanel.Visibility = Visibility.Visible;

        DetailBadge.Text = item.IsPdf ? "PDF" : "IMG";
        DetailName.Text = item.DisplayName;

        string lang = string.IsNullOrEmpty(item.LanguageTag)
            ? "-"
            : item.LanguageTag.Replace('_', ' ').ToUpperInvariant();
        string mode = string.IsNullOrEmpty(item.ModeName) ? "-" : item.ModeName;
        DetailMeta.Text = $"{item.SizeText} · {mode} mode · {lang}";

        ChipChars.Text = $"{item.CharCount:N0} chars";
        ChipWords.Text = $"{item.WordCount:N0} words";
        ChipLines.Text = $"{item.LineCount:N0} lines";
        ChipPages.Text = $"{item.Pages} page{(item.Pages == 1 ? "" : "s")}";
        ChipTime.Text = item.Duration.TotalMilliseconds > 0
            ? $"{item.Duration.TotalSeconds:F1}s"
            : "-";

        ResultText.Foreground = item.State switch
        {
            JobState.Error => TryThemeBrush("BadBrush") ?? ResultText.Foreground,
            _ => TryThemeBrush("WarmTextBrush") ?? ResultText.Foreground,
        };

        ResultText.Text = item.State switch
        {
            JobState.Pending => "Queued, waiting for its turn.",
            JobState.Running => "Reading…",
            JobState.Canceled => "Canceled.",
            JobState.Error => $"OCR failed:\n\n{item.ErrorText}",
            _ => item.Text.Length == 0 ? "(no text found in this file)" : item.Text,
        };
    }

    private void ShowEmptyDetail()
    {
        _selectedItem = null;
        if (QueueList.SelectedItem is not null) QueueList.SelectedIndex = -1;
        EmptyState.Visibility = Visibility.Visible;
        DetailPanel.Visibility = Visibility.Collapsed;
    }

    // Result actions

    private void OnCopyClicked(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is not { State: JobState.Done } item || item.Text.Length == 0)
        {
            Notice("There's no finished text to copy yet.");
            return;
        }
        CopyToClipboard(item.Text);
        Notice("Copied to clipboard.");
    }

    private async void OnSaveClicked(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is not { State: JobState.Done } item)
        {
            Notice("There's no finished result to save yet.");
            return;
        }
        await SaveTextAsync(item.Text, System.IO.Path.GetFileNameWithoutExtension(item.DisplayName));
    }

    private void OnFolderClicked(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is not QueueItem item || !File.Exists(item.FilePath))
        {
            Notice("That file isn't on disk anymore.");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe")
            {
                Arguments = $"/select,\"{item.FilePath}\"",
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            Notice($"Could not open Explorer: {ex.Message}");
        }
    }

    private List<QueueItem> FinishedItems() =>
        Items.Where(i => i.State == JobState.Done && i.Text.Length > 0).ToList();

    private void OnCopyAllClicked(object sender, RoutedEventArgs e)
    {
        var finished = FinishedItems();
        if (finished.Count == 0)
        {
            Notice("No finished results to copy yet.");
            return;
        }

        CopyToClipboard(BuildExport(finished));
        Notice($"Copied {finished.Count} result{(finished.Count == 1 ? "" : "s")}.");
    }

    private async void OnSaveAllClicked(object sender, RoutedEventArgs e)
    {
        var finished = FinishedItems();
        if (finished.Count == 0)
        {
            Notice("No finished results to save yet.");
            return;
        }
        await SaveTextAsync(BuildExport(finished), "scribelite-export");
    }

    private static string BuildExport(List<QueueItem> items) =>
        string.Join("\n\n\n", items.Select(i => $"===== {i.DisplayName} =====\n\n{i.Text}"));

    private void CopyToClipboard(string text)
    {
        var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
        package.SetText(text);
        Clipboard.SetContent(package);
    }

    private async Task SaveTextAsync(string text, string suggestedName)
    {
        try
        {
            var picker = new FileSavePicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
            picker.SuggestedFileName = suggestedName;
            picker.DefaultFileExtension = ".txt";
            picker.FileTypeChoices.Add("Text document", new List<string> { ".txt" });

            var file = await picker.PickSaveFileAsync();
            if (file is null) return;

            await FileIO.WriteTextAsync(file, text);
            Notice($"Saved {file.Name}.");
        }
        catch (Exception ex)
        {
            Notice($"Save failed: {ex.Message}");
        }
    }
}
