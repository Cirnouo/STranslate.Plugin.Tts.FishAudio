using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Model;
using System.Windows.Media;
using Microsoft.Extensions.Logging;

namespace STranslate.Plugin.Tts.FishAudio.Presentation;

internal sealed class CreditRefreshCoordinator : IDisposable
{
    private const long LatencyGoodMs = 300;
    private const long LatencyFairMs = 800;

    private static readonly SolidColorBrush BrushGood = FrozenBrush(0x4C, 0xAF, 0x50);
    private static readonly SolidColorBrush BrushFair = FrozenBrush(0xFF, 0x98, 0x00);
    private static readonly SolidColorBrush BrushPoor = FrozenBrush(0xF4, 0x43, 0x36);

    private static SolidColorBrush FrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private readonly IPluginContext _context;
    private readonly Settings _settings;
    private readonly Action<string> _setUserCredit;
    private readonly Action<string, SolidColorBrush?> _setLatency;
    private readonly Action<Action> _runOnUiThread;
    private readonly Func<bool> _isDisposed;
    private readonly object _operationStateGate = new();
    private readonly OperationActivityCounter _apiKeyOperationState;
    private readonly OperationActivityCounter _creditOperationState;
    private StartupCreditRefreshCycle? _startupCreditRefreshCycle;
    private readonly Action<bool> _setVerified;
    private readonly Action<bool> _setFailure;
    private readonly TimeProvider _clock;
    private CancellationTokenSource? _credentialLifetime = new();
    private ITimer? _hideTimer;
    private long _feedbackVersion;
    private long _requestSequence;
    private long _lastBalanceSequence = -1;

    internal CreditRefreshCoordinator(
        IPluginContext context,
        Settings settings,
        Action<bool> setApiKeyInputLocked,
        Action<bool> setCreditLoading,
        Action<string> setUserCredit,
        Action<string, SolidColorBrush?> setLatency,
        Action<Action> runOnUiThread,
        Func<bool> isDisposed,
        Action<bool> setVerified,
        Action<bool> setFailure,
        TimeProvider? clock)
    {
        _context = context;
        _settings = settings;
        _setUserCredit = setUserCredit;
        _setLatency = setLatency;
        _runOnUiThread = runOnUiThread;
        _isDisposed = isDisposed;
        _setVerified = setVerified;
        _setFailure = setFailure;
        _clock = clock ?? TimeProvider.System;
        _apiKeyOperationState = new OperationActivityCounter(
            _operationStateGate,
            setApiKeyInputLocked,
            runOnUiThread);
        _creditOperationState = new OperationActivityCounter(
            _operationStateGate,
            setCreditLoading,
            runOnUiThread);
    }

    internal Task RefreshCreditAsync() => FetchCreditAsync(manual: true);

    internal Task RefreshCreditSilentlyAsync() => FetchCreditAsync(manual: false);

    internal void OnCredentialsChanged()
    {
        InvalidateStartupCreditRefresh();
        RetireRequests(replace: true);
        ClearFeedback();
        _setVerified(false);
        _setUserCredit("");
    }

    private void RetireRequests(bool replace)
    {
        CancellationTokenSource? previous;
        lock (_operationStateGate)
        {
            previous = _credentialLifetime;
            if (previous is null) return;
            _credentialLifetime = replace ? new() : null;
        }

        try { previous.Cancel(); }
        catch (AggregateException ex) { _context.Logger?.LogWarning("Credit cancellation failed: {Type}", ex.GetType().Name); }
        finally { previous.Dispose(); }
    }

    internal void BeginApiKeyOperation()
    {
        _apiKeyOperationState.Begin();
    }

    internal void EndApiKeyOperation()
    {
        _apiKeyOperationState.End();
    }

    internal void AttachStartupCreditRefresh(StartupCreditRefreshCycle startupCreditRefreshCycle)
    {
        _startupCreditRefreshCycle = startupCreditRefreshCycle;
        if (startupCreditRefreshCycle.Completion.IsCompletedSuccessfully)
        {
            ApplyStartupCreditResult(
                startupCreditRefreshCycle,
                startupCreditRefreshCycle.Completion.GetAwaiter().GetResult());
            return;
        }

        BeginCreditOperation();
        BeginApiKeyOperation();
        _ = ObserveStartupCreditRefreshAsync(startupCreditRefreshCycle);
    }

    internal void InvalidateStartupCreditRefresh()
    {
        _startupCreditRefreshCycle = null;
    }

    private async Task FetchCreditAsync(bool manual)
    {
        CancellationToken token;
        lock (_operationStateGate)
        {
            if (_isDisposed() || _credentialLifetime is null) return;
            token = _credentialLifetime.Token;
        }

        if (!_creditOperationState.Begin() && manual)
        {
            EndCreditOperation();
            return;
        }
        BeginApiKeyOperation();
        var key = _settings.ApiKey;
        bool IsCurrent() => !_isDisposed() && !token.IsCancellationRequested
            && string.Equals(key, _settings.ApiKey, StringComparison.Ordinal);

        try
        {
            if (manual)
            {
                ClearFeedback();
                _setVerified(false);
            }

            if (!IsCurrent()) return;
            if (!FishAudioRequestPolicy.TryPreflightApiKey(_context, key, "Credit refresh", manual, out var apiKey))
            {
                if (manual && IsCurrent()) _setFailure(true);
                return;
            }

            var sequence = Interlocked.Increment(ref _requestSequence);
            var (result, ms) = await FishAudioApi.GetCreditAsync(_context, apiKey, token, _clock);
            _runOnUiThread(() =>
            {
                if (!IsCurrent()) return;
                PublishBalance(sequence, result.Credit);
                if (!manual || !IsCurrent()) return;
                _setVerified(true);
                if (IsCurrent()) ShowFeedback(ms);
            });
        }
        catch (Exception ex)
        {
            if (!IsCurrent()) return;
            _context.Logger?.LogError("Credit refresh failed: {ExceptionType}", ex.GetType().Name);
            if (manual)
            {
                _runOnUiThread(() =>
                {
                    if (!IsCurrent()) return;
                    _setFailure(true);
                    var error = FishAudioRequestPolicy.IsTimeout(ex)
                        ? FishAudioRequestPolicy.RequestTimeoutKey
                        : "STranslate_Plugin_Tts_FishAudio_Validation_Failed";
                    _context.Snackbar.ShowError(_context.GetTranslation(error));
                });
            }
        }
        finally
        {
            EndCreditOperation();
            EndApiKeyOperation();
        }
    }

    private void PublishBalance(long sequence, string credit)
    {
        // UI publications are ordered by request start. A later failure leaves
        // the last successful balance intact. Startup always precedes the UI.
        if (sequence <= _lastBalanceSequence) return;
        _lastBalanceSequence = sequence;
        _setUserCredit(credit);
    }

    private void BeginCreditOperation()
    {
        _creditOperationState.Begin();
    }

    private void EndCreditOperation()
    {
        _creditOperationState.End();
    }

    private void ClearFeedback()
    {
        Interlocked.Increment(ref _feedbackVersion);
        Interlocked.Exchange(ref _hideTimer, null)?.Dispose();
        _setFailure(false);
        _setLatency("", null);
    }

    private void ShowFeedback(long ms)
    {
        var version = Volatile.Read(ref _feedbackVersion);
        var brush = ms switch
        {
            <= LatencyGoodMs => BrushGood,
            <= LatencyFairMs => BrushFair,
            _ => BrushPoor,
        };
        _setLatency($"{ms} ms", brush);

        // Both pieces of feedback bind to the same transient value. A tick
        // already posted to the dispatcher cannot clear a newer result.
        lock (_operationStateGate)
        {
            if (_isDisposed() || version != _feedbackVersion) return;
            _hideTimer = _clock.CreateTimer(_ => _runOnUiThread(() =>
            {
                if (!_isDisposed() && version == Volatile.Read(ref _feedbackVersion))
                    ClearFeedback();
            }), null, TimeSpan.FromSeconds(4), Timeout.InfiniteTimeSpan);
        }
    }

    private async Task ObserveStartupCreditRefreshAsync(StartupCreditRefreshCycle startupCreditRefreshCycle)
    {
        try
        {
            var result = await startupCreditRefreshCycle.Completion;
            _runOnUiThread(() => ApplyStartupCreditResult(startupCreditRefreshCycle, result));
        }
        finally
        {
            _runOnUiThread(() =>
            {
                EndCreditOperation();
                EndApiKeyOperation();
            });
        }
    }

    private void ApplyStartupCreditResult(
        StartupCreditRefreshCycle startupCreditRefreshCycle,
        WalletCreditResponse? result)
    {
        if (!startupCreditRefreshCycle.IsActive
            || _isDisposed()
            || !ReferenceEquals(_startupCreditRefreshCycle, startupCreditRefreshCycle)
            || !string.Equals(_settings.ApiKey, startupCreditRefreshCycle.ApiKeySnapshot, StringComparison.Ordinal))
        {
            return;
        }

        if (result is null) return;
        PublishBalance(0, result.Credit);
        if (ReferenceEquals(_startupCreditRefreshCycle, startupCreditRefreshCycle))
            _setVerified(true);
    }

    public void Dispose()
    {
        _startupCreditRefreshCycle = null;
        RetireRequests(replace: false);
        Interlocked.Increment(ref _feedbackVersion);
        Interlocked.Exchange(ref _hideTimer, null)?.Dispose();
    }
}
