using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace ScribeLite.Models;

public enum JobState { Pending, Running, Done, Error, Canceled }

public sealed class QueueItem : INotifyPropertyChanged
{
    private static readonly Brush PendingBrush = ColorUtil.BrushFromHex("#FFBC9C92");
    private static readonly Brush RunningBrush = ColorUtil.BrushFromHex("#FFFF9A73");
    private static readonly Brush DoneBrush = ColorUtil.BrushFromHex("#FF63D48E");
    private static readonly Brush ErrorBrush = ColorUtil.BrushFromHex("#FFFF7B7B");
    private static readonly Brush CanceledBrush = ColorUtil.BrushFromHex("#FFBC9C92");

    public string FilePath { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public bool IsPdf { get; init; }
    public long SizeBytes { get; init; }

    private ImageSource? _thumb;
    public ImageSource? Thumb
    {
        get => _thumb;
        set
        {
            _thumb = value;
            Raise(nameof(Thumb));
            Raise(nameof(HasThumb));
            Raise(nameof(ShowPdfIcon));
        }
    }

    public bool HasThumb => _thumb is not null;
    public bool ShowPdfIcon => !HasThumb;

    public string SizeText => SizeBytes switch
    {
        < 1024 => $"{SizeBytes} B",
        < 1024 * 1024 => $"{SizeBytes / 1024.0:F1} KB",
        _ => $"{SizeBytes / 1024.0 / 1024.0:F1} MB"
    };

    private JobState _state = JobState.Pending;
    public JobState State
    {
        get => _state;
        set
        {
            if (_state == value) return;
            _state = value;
            Raise(nameof(State));
            Raise(nameof(StateText));
            Raise(nameof(StateBrush));
            Raise(nameof(IsPending));
            Raise(nameof(IsRunning));
            Raise(nameof(IsDone));
            Raise(nameof(IsError));
            Raise(nameof(IsCanceled));
        }
    }

    public bool IsPending => State == JobState.Pending;
    public bool IsRunning => State == JobState.Running;
    public bool IsDone => State == JobState.Done;
    public bool IsError => State == JobState.Error;
    public bool IsCanceled => State == JobState.Canceled;

    public string StateText => State switch
    {
        JobState.Pending => "Queued",
        JobState.Running => "Reading…",
        JobState.Done => $"Done · {Duration.TotalSeconds:F1}s",
        JobState.Error => "Failed",
        JobState.Canceled => "Canceled",
        _ => ""
    };

    public Brush StateBrush => State switch
    {
        JobState.Running => RunningBrush,
        JobState.Done => DoneBrush,
        JobState.Error => ErrorBrush,
        _ => PendingBrush
    };

    public string ErrorText { get; set; } = "";
    public string Text { get; set; } = "";
    public int Pages { get; set; } = 1;
    public TimeSpan Duration { get; set; }
    public string LanguageTag { get; set; } = "";
    public string ModeName { get; set; } = "";

    public int CharCount => Text.Length;
    public int WordCount => string.IsNullOrWhiteSpace(Text) ? 0 : CountWords(Text);
    public int LineCount => string.IsNullOrWhiteSpace(Text) ? 0 : Text.Split('\n').Length;

    private static int CountWords(string text)
    {
        int count = 0;
        bool inWord = false;
        foreach (char c in text)
        {
            if (char.IsWhiteSpace(c)) inWord = false;
            else if (!inWord) { inWord = true; count++; }
        }
        return count;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise(string name) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
