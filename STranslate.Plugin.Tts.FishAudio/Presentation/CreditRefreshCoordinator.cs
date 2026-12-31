using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.FishAudio;
using Microsoft.Extensions.Logging;

namespace STranslate.Plugin.Tts.FishAudio.Presentation;

internal enum ValidationFeedback { None, Checking, Success, Rejected, Unverified }

internal sealed class CreditRefreshCoordinator : IDisposable
{
    private readonly IPluginContext _context;
    private readonly Settings _settings;
    private readonly Action<string> _setUserCredit;
    private readonly Action<Action> _runOnUiThread;
    private readonly Func<bool> _isDisposed;
    private readonly object _operationStateGate = new();
    private readonly OperationActivityCounter _apiKeyOperationState;
    private readonly OperationActivityCounter _creditOperationState;
    private StartupCreditRefreshCycle? _startupCreditRefreshCycle;
    private readonly Action<bool> _setVerified;
    private readonly Action<bool> _setBillingRestricted;
    private readonly Action<ValidationFeedback> _setFeedback;
    private readonly Action<KeyPermissions?> _setPermissions;
    private readonly TimeProvider _clock;
    private CancellationTokenSource? _credentialLifetime = new();
    private ITimer? _hideTimer;
    private long _feedbackVersion;
    private long _requestSequence;
    private long _lastBalanceSequence = -1;
    // A grant belongs only to the current in-memory credential generation, even for A → B → A.
    private CredentialIdentity? _billingGrant;
    private enum Request { Validate, Balance, AutomaticBalance }

    internal CreditRefreshCoordinator(
        IPluginContext context,
        Settings settings,
        Action<bool> setApiKeyInputLocked,
        Action<bool> setCreditLoading,
        Action<string> setUserCredit,
        Action<Action> runOnUiThread,
        Func<bool> isDisposed,
        Action<bool> setVerified,
        Action<bool> setBillingRestricted,
        Action<ValidationFeedback> setFeedback,
        TimeProvider? clock,
        Action<KeyPermissions?> setPermissions)
    {
        _context = context;
        _settings = settings;
        _setUserCredit = setUserCredit;
        _runOnUiThread = runOnUiThread;
        _isDisposed = isDisposed;
        _setVerified = setVerified;
        _setBillingRestricted = setBillingRestricted;
        _setFeedback = setFeedback;
        _setPermissions = setPermissions;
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

    internal Task ValidateApiKeyAsync() => RequestAsync(Request.Validate);

    internal Task RefreshCreditAsync() => RequestAsync(Request.Balance);

    internal Task RefreshCreditSilentlyAsync(CredentialIdentity? expected = null) =>
        RequestAsync(Request.AutomaticBalance, expected);

    internal void OnCredentialsChanged()
    {
        Volatile.Write(ref _billingGrant, null);
        InvalidateStartupCreditRefresh();
        RetireRequests(replace: true);
        ClearFeedback();
        _setVerified(false);
        _setBillingRestricted(false);
        _setPermissions(null);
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
        catch (AggregateException ex) { HostLog.Write(_context, log => log.LogWarning("Credit cancellation failed: {Type}", ex.GetType().Name)); }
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

    private async Task RequestAsync(Request request, CredentialIdentity? expected = null)
    {
        var manual = request != Request.AutomaticBalance;
        var validation = request == Request.Validate;
        var credential = _settings.CredentialIdentity;
        var key = _settings.ApiKey;
        if (expected is not null && !ReferenceEquals(credential, expected)) return;
        if (!manual && !ReferenceEquals(Volatile.Read(ref _billingGrant), credential)) return;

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
        var log = new OperationLog(_context, validation ? AudioOperation.Validation : AudioOperation.Credit);
        log.Started();
        // A finished request can still have a UI callback queued when the same key is verified again.
        long? validationVersion = null;
        bool IsCurrent() => !_isDisposed() && !token.IsCancellationRequested
            && (validationVersion is null || validationVersion == Volatile.Read(ref _feedbackVersion))
            && ReferenceEquals(_settings.CredentialIdentity, credential)
            && string.Equals(key, _settings.ApiKey, StringComparison.Ordinal);

        try
        {
            if (!IsCurrent()) return;
            if (validation)
            {
                Volatile.Write(ref _billingGrant, null);
                validationVersion = ClearFeedback();
                if (!IsCurrent()) return;
                _setVerified(false);
                // Keep known restrictions active until this key is checked again.
                if (IsCurrent()) _setPermissions(credential.Permissions);
            }

            if (!IsCurrent()) return;
            if (!FishAudioRequestPolicy.TryPreflightApiKey(_context, key, validation ? "API key validation" : "Credit refresh", manual, out var apiKey))
            {
                if (validation && IsCurrent())
                    _setFeedback(FishAudioRequestPolicy.IsNetworkAvailable() && !SettingsValidation.IsValidApiKeyFormat(key)
                        ? ValidationFeedback.Rejected : ValidationFeedback.Unverified);
                return;
            }

            if (validation)
            {
                _setFeedback(ValidationFeedback.Checking);
                if (!IsCurrent()) return;
                var permissions = await FishAudioApi.ReadPermissionsAsync(_context, apiKey, token);
                if (!IsCurrent()) { log.Cancelled(); return; }
                credential.Confirm(permissions);
                log.Completed();
                _runOnUiThread(() =>
                {
                    if (!IsCurrent()) return;
                    if (!ReferenceEquals(credential.Permissions, permissions))
                    {
                        _setFeedback(ValidationFeedback.None);
                        return;
                    }
                    if (permissions.CanSynthesize && permissions.CanReadBilling)
                        Volatile.Write(ref _billingGrant, credential);
                    _setBillingRestricted(!permissions.CanReadBilling);
                    if (!IsCurrent()) return;
                    _setPermissions(permissions);
                    if (!IsCurrent()) return;
                    if (!permissions.CanSynthesize)
                    {
                        _setFeedback(ValidationFeedback.Rejected);
                        if (IsCurrent())
                            _context.Snackbar.ShowError(_context.GetTranslation(FishAudioRequestPolicy.TtsRequiredKey));
                        return;
                    }

                    _setVerified(true);
                    if (IsCurrent()) ShowFeedback();
                });
                return;
            }

            if (!manual && !ReferenceEquals(Volatile.Read(ref _billingGrant), credential)) return;
            var blocked = credential.IsRejected ? FishAudioRequestPolicy.RejectedKey
                : credential.Permissions is { CanSynthesize: false } ? FishAudioRequestPolicy.TtsRequiredKey
                : credential.WalletAuthenticationFailed ? FishAudioRequestPolicy.RejectedKey
                : credential.IsBillingRestricted ? "STranslate_Plugin_Tts_FishAudio_Credit_Forbidden" : null;
            if (blocked is not null)
            {
                if (manual && IsCurrent()) _context.Snackbar.ShowError(_context.GetTranslation(blocked));
                return;
            }

            var sequence = Interlocked.Increment(ref _requestSequence);
            var result = await FishAudioApi.GetCreditAsync(_context, apiKey, token);
            if (!IsCurrent()) { log.Cancelled(); return; }
            log.Completed();
            _runOnUiThread(() =>
            {
                if (!IsCurrent()) return;
                PublishBalance(sequence, result.Credit);
            });
        }
        catch (Exception ex)
        {
            if (!IsCurrent()) { log.Cancelled(); return; }
            log.Failed(ex);
            var status = FishAudioRequestPolicy.Status(ex);
            if (validation && status == System.Net.HttpStatusCode.Unauthorized) credential.Reject();
            if (!validation && status is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
            {
                Interlocked.CompareExchange(ref _billingGrant, null, credential);
                credential.RevokeBilling(authenticationFailed: status == System.Net.HttpStatusCode.Unauthorized);
                _runOnUiThread(() =>
                {
                    if (!IsCurrent() || !credential.IsBillingRestricted) return;
                    _setBillingRestricted(true);
                    if (IsCurrent()) _setPermissions(credential.Permissions);
                });
            }
            if (manual)
            {
                _runOnUiThread(() =>
                {
                    if (!IsCurrent()) return;
                    if (!validation)
                    {
                        var failure = status switch
                        {
                            System.Net.HttpStatusCode.Forbidden => _context.GetTranslation("STranslate_Plugin_Tts_FishAudio_Credit_Forbidden"),
                            null when FishAudioRequestPolicy.IsTimeout(ex) => _context.GetTranslation("STranslate_Plugin_Tts_FishAudio_Credit_Timeout"),
                            _ => FishAudioRequestPolicy.GetUserFacingError(_context, ex, "STranslate_Plugin_Tts_FishAudio_Credit_Failed"),
                        };
                        _context.Snackbar.ShowError(failure);
                        return;
                    }
                    if (status == System.Net.HttpStatusCode.Unauthorized)
                        _setPermissions(credential.Permissions);
                    if (!IsCurrent()) return;
                    _setFeedback(status == System.Net.HttpStatusCode.Unauthorized
                        ? ValidationFeedback.Rejected : ValidationFeedback.Unverified);
                    if (!IsCurrent()) return;
                    var message = status switch
                    {
                        System.Net.HttpStatusCode.Forbidden => _context.GetTranslation("STranslate_Plugin_Tts_FishAudio_Validation_Forbidden"),
                        null when FishAudioRequestPolicy.IsTimeout(ex) => _context.GetTranslation("STranslate_Plugin_Tts_FishAudio_Validation_Timeout"),
                        _ => FishAudioRequestPolicy.GetUserFacingError(_context, ex, "STranslate_Plugin_Tts_FishAudio_Validation_Failed"),
                    };
                    _context.Snackbar.ShowError(message);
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

    private long ClearFeedback()
    {
        var version = Interlocked.Increment(ref _feedbackVersion);
        Interlocked.Exchange(ref _hideTimer, null)?.Dispose();
        _setFeedback(ValidationFeedback.None);
        return version;
    }

    private void ShowFeedback()
    {
        var version = Volatile.Read(ref _feedbackVersion);
        _setFeedback(ValidationFeedback.Success);

        // A tick already posted to the dispatcher cannot clear a newer result.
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
            await startupCreditRefreshCycle.SelfCompletion;
            if (!startupCreditRefreshCycle.Completion.IsCompleted)
            {
                // Retire authenticated voice work immediately if self denied model listing.
                // The wallet may still be waiting for its independent timeout.
                _runOnUiThread(() =>
                {
                    if (IsAttached(startupCreditRefreshCycle)) _setPermissions(_settings.CredentialIdentity.Permissions);
                });
            }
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

    private bool IsAttached(StartupCreditRefreshCycle cycle) =>
        cycle.IsCurrent(_settings) && !_isDisposed() && ReferenceEquals(_startupCreditRefreshCycle, cycle);

    private void ApplyStartupCreditResult(
        StartupCreditRefreshCycle startupCreditRefreshCycle,
        StartupAccount? result)
    {
        var credential = _settings.CredentialIdentity;
        bool Current() => IsAttached(startupCreditRefreshCycle);
        if (!Current()) return;
        if (result is null)
        {
            if (credential.IsRejected) _setPermissions(credential.Permissions);
            return;
        }

        var permissions = result.Permissions;
        if (permissions.CanSynthesize && permissions.CanReadBilling)
            Volatile.Write(ref _billingGrant, credential);
        _setBillingRestricted(!permissions.CanReadBilling);
        if (Current()) _setPermissions(permissions);
        if (Current() && result.Balance is { } balance) PublishBalance(0, balance.Credit);
        if (Current()) _setVerified(permissions.CanSynthesize);
    }

    public void Dispose()
    {
        _startupCreditRefreshCycle = null;
        RetireRequests(replace: false);
        Interlocked.Increment(ref _feedbackVersion);
        Interlocked.Exchange(ref _hideTimer, null)?.Dispose();
    }
}
