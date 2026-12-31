using STranslate.Plugin;
using STranslate.Plugin.Tts.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.Model;
using STranslate.Plugin.Tts.FishAudio.ViewModel;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

public sealed class TestSnackbar : ISnackbar
{
    public int ErrorCount { get; private set; }
    public string? LastError { get; private set; }
    public string? LastWarning { get; private set; }
    public string? LastSuccess { get; private set; }
    public string? LastInfo { get; private set; }
    public int InfoCount { get; private set; }
    public int SuccessCount { get; private set; }

    public void Show(string message, Severity severity, int duration, string? actionLabel, Action? action)
    {
    }

    public void ShowSuccess(string message, int duration)
    {
        LastSuccess = message;
        SuccessCount++;
    }

    public void ShowError(string message, int duration)
    {
        ErrorCount++;
        LastError = message;
    }

    public void ShowWarning(string message, int duration)
    {
        LastWarning = message;
    }

    public void ShowInfo(string message, int duration)
    {
        LastInfo = message;
        InfoCount++;
    }

    public void Clear()
    {
        LastInfo = null;
        InfoCount = 0;
        ErrorCount = 0;
        LastError = null;
        LastWarning = null;
        LastSuccess = null;
        SuccessCount = 0;
    }
}

public sealed class TestLogger : ILogger
{
    public bool ThrowOnWrite { get; set; }
    public LogLevel MinimumLevel { get; set; } = LogLevel.Trace;
    private readonly System.Collections.Concurrent.ConcurrentQueue<(LogLevel Level, string Message)> _entries = new();
    public IReadOnlyList<string> Messages => _entries.Select(e => e.Message).ToArray();

    public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= MinimumLevel && logLevel != LogLevel.None;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel)) return;
        if (ThrowOnWrite) throw new InvalidOperationException("Test host logger failed.");
        var fields = state is IEnumerable<KeyValuePair<string, object?>> items
            ? string.Join(" ", items.Where(pair => pair.Key != "{OriginalFormat}").Select(pair => pair.Value)) : "";
        _entries.Enqueue((logLevel, $"{formatter(state, exception)} {fields} {exception}"));
    }

    public bool Contains(LogLevel level, string messagePart) =>
        _entries.Any(e => e.Level == level && e.Message.Contains(messagePart, StringComparison.OrdinalIgnoreCase));

    public bool Contains(string messagePart) =>
        _entries.Any(e => e.Message.Contains(messagePart, StringComparison.OrdinalIgnoreCase));

    public int Count(LogLevel level) => _entries.Count(e => e.Level == level);

    private sealed class NullScope : IDisposable
    {
        public static readonly NullScope Instance = new();
        public void Dispose()
        {
        }
    }
}
