// Keep the physical pipe writer independent of suites that temporarily redirect
// global Console.Out/Error while checking the in-process runner contract.
var physicalProtocolOutput = Console.Out;
try
{
    if (args is [RunnerContractSuite.GitFixtureMode])
        return RunnerContractSuite.RunGitFixture();
    if (RegressionChildHost.IsChildInvocation(args))
        return await RegressionChildHost.RunAsync(args, physicalProtocolOutput);
    if (args is ["--export-bindings", var reviewed])
        return await BindingExport.RunAsync(reviewed, physicalProtocolOutput);
    if (args is ["--collect-project-inputs", var commit])
        return await RegressionProjectCollector.RunAsync(commit, physicalProtocolOutput);
    if (args is ["--inspect-inputs", "--ignored", ..])
        return await IgnoredObservation.RunAsync(args, RegressionSource.FindSourceRoot(), physicalProtocolOutput);
    if (args is ["--inspect-inputs", "--worktree", ..])
        return await WorkObservation.RunAsync(args, RegressionSource.FindSourceRoot(), physicalProtocolOutput);
    if (args is ["--inspect-inputs", ..])
        return await RegressionInputObservation.RunAsync(args, RegressionSource.FindSourceRoot(),
            RegressionCatalog.Create(), physicalProtocolOutput);
    if (args is ["--collect-evidence", var report, var destination])
    {
        RegressionEvidenceCollector.Collect(report, destination);
        return 0;
    }
    if (RegressionCiVerifier.IsInvocation(args))
        return await RegressionCiVerifier.RunAsync(args);
    using var processHost = new RegressionProcessHost(progressOutput: physicalProtocolOutput);
    var legacy = await RegressionProcessHost.TryRunLegacyAsync(args, processHost);
    return legacy ?? await RegressionRunner.RunAsync(args, RegressionCatalog.Create(), processHost.ExecuteAsync, RegressionCiIdentity.Capture());
}
catch (Exception error)
{
    // Exception messages can contain private proof paths or fixture input.
    Console.Error.WriteLine($"Regression execution failed ({error.GetType().Name}).");
    return 1;
}
