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
using static ContextProxy;
using static RuntimeOverrideScopes;
using static StaTestHost;
using static TestAssertions;

internal static class CreditRefreshSuite
{
    internal static async Task ManualCreditRefreshUsesPreflightAndLocksApiKeyInputAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var snackbar = new TestSnackbar();
        var logger = new TestLogger();
        var (httpService, http) = TestHttpServiceProxy.Create();
        var settings = new Settings { ApiKey = AppliedKey };
        var viewModel = new SettingsViewModel(
            CreateContext(snackbar, settings, httpService, logger: logger),
            settings);

        await viewModel.RefreshCreditCommand.ExecuteAsync(null);
        AssertEqual(
            "STranslate_Plugin_Tts_FishAudio_Network_Unavailable",
            snackbar.LastError,
            "Manual credit refresh should use the shared offline preflight");
        AssertEqual(0, http.GetCallCount, "Manual credit refresh should not call the API when offline");
        AssertEqual(true, logger.Contains(LogLevel.Warning, "Network unavailable"), "Offline manual refresh should be logged");

        network.Set(true);
        snackbar.Clear();
        var requestStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRequest = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        http.GetAsyncHandler = (_, _, _) =>
        {
            requestStarted.SetResult();
            return releaseRequest.Task;
        };

        var commandTask = viewModel.RefreshCreditCommand.ExecuteAsync(null);
        await requestStarted.Task.WaitAsync(RegressionExecution.Timeout);

        AssertEqual(true, viewModel.IsApiKeyInputLocked, "Manual credit refresh should lock API Key input while the request is running");
        AssertEqual(false, viewModel.PasteApiKeyCommand.CanExecute(null), "Paste API Key should be disabled while API Key input is locked");

        releaseRequest.SetResult("{\"credit\":\"4.56\"}");
        await commandTask.WaitAsync(RegressionExecution.Timeout);

        AssertEqual(false, viewModel.IsApiKeyInputLocked, "Manual credit refresh should unlock API Key input after the request completes");
        AssertEqual(true, viewModel.PasteApiKeyCommand.CanExecute(null), "Paste API Key should be enabled after API Key input unlocks");
    }

    internal static async Task ManualCreditRefreshSuccessShowsBalanceAndLatencyAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey };
        var (httpService, http) = TestHttpServiceProxy.Create();
        http.GetResponseJson = "{\"credit\":\"7.89\"}";
        var viewModel = new SettingsViewModel(CreateContext(settings: settings, httpService: httpService), settings);

        await viewModel.RefreshCreditCommand.ExecuteAsync(null);

        AssertEqual("7.89", viewModel.UserCredit, "Manual credit refresh should update credit balance");
        AssertEqual(true, viewModel.LatencyText.EndsWith(" ms", StringComparison.Ordinal), "Manual credit refresh should show latency text");
        AssertNotNull(viewModel.LatencyBrush, "Manual credit refresh should color the latency text");
        AssertEqual(TimeSpan.FromSeconds(15), http.LastGetOptions?.Timeout, "Credit refresh should set an explicit request timeout");
    }

    internal static async Task ManualCreditRefreshTimeoutShowsLocalizedErrorAndLogsAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey };
        var snackbar = new TestSnackbar();
        var logger = new TestLogger();
        var (httpService, http) = TestHttpServiceProxy.Create();
        http.GetException = new TimeoutException("request timed out");
        var viewModel = new SettingsViewModel(
            CreateContext(snackbar, settings, httpService, logger: logger),
            settings);

        await viewModel.RefreshCreditCommand.ExecuteAsync(null);

        AssertEqual(
            "STranslate_Plugin_Tts_FishAudio_Request_Timeout",
            snackbar.LastError,
            "Manual credit refresh timeout should show a localized timeout error");
        AssertEqual("", viewModel.LatencyText, "Manual credit refresh timeout should clear latency text");
        AssertEqual(false, viewModel.IsApiKeyInputLocked, "Manual credit refresh timeout should unlock API Key input");
        AssertEqual(true, logger.Contains(LogLevel.Error, "Credit refresh failed"), "Manual credit refresh timeout should be logged");
    }

    internal static async Task SilentCreditRefreshPreflightAndTimeoutOnlyLogAsync()
    {
        using var network = OverrideNetworkAvailability(false);
        var settings = new Settings { ApiKey = AppliedKey };
        var snackbar = new TestSnackbar();
        var logger = new TestLogger();
        var (httpService, http) = TestHttpServiceProxy.Create();
        var viewModel = new SettingsViewModel(
            CreateContext(snackbar, settings, httpService, logger: logger),
            settings);

        await viewModel.RefreshCreditSilentlyAsync();

        AssertEqual(null, snackbar.LastError, "Silent credit refresh preflight failure should not show a snackbar");
        AssertEqual(0, http.GetCallCount, "Silent credit refresh should not call the API when offline");
        AssertEqual(true, logger.Contains(LogLevel.Warning, "Network unavailable"), "Silent offline refresh should be logged");

        network.Set(true);
        http.GetException = new TimeoutException("request timed out");
        await viewModel.RefreshCreditSilentlyAsync();

        AssertEqual(null, snackbar.LastError, "Silent credit refresh timeout should not show a snackbar");
        AssertEqual(true, logger.Contains(LogLevel.Error, "Credit refresh failed"), "Silent credit refresh timeout should be logged");
    }

    internal static async Task ValidationFeedbackTracksCurrentRequestAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings { ApiKey = AppliedKey };
        var clock = new ManualStreamingTimeProvider();
        var (service, http) = TestHttpServiceProxy.Create();
        var snackbar = new TestSnackbar();
        using var vm = new SettingsViewModel(CreateContext(snackbar, settings, service), settings, null, null,
            creditTimeProvider: clock);
        foreach (var (ms, color) in new[] { (300, "#FF4CAF50"), (301, "#FFFF9800"), (800, "#FFFF9800"), (801, "#FFF44336") })
        {
            http.GetAsyncHandler = (_, _, _) =>
            {
                clock.Advance(TimeSpan.FromMilliseconds(ms));
                return Task.FromResult("{\"credit\":\"0\"}");
            };
            await vm.RefreshCreditCommand.ExecuteAsync(null);
            AssertEqual(true, vm.IsApiKeyVerified, "Zero balance is a valid response");
            AssertEqual($"{ms} ms", vm.LatencyText, "Report this request's elapsed time");
            AssertEqual(color, vm.LatencyBrush?.Color.ToString(), "Latency must use the inclusive color thresholds");
            clock.Advance(TimeSpan.FromMilliseconds(3999));
            AssertEqual($"{ms} ms", vm.LatencyText, "Feedback stays visible until four seconds");
            clock.Advance(TimeSpan.FromMilliseconds(1));
            AssertEqual("", vm.LatencyText, "Both labels must hide together");
            AssertEqual(null, vm.LatencyBrush, "Retire the transient color");
            AssertEqual("0", vm.UserCredit, "Hiding feedback preserves the balance");
            AssertEqual(true, vm.IsApiKeyVerified, "Hiding feedback preserves the gate");
        }

        await vm.RefreshCreditCommand.ExecuteAsync(null);
        var queued = new List<Action>();
        var previous = SettingsViewModel.UiThreadInvokerOverride;
        try
        {
            SettingsViewModel.UiThreadInvokerOverride = queued.Add;
            clock.Advance(TimeSpan.FromSeconds(4));
        }
        finally { SettingsViewModel.UiThreadInvokerOverride = previous; }
        AssertEqual(1, queued.Count, "One expiry owns the two labels");
        await vm.RefreshCreditCommand.ExecuteAsync(null);
        queued.Single()();
        AssertEqual("801 ms", vm.LatencyText, "An old queued callback cannot hide a newer validation");

        foreach (var response in new[] { "null", "{}", "{\"credit\":\" \"}", "not-json" })
        {
            snackbar.Clear();
            http.GetAsyncHandler = (_, _, _) => Task.FromResult(response);
            await vm.RefreshCreditCommand.ExecuteAsync(null);
            AssertEqual(false, vm.IsApiKeyVerified, "Malformed replies cannot verify the account");
            AssertEqual("", vm.LatencyText, "A failed retry must remove the earlier feedback");
            AssertEqual("STranslate_Plugin_Tts_FishAudio_Validation_Failed", snackbar.LastError, "Use a safe localized error");
        }
    }

    internal static async Task ChangedCredentialRejectsLateValidationAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        var settings = new Settings();
        var (service, http) = TestHttpServiceProxy.Create();
        using var vm = new SettingsViewModel(CreateContext(settings: settings, httpService: service), settings);
        AssertEqual(false, vm.RefreshCreditCommand.CanExecute(null), "An empty field cannot start validation");
        vm.ApiKey = AppliedKey;
        var release = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken captured = default;
        http.GetAsyncHandler = (_, _, token) =>
        {
            captured = token;
            return release.Task;
        };
        var pending = vm.RefreshCreditCommand.ExecuteAsync(null);
        AssertEqual(false, vm.RefreshCreditCommand.CanExecute(null), "No duplicate submit while pending");
        await vm.RefreshCreditCommand.ExecuteAsync(null).WaitAsync(RegressionExecution.Timeout);
        AssertEqual(1, http.GetCallCount, "A direct duplicate submit must not start a second request");
        vm.ApiKey = DraftKey;
        vm.ApiKey = AppliedKey;
        AssertEqual(true, captured.IsCancellationRequested, "Retire the old credential even if the text returns");
        release.SetResult("{\"credit\":\"4.50\"}");
        await pending.WaitAsync(RegressionExecution.Timeout);
        AssertEqual("", vm.UserCredit, "Ignore stale balances");
        AssertEqual(false, vm.IsApiKeyVerified, "Late success must not verify a replacement key");
        AssertEqual("", vm.LatencyText, "Late success must not show feedback");

        http.GetAsyncHandler = (_, _, _) => Task.FromResult("{\"credit\":\"1\"}");
        await vm.RefreshCreditSilentlyAsync();
        AssertEqual("1", vm.UserCredit, "Silent refresh updates the balance");
        AssertEqual("", vm.LatencyText, "Silent refresh must not show feedback");
        AssertEqual(false, vm.IsApiKeyVerified, "Silent post-playback refresh cannot pass the manual gate");
        await vm.RefreshCreditCommand.ExecuteAsync(null);
        AssertEqual(true, vm.IsApiKeyVerified, "Manual validation verifies the current account");
        vm.ClearApiKeyCommand.Execute(null);
        AssertEqual("", vm.UserCredit, "Clear resets account information");
        AssertEqual(false, vm.IsApiKeyVerified, "Clear revokes verification");
        AssertEqual("", vm.LatencyText, "Clear removes feedback immediately");
    }

    internal static async Task OverlappingChecksPreserveLatestSuccessfulBalanceAsync()
    {
        using var network = OverrideNetworkAvailability(true);
        foreach (var silentSucceeds in new[] { true, false })
        {
            var settings = new Settings { ApiKey = AppliedKey };
            var (service, http) = TestHttpServiceProxy.Create();
            var clock = new ManualStreamingTimeProvider();
            using var vm = new SettingsViewModel(CreateContext(settings: settings, httpService: service),
                settings, null, null, creditTimeProvider: clock);
            var manual = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var silent = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            http.GetAsyncHandler = (_, _, _) => http.GetCallCount == 1 ? manual.Task : silent.Task;
            var first = vm.RefreshCreditCommand.ExecuteAsync(null);
            var second = vm.RefreshCreditSilentlyAsync();
            if (silentSucceeds) silent.SetResult("{\"credit\":\"2\"}");
            else silent.SetException(new TimeoutException());
            await second.WaitAsync(RegressionExecution.Timeout);
            AssertEqual(true, vm.IsApiKeyInputLocked, "The pending manual request owns a lock");
            AssertEqual(false, vm.IsApiKeyVerified, "Only a successful validation can open the gate");
            AssertEqual("", vm.LatencyText, "A silent result does not display feedback");
            manual.SetResult("{\"credit\":\"3\"}");
            await first.WaitAsync(RegressionExecution.Timeout);
            AssertEqual(silentSucceeds ? "2" : "3", vm.UserCredit, "Keep the newest successful balance");
            AssertEqual(true, vm.IsApiKeyVerified, "The manual result still verifies the key");
            AssertEqual("0 ms", vm.LatencyText, "The manual request owns its latency");
            AssertEqual(false, vm.IsApiKeyInputLocked, "The final response releases the lock");
        }
    }
}
