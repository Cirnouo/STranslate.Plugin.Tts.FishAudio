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
using static AsyncTestWait;
using static AccountRequestFixture;
using static ContextProxy;
using static RuntimeOverrideScopes;
using static StaTestHost;
using static TestAssertions;

internal static class StartupCreditSuite
{
    internal static async Task StartupCreditRefreshPreflightSkipsRequestAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        foreach (var apiKey in new[] { AppliedKey, "", "ABC", AppliedKey.ToUpperInvariant() })
        {
            network.Set(apiKey != AppliedKey);
            var settings = new Settings { ApiKey = apiKey };
            var (httpService, http) = TestHttpServiceProxy.Create();
            var logger = new TestLogger();
            using var plugin = new Main();

            plugin.Init(CreateContext(settings: settings, httpService: httpService, logger: logger));
            await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);

            AssertEqual(0, http.GetCallCount, "Invalid or offline keys skip both self and wallet requests");
            AssertEqual(false, plugin.GetOrCreateSettingsViewModel().IsApiKeyVerified, "Skipped checks cannot establish verification");
            AssertEqual(
                true,
                logger.Contains(LogLevel.Warning, "Startup credit refresh"),
                "Skipped startup credit refresh should be logged safely");
            if (!string.IsNullOrEmpty(apiKey))
                AssertEqual(false, logger.Contains(apiKey), "Startup credit refresh logs should not contain the API Key");
        }
    }

    internal static async Task StartupCreditRefreshRequestsOncePerInitializationAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey };
        var (httpService, http) = TestHttpServiceProxy.Create();
        http.GetAsyncHandler = (url, _, _) => Task.FromResult(url switch
        {
            SelfUrl => ScopedWithBilling,
            WalletUrl => "{\"credit\":\"12.34\"}",
            _ => throw new InvalidOperationException("Unexpected startup GET"),
        });
        var context = CreateContext(settings: settings, httpService: httpService);
        using var plugin = new Main();

        plugin.Init(context);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);

        AssertEnumerableEqual(new[] { SelfUrl, WalletUrl }, http.GetUrls, "Check permissions before obtaining credit");

        plugin.Init(context);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);

        AssertEnumerableEqual(new[] { SelfUrl, WalletUrl, SelfUrl, WalletUrl }, http.GetUrls,
            "Each initialization checks self once before making one permitted wallet request");
        foreach (var (url, options) in http.GetOptionsByUrl)
        {
            AssertEqual(TimeSpan.FromSeconds(15), options?.Timeout, $"Use the account timeout for {url}");
            var headers = AssertHeaders(options, "Startup account requests require authorization");
            AssertEqual($"Bearer {AppliedKey}", headers["Authorization"], "Both routes use the same key snapshot");
        }
    }

    internal static async Task CompletedStartupCreditRefreshAppliesWhenSettingsViewModelIsCreatedAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey };
        var (httpService, http) = TestHttpServiceProxy.Create();
        http.GetAsyncHandler = (url, _, _) => Task.FromResult(url switch
        {
            SelfUrl => ScopedWithBilling,
            WalletUrl => "{\"credit\":\"23.45\"}",
            _ => throw new InvalidOperationException("Unexpected startup GET"),
        });
        using var plugin = new Main();

        plugin.Init(CreateContext(settings: settings, httpService: httpService));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var viewModel = plugin.GetOrCreateSettingsViewModel();

        AssertEqual("23.45", viewModel.UserCredit, "A completed startup credit result should be visible when settings first opens");
        AssertEqual(true, viewModel.IsApiKeyVerified, "Verification must match the accepted startup result");
        AssertEqual(false, viewModel.ShowValidationSuccess, "Startup credit refresh should not display validation feedback");
        AssertEqual(false, viewModel.IsLoadingCredit, "A completed startup credit result should not leave the refresh state busy");
    }

    internal static async Task PendingStartupCreditRefreshLocksSettingsUntilCompletionAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey };
        var selfStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSelf = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var creditStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCredit = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (httpService, http) = TestHttpServiceProxy.Create();
        http.GetAsyncHandler = (url, _, _) =>
        {
            if (url == SelfUrl)
            {
                selfStarted.TrySetResult();
                return releaseSelf.Task;
            }
            if (url == WalletUrl)
            {
                creditStarted.TrySetResult();
                return releaseCredit.Task;
            }

            throw new InvalidOperationException("Unexpected startup GET");
        };
        using var plugin = new Main();

        plugin.Init(CreateContext(settings: settings, httpService: httpService));
        await selfStarted.Task.WaitAsync(RegressionExecution.Timeout);
        var viewModel = plugin.GetOrCreateSettingsViewModel();
        AssertEnumerableEqual(new[] { SelfUrl }, http.GetUrls, "Never request credit before self grants permission");
        AssertEqual(true, viewModel.IsLoadingCredit && viewModel.IsApiKeyInputLocked, "The key is locked throughout the self request");
        AssertEqual(false, viewModel.RefreshCreditCommand.CanExecute(null) || viewModel.ValidateApiKeyCommand.CanExecute(null),
            "Both manual actions share the startup gate");
        releaseSelf.SetResult(ScopedWithBilling);
        await creditStarted.Task.WaitAsync(RegressionExecution.Timeout);
        AssertEqual(false, plugin.PendingStartupTask.IsCompleted, "Main.Init should return without waiting for startup credit refresh");
        AssertEnumerableEqual(new[] { SelfUrl, WalletUrl }, http.GetUrls, "An explicit grant permits exactly one wallet request");
        AssertEqual(false, viewModel.ValidateApiKeyCommand.CanExecute(null), "The wallet phase still blocks manual validation");
        AssertEqual(true, viewModel.IsLoadingCredit, "Pending startup credit refresh should mark credit loading");
        AssertEqual(true, viewModel.IsApiKeyInputLocked, "Pending startup credit refresh should lock API Key input");
        AssertEqual(false, viewModel.IsApiKeyInputEnabled, "Pending startup credit refresh should disable API Key input");
        AssertEqual(false, viewModel.PasteApiKeyCommand.CanExecute(null), "Pending startup credit refresh should disable API Key paste");
        AssertEqual(false, viewModel.RefreshCreditCommand.CanExecute(null), "Pending startup credit refresh should disable manual credit refresh");

        releaseCredit.SetResult("{\"credit\":\"34.56\"}");
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        await WaitUntilAsync(() => !viewModel.IsLoadingCredit && !viewModel.IsApiKeyInputLocked,
            "startup credit attachment to complete");

        AssertEqual("34.56", viewModel.UserCredit, "Pending startup credit success should update the balance");
        AssertEqual(true, viewModel.IsApiKeyVerified, "Verification must match the accepted startup result");
        AssertEqual(false, viewModel.IsApiKeyInputLocked, "Startup credit completion should release the API Key lock");
        AssertEqual(true, viewModel.RefreshCreditCommand.CanExecute(null) && viewModel.ValidateApiKeyCommand.CanExecute(null),
            "Startup completion re-enables both manual commands");
        AssertEqual(false, viewModel.ShowValidationSuccess, "Startup credit completion should not display validation feedback");
    }

    internal static async Task FailedStartupCreditRefreshKeepsPlaceholderWithoutSnackbarAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        foreach (var failSelf in new[] { true, false })
        {
            var settings = new Settings { ApiKey = AppliedKey };
            var snackbar = new TestSnackbar();
            var logger = new TestLogger();
            var (httpService, http) = TestHttpServiceProxy.Create();
            http.GetAsyncHandler = (url, _, _) => url switch
            {
                SelfUrl when !failSelf => Task.FromResult(ScopedWithBilling),
                SelfUrl or WalletUrl => Task.FromException<string>(new TimeoutException($"request failed for {AppliedKey}")),
                _ => throw new InvalidOperationException("Unexpected startup GET"),
            };
            using var plugin = new Main();
            plugin.Init(CreateContext(snackbar, settings, httpService, logger: logger));
            await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
            var viewModel = plugin.GetOrCreateSettingsViewModel();

            AssertEnumerableEqual(failSelf ? new[] { SelfUrl } : new[] { SelfUrl, WalletUrl }, http.GetUrls,
                "Never fetch credit if the key check failed");
            AssertEqual("", viewModel.UserCredit, "A failed account check cannot supply a balance");
            AssertEqual(!failSelf, viewModel.IsApiKeyVerified, "A wallet timeout does not invalidate a verified key");
            AssertEqual(false, viewModel.ShowValidationSuccess || viewModel.HasValidationError, "Startup never publishes manual feedback");
            AssertEqual(null, snackbar.LastError, "Startup failures remain quiet");
            AssertEqual(true, logger.Contains(failSelf ? LogLevel.Warning : LogLevel.Error,
                failSelf ? "Startup key check failed" : "Startup credit refresh failed"),
                "Log the failing operation");
            AssertEqual(false, logger.Contains(AppliedKey), "Account failure logs should not contain the API Key");
        }
    }

    internal static async Task StartupDenialRetiresOnlyWalletPermissionAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        foreach (var status in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden })
        {
            var settings = new Settings { ApiKey = AppliedKey };
            var snackbar = new TestSnackbar();
            var (service, http) = TestHttpServiceProxy.Create();
            http.GetAsyncHandler = (url, _, _) => url switch
            {
                SelfUrl => Task.FromResult(ScopedWithBilling),
                WalletUrl => Task.FromException<string>(new HttpRequestException("Wallet denied", null, status)),
                _ => throw new InvalidOperationException("Unexpected startup GET"),
            };
            using var plugin = new Main();
            plugin.Init(CreateContext(snackbar, settings, service));
            await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
            var vm = plugin.GetOrCreateSettingsViewModel();
            AssertEqual(true, vm.IsApiKeyVerified && vm.IsBillingRestricted, "Wallet denial cannot revoke verified speech access");
            AssertEqual(false, vm.HasValidationError, "A wallet denial cannot reject the key");
            AssertEqual(true, vm.HasPermissionReport && vm.SpeechAccess == true, "Keep the verified speech result");
            AssertEqual(status == HttpStatusCode.Forbidden ? false : (bool?)null, vm.BalanceAccess,
                "A wallet authentication failure does not identify a missing permission");
            AssertEqual(status == HttpStatusCode.Forbidden, vm.HasMissingPermissions,
                "Only a wallet permission denial should suggest granting access");
            AssertEqual(new KeyPermissions(true, true, false), settings.CredentialIdentity.Permissions,
                "An explicit wallet denial overrides the advertised billing grant");
            await vm.RefreshCreditSilentlyAsync();
            AssertEnumerableEqual(new[] { SelfUrl, WalletUrl }, http.GetUrls, "The revoked grant cannot trigger another automatic request");
            AssertEqual(0, snackbar.ErrorCount, "Neither startup nor automatic refresh raises a snackbar");
        }
    }

    internal static async Task NullStartupCreditKeepsNotLoadedStateAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey };
        var (httpService, http) = TestHttpServiceProxy.Create();
        http.GetAsyncHandler = (url, _, _) => Task.FromResult(url switch
        {
            SelfUrl => ClassicWithBilling,
            WalletUrl => "{\"credit\":null}",
            _ => throw new InvalidOperationException("Unexpected startup GET"),
        });
        using var plugin = new Main();

        plugin.Init(CreateContext(settings: settings, httpService: httpService));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var viewModel = plugin.GetOrCreateSettingsViewModel();

        AssertEnumerableEqual(new[] { SelfUrl, WalletUrl }, http.GetUrls, "A classic key with explicit permission can read credit");
        AssertEqual("", viewModel.UserCredit, "A null startup credit value should keep the not-loaded placeholder state");
        AssertEqual(true, viewModel.IsApiKeyVerified, "A malformed wallet response does not revoke successful verification");
    }

    internal static async Task StartupCreditRefreshIgnoresResultAfterApiKeyChangesAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        foreach (var delaySelf in new[] { true, false })
        {
            var settings = new Settings { ApiKey = AppliedKey };
            var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var (httpService, http) = TestHttpServiceProxy.Create();
            http.GetAsyncHandler = (url, _, _) =>
            {
                if (url == (delaySelf ? SelfUrl : WalletUrl))
                {
                    started.TrySetResult();
                    return pending.Task;
                }

                return Task.FromResult(url switch
                {
                    SelfUrl => ScopedWithBilling,
                    WalletUrl => """{"credit":"45.67"}""",
                    _ => throw new InvalidOperationException("Unexpected startup GET"),
                });
            };
            using var plugin = new Main();
            plugin.Init(CreateContext(settings: settings, httpService: httpService));
            var viewModel = plugin.GetOrCreateSettingsViewModel();
            await started.Task.WaitAsync(RegressionExecution.Timeout);

            viewModel.ApiKey = DraftKey;
            if (delaySelf) viewModel.ApiKey = AppliedKey;
            pending.SetResult(delaySelf ? ScopedWithBilling : """{"credit":"45.67"}""");
            await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
            await WaitUntilAsync(() => !viewModel.IsLoadingCredit && !viewModel.IsApiKeyInputLocked,
                "changed-key startup attachment to release both operations");
            await viewModel.RefreshCreditSilentlyAsync();

            AssertEqual("", viewModel.UserCredit, "Startup credit result should be ignored after the API Key changes");
            AssertEqual(false, viewModel.IsApiKeyVerified, "Stale results cannot verify an edited credential");
            AssertEnumerableEqual(delaySelf ? new[] { SelfUrl } : new[] { SelfUrl, WalletUrl }, http.GetUrls,
                "An edited key cannot inherit permission, even when its original text returns");
        }
    }

    internal static async Task ReinitializedStartupCreditRefreshIgnoresOldCycleAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey };
        var releaseOldCredit = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (oldHttpService, oldHttp) = TestHttpServiceProxy.Create();
        oldHttp.GetAsyncHandler = (url, _, _) => url switch
        {
            SelfUrl => Task.FromResult(ScopedWithBilling),
            WalletUrl => releaseOldCredit.Task,
            _ => throw new InvalidOperationException("Unexpected startup GET"),
        };
        using var plugin = new Main();
        plugin.Init(CreateContext(settings: settings, httpService: oldHttpService));
        var oldStartupTask = plugin.PendingStartupTask;
        var oldViewModel = plugin.GetOrCreateSettingsViewModel();

        var (newHttpService, newHttp) = TestHttpServiceProxy.Create();
        newHttp.GetAsyncHandler = (url, _, _) => Task.FromResult(url switch
        {
            SelfUrl => ScopedWithBilling,
            WalletUrl => "{\"credit\":\"56.78\"}",
            _ => throw new InvalidOperationException("Unexpected startup GET"),
        });
        plugin.Init(CreateContext(settings: settings, httpService: newHttpService));
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var newViewModel = plugin.GetOrCreateSettingsViewModel();
        AssertEqual(false, ReferenceEquals(oldViewModel, newViewModel), "Reinitialization should replace the old settings ViewModel");
        AssertEqual("56.78", newViewModel.UserCredit, "The current initialization cycle should apply its credit result");

        releaseOldCredit.SetResult("{\"credit\":\"99.99\"}");
        await oldStartupTask.WaitAsync(RegressionExecution.Timeout);
        await WaitUntilAsync(() => !oldViewModel.IsLoadingCredit && !oldViewModel.IsApiKeyInputLocked,
            "old startup credit attachment to release its lock");

        AssertEqual("56.78", newViewModel.UserCredit, "An old initialization cycle should not overwrite current credit");
        AssertEqual(false, oldViewModel.IsApiKeyInputLocked, "The old initialization cycle should release its counted lock");
        AssertEqual(false, newViewModel.IsApiKeyInputLocked, "The current initialization cycle should release its counted lock");
    }

    internal static async Task ReinitializedStartupCreditRefreshRemainsActiveDuringReloadAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey };
        var releaseOldCredit = new TaskCompletionSource<string>();
        var (oldHttpService, oldHttp) = TestHttpServiceProxy.Create();
        oldHttp.GetAsyncHandler = (url, _, _) => url switch
        {
            SelfUrl => Task.FromResult(ScopedWithBilling),
            WalletUrl => releaseOldCredit.Task,
            _ => throw new InvalidOperationException("Unexpected startup GET"),
        };
        using var plugin = new Main();
        plugin.Init(CreateContext(settings: settings, httpService: oldHttpService));
        var oldStartupTask = plugin.PendingStartupTask;
        var oldViewModel = plugin.GetOrCreateSettingsViewModel();

        var (newHttpService, newHttp) = TestHttpServiceProxy.Create();
        newHttp.GetAsyncHandler = (url, _, _) => url switch
        {
            SelfUrl => Task.FromResult(ScopedWithBilling),
            WalletUrl => Task.FromException<string>(new TimeoutException("new startup credit failed")),
            _ => throw new InvalidOperationException("Unexpected startup GET"),
        };
        var newContext = CreateContext(settings: settings, httpService: newHttpService);
        ((ContextProxy)(object)newContext).OnLoad = () => releaseOldCredit.SetResult("{\"credit\":\"99.99\"}");

        plugin.Init(newContext);
        await oldStartupTask.WaitAsync(RegressionExecution.Timeout);
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        var newViewModel = plugin.GetOrCreateSettingsViewModel();
        await WaitUntilAsync(() => !oldViewModel.IsLoadingCredit && !oldViewModel.IsApiKeyInputLocked,
            "old startup credit lock to release during reload");

        AssertEqual("99.99", oldViewModel.UserCredit, "The old initialization should remain active until the replacement settings finish loading");
        AssertEqual("", newViewModel.UserCredit, "The old credit result should not flow into the replacement initialization");
    }

    internal static async Task DisposedSettingsViewModelIgnoresStartupCreditResultAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey };
        var releaseCredit = new TaskCompletionSource<string>();
        var (httpService, http) = TestHttpServiceProxy.Create();
        http.GetAsyncHandler = (url, _, cancellationToken) =>
        {
            if (url == SelfUrl) return Task.FromResult(ScopedWithBilling);
            if (url != WalletUrl)
                throw new InvalidOperationException("Unexpected startup GET");

            cancellationToken.Register(() => releaseCredit.SetResult("{\"credit\":\"67.89\"}"));
            return releaseCredit.Task;
        };
        using var plugin = new Main();
        plugin.Init(CreateContext(settings: settings, httpService: httpService));
        var viewModel = plugin.GetOrCreateSettingsViewModel();

        plugin.Dispose();
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        await WaitUntilAsync(() => !viewModel.IsLoadingCredit && !viewModel.IsApiKeyInputLocked,
            "disposed startup credit attachment to complete");

        AssertEqual("", viewModel.UserCredit, "Disposed settings ViewModel should ignore startup credit results");
        AssertEqual(false, viewModel.IsApiKeyVerified, "Verification must match the accepted startup result");
        AssertEqual(false, viewModel.IsApiKeyInputLocked, "Disposed startup credit attachment should still release its counted lock");
    }

    internal static async Task PublishedReplacementInvalidatesOldStartupCreditImmediatelyAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var releaseOldCredit = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var replacementPublished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePublicationWindow = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (oldHttpService, oldHttp) = TestHttpServiceProxy.Create();
        oldHttp.GetAsyncHandler = (url, _, _) => url switch
        {
            SelfUrl => Task.FromResult(ScopedWithBilling),
            WalletUrl => releaseOldCredit.Task,
            _ => throw new InvalidOperationException("Unexpected startup GET"),
        };
        using var plugin = new Main(
            (context, settings, settingsWriteLease, startupCreditRefreshCycle) =>
                new SettingsViewModel(
                    context,
                    settings,
                    clearCoverImageCacheAsync: null,
                    clearCoverImageCacheTimeout: null,
                    startupCreditRefreshCycle: startupCreditRefreshCycle,
                    settingsWriteLease: settingsWriteLease),
            initializationPublished: generation =>
            {
                if (generation != 2)
                    return;

                replacementPublished.TrySetResult();
                releasePublicationWindow.Task.WaitAsync(RegressionExecution.Timeout).GetAwaiter().GetResult();
            });
        plugin.Init(
            CreateContext(settings: new Settings { ApiKey = AppliedKey }, httpService: oldHttpService));
        var oldStartupTask = plugin.PendingStartupTask;
        var oldViewModel = plugin.GetOrCreateSettingsViewModel();

        var releaseNewCredit = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (newHttpService, newHttp) = TestHttpServiceProxy.Create();
        newHttp.GetAsyncHandler = (url, _, _) => url switch
        {
            SelfUrl => Task.FromResult(ScopedWithBilling),
            WalletUrl => releaseNewCredit.Task,
            _ => throw new InvalidOperationException("Unexpected startup GET"),
        };
        var reinitializeTask = Task.Run(() =>
            plugin.Init(
                CreateContext(settings: new Settings { ApiKey = DraftKey }, httpService: newHttpService)));
        await replacementPublished.Task.WaitAsync(RegressionExecution.Timeout);

        releaseOldCredit.SetResult("{\"credit\":\"99.99\"}");
        await oldStartupTask.WaitAsync(RegressionExecution.Timeout);
        await WaitUntilAsync(() => !oldViewModel.IsLoadingCredit && !oldViewModel.IsApiKeyInputLocked,
            "old startup credit observer to finish inside the publication window");
        var oldCreditDuringPublicationWindow = oldViewModel.UserCredit;

        releasePublicationWindow.SetResult();
        await reinitializeTask.WaitAsync(RegressionExecution.Timeout);
        var replacementInitCompletedWithCreditPending = !plugin.PendingStartupTask.IsCompleted;
        var newViewModel = plugin.GetOrCreateSettingsViewModel();
        releaseNewCredit.SetResult("{\"credit\":\"12.34\"}");
        await plugin.PendingStartupTask.WaitAsync(RegressionExecution.Timeout);
        await WaitUntilAsync(() => !newViewModel.IsLoadingCredit && !newViewModel.IsApiKeyInputLocked,
            "replacement startup credit observer to finish");

        AssertEqual("", oldCreditDuringPublicationWindow, "Publishing a replacement state should immediately invalidate the old startup credit result");
        AssertEqual(true, replacementInitCompletedWithCreditPending, "Replacement initialization should not wait for its startup credit request");
        AssertEqual("12.34", newViewModel.UserCredit, "The replacement startup credit result should remain active");
    }
}
