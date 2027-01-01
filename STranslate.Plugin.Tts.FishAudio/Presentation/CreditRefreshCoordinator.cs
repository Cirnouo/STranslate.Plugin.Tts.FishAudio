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
    private readonly Action<ValidationFeedback> _publishFeedback;
    private ValidationFeedback _feedback;
    private void SetFeedback(ValidationFeedback value)
    {
        _feedback = value;
        _publishFeedback(value);
    }
    private readonly Action<KeyPermissions?> _setPermissions;
    private readonly TimeProvider _clock;
    private CancellationTokenSource? _credentialLifetime = new();
    private ITimer? _hideTimer;
    private ITimer? _editTimer;
    private long _feedbackVersion;
    private long _interactiveRevision;
    private long _requestSequence;
    private long _lastBalanceSequence = -1;
    // A grant belongs only to the current in-memory credential generation, even for A → B → A.
    private CredentialIdentity? _billingGrant;
    private enum Request { Validate, EditedKey, Balance, AutomaticBalance }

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
        _publishFeedback = setFeedback;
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

    internal Task ValidateApiKeyAsync()
    {
        CancelEditCheck();
        return RequestAsync(Request.Validate);
    }

    private void CancelEditCheck() => Interlocked.Exchange(ref _editTimer, null)?.Dispose();

    internal async Task CheckOnOpenAsync()
    {
        var credential = _settings.CredentialIdentity;
        CancellationToken token;
        lock (_operationStateGate)
        {
            if (_isDisposed() || _credentialLifetime is null || _editTimer is not null
                || !SettingsValidation.IsValidApiKeyFormat(_settings.ApiKey)) return;
            token = _credentialLifetime.Token;
        }

        var revision = credential.BeginCheck(_clock, onOpen: true);
        if (revision == 0) return;
        var permissions = await KeyInspection.CheckSilentlyAsync(_context, _settings, credential, revision,
            _clock, token, InspectionTrigger.PageOpen);
        if (permissions is not null || credential.IsRejected)
            PublishInspection(credential, revision, refreshBalance: false);
    }

    internal void PublishInspection(CredentialIdentity credential, long revision, bool refreshBalance)
    {
        bool Current() => !_isDisposed() && ReferenceEquals(credential, _settings.CredentialIdentity)
            && revision == credential.AccessRevision && revision >= _interactiveRevision;
        _runOnUiThread(() =>
        {
            if (!Current()) return;
            var permissions = credential.Permissions;
            var allowed = !credential.IsRejected && permissions is { CanSynthesize: true };
            var billing = allowed && !credential.IsBillingRestricted;
            Volatile.Write(ref _billingGrant, billing ? credential : null);
            if (_feedback == ValidationFeedback.Checking
                || (_feedback == ValidationFeedback.Success && !allowed)
                || (_feedback is ValidationFeedback.Rejected or ValidationFeedback.Unverified && allowed))
                ClearFeedback();
            if (Current()) _setVerified(allowed);
            if (Current()) _setBillingRestricted(credential.IsBillingRestricted);
            if (Current()) _setPermissions(permissions);
            if (!Current()) return;
            if (!billing) _setUserCredit("");
            else if (refreshBalance && revision == credential.Revision) _ = RefreshCreditSilentlyAsync(credential);
        });
    }

    internal void OnVoiceAuthenticationRejected(CredentialIdentity credential)
    {
        bool Current() => !_isDisposed() && ReferenceEquals(credential, _settings.CredentialIdentity)
            && credential.IsRejected;
        if (!Current()) return;
        Interlocked.CompareExchange(ref _billingGrant, null, credential);
        if (_feedback == ValidationFeedback.Success) ClearFeedback();
        if (Current()) _setVerified(false);
        if (Current()) _setBillingRestricted(false);
        if (Current()) _setPermissions(null);
        if (Current()) _setUserCredit("");
    }

    internal Task RefreshCreditAsync() => RequestAsync(Request.Balance);

    internal Task RefreshCreditSilentlyAsync(CredentialIdentity? expected = null) =>
        RequestAsync(Request.AutomaticBalance, expected);

    internal void OnCredentialsChanged()
    {
        CancelEditCheck();
        _interactiveRevision = 0;
        Volatile.Write(ref _billingGrant, null);
        InvalidateStartupCreditRefresh();
        RetireRequests(replace: true);
        ClearFeedback();
        _setVerified(false);
        _setBillingRestricted(false);
        _setPermissions(null);
        _setUserCredit("");

        var credential = _settings.CredentialIdentity;
        if (!SettingsValidation.IsValidApiKeyFormat(_settings.ApiKey)) return;
        lock (_operationStateGate)
        {
            if (_isDisposed() || _credentialLifetime is null) return;
            ITimer? timer = null;
            timer = _clock.CreateTimer(_ => _runOnUiThread(() =>
            {
                if (_isDisposed() || !ReferenceEquals(credential, _settings.CredentialIdentity)
                    || !ReferenceEquals(Interlocked.CompareExchange(ref _editTimer, null, timer), timer)) return;
                timer?.Dispose();
                _ = RequestAsync(Request.EditedKey, credential);
            }), null, TimeSpan.FromSeconds(1), Timeout.InfiniteTimeSpan);
            _editTimer = timer;
        }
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
        var identity = _settings.CredentialIdentity;
        if (!startupCreditRefreshCycle.IsCurrent(_settings))
        {
            // Speech can refresh permissions before a settings page exists.
            if (identity.Permissions is not null || identity.IsRejected)
                PublishInspection(identity, identity.AccessRevision, refreshBalance: false);
            if (startupCreditRefreshCycle.Owns(_settings) && !identity.IsRejected && !identity.IsBillingRestricted && identity.Permissions is { CanSynthesize: true }
                && startupCreditRefreshCycle.Completion.IsCompletedSuccessfully
                && startupCreditRefreshCycle.Completion.Result?.Balance is { } balance)
                PublishBalance(0, balance.Credit);
            return;
        }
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
        var validation = request is Request.Validate or Request.EditedKey;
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

        if (!_creditOperationState.Begin() && manual && request != Request.EditedKey)
        {
            EndCreditOperation();
            return;
        }
        BeginApiKeyOperation();
        var log = new OperationLog(_context, validation ? AudioOperation.Validation : AudioOperation.Credit);
        log.Started();
        // A finished request can still have a UI callback queued when the same key is verified again.
        long? validationVersion = null;
        var revision = validation ? credential.BeginCheck(_clock, interactive: true) : credential.Revision;
        bool IsCurrent() => !_isDisposed() && !token.IsCancellationRequested
            && credential.AccessRevision <= revision
            && (validationVersion is null || validationVersion == Volatile.Read(ref _feedbackVersion))
            && ReferenceEquals(_settings.CredentialIdentity, credential)
            && string.Equals(key, _settings.ApiKey, StringComparison.Ordinal);

        try
        {
            if (!IsCurrent()) return;
            if (validation)
            {
                Volatile.Write(ref _billingGrant, null);
                _interactiveRevision = revision;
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
                    SetFeedback(FishAudioRequestPolicy.IsNetworkAvailable() && !SettingsValidation.IsValidApiKeyFormat(key)
                        ? ValidationFeedback.Rejected : ValidationFeedback.Unverified);
                return;
            }

            if (validation)
            {
                SetFeedback(ValidationFeedback.Checking);
                if (!IsCurrent()) return;
                var (permissions, keyType) = await FishAudioApi.ReadPermissionsAsync(_context, apiKey, token);
                if (!IsCurrent()) { log.Cancelled(); return; }
                if (!credential.CompleteCheck(revision, _clock, permissions, keyType: keyType)) return;
                log.Completed();
                _runOnUiThread(() =>
                {
                    if (!IsCurrent()) return;
                    if (credential.Permissions is not { } current || current.CanSynthesize != permissions.CanSynthesize
                        || current.CanReadBilling != permissions.CanReadBilling)
                    {
                        SetFeedback(ValidationFeedback.None);
                        return;
                    }
                    if (permissions.CanSynthesize && permissions.CanReadBilling)
                        Volatile.Write(ref _billingGrant, credential);
                    if (!permissions.CanSynthesize || !permissions.CanReadBilling)
                        _setUserCredit("");
                    if (!IsCurrent()) return;
                    _setBillingRestricted(!permissions.CanReadBilling);
                    if (!IsCurrent()) return;
                    _setPermissions(permissions);
                    if (!IsCurrent()) return;
                    if (!permissions.CanSynthesize)
                    {
                        SetFeedback(ValidationFeedback.Rejected);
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
            if (!IsCurrent() || credential.IsRejected) { log.Cancelled(); return; }
            log.Completed();
            _runOnUiThread(() =>
            {
                if (!IsCurrent() || credential.IsRejected) return;
                PublishBalance(sequence, result.Credit);
            });
        }
        catch (Exception ex)
        {
            if (!IsCurrent() || !validation && credential.IsRejected) { log.Cancelled(); return; }
            log.Failed(ex);
            var status = FishAudioRequestPolicy.Status(ex);
            if (validation)
                credential.CompleteCheck(revision, _clock, null, status == System.Net.HttpStatusCode.Unauthorized);
            if (!validation && (status == System.Net.HttpStatusCode.Unauthorized
                || ex is PlatformAccessException { Reason: PlatformDenial.Billing }))
            {
                if (!credential.RevokeBilling(revision, authenticationFailed: status == System.Net.HttpStatusCode.Unauthorized)) return;
                Interlocked.CompareExchange(ref _billingGrant, null, credential);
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
                            null when FishAudioRequestPolicy.IsTimeout(ex) => _context.GetTranslation("STranslate_Plugin_Tts_FishAudio_Credit_Timeout"),
                            _ => FishAudioRequestPolicy.GetUserFacingError(_context, ex, "STranslate_Plugin_Tts_FishAudio_Credit_Failed"),
                        };
                        _context.Snackbar.ShowError(failure);
                        return;
                    }
                    if (status == System.Net.HttpStatusCode.Unauthorized)
                        _setPermissions(credential.Permissions);
                    if (!IsCurrent()) return;
                    SetFeedback(status == System.Net.HttpStatusCode.Unauthorized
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
            if (validation)
            {
                credential.CompleteCheck(revision, _clock, null);
                // An inconclusive manual check cannot permanently disable the
                // wallet for a type that skips all later automatic checks.
                if (IsCurrent() && credential.AccessRevision < revision && credential.IsClassic
                    && credential.Permissions is { CanSynthesize: true, CanReadBilling: true }
                    && !credential.IsBillingRestricted)
                    Volatile.Write(ref _billingGrant, credential);
            }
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
        SetFeedback(ValidationFeedback.None);
        return version;
    }

    private void ShowFeedback()
    {
        var version = Volatile.Read(ref _feedbackVersion);
        SetFeedback(ValidationFeedback.Success);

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
        bool Current() => IsAttached(startupCreditRefreshCycle) && !credential.IsRejected;
        if (!IsAttached(startupCreditRefreshCycle)) return;
        if (credential.IsRejected)
        {
            OnVoiceAuthenticationRejected(credential);
            return;
        }

        if (result is null) return;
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
        CancelEditCheck();
        Interlocked.Increment(ref _feedbackVersion);
        Interlocked.Exchange(ref _hideTimer, null)?.Dispose();
    }
}
