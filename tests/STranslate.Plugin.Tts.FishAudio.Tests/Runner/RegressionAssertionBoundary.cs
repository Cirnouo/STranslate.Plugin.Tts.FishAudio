using System.Text.Json;

// A partial or recovered failure remains a failure, but cannot prove where
// a fresh child may begin. Only the live supervisor can establish this fact.
internal sealed record RegressionAssertionBoundary(string RunId, string RequestId, string Partition,
    string FailedId, int ConfirmedCount)
{
    // Agreement between copies is necessary but does not establish that a
    // child produced a pristine suffix. Supervisor diagnostics belong to the parent.
    internal static bool HasOnlyChildResults(RegressionChildManifest snapshot) =>
        snapshot.Cases.All(item => item.InfrastructureCode is null && item.ChildRequestId is null &&
            item.ChildExitCode is null && item.ChildInfrastructureExceptionType is null &&
            item.SecondaryExceptionType is null && item.SecondaryFailureStage is null &&
            item.SlowActionWarnings == 0 && item.ActionOrdinal == 0 && item.QueueToEntryMilliseconds is null &&
            (item.Outcome == "failed" || (item.FailureStage is null && item.ExceptionType is null &&
                (item.Outcome == "passed" || (item.Outcome == "not-run" && item.ElapsedMilliseconds == 0)))));

    internal static RegressionAssertionBoundary? Confirm(RegressionChildRequest request, RegressionProcessWatchdog watchdog,
        int confirmed, RegressionChildManifest? observedFailure, RegressionChildManifest? observedFinal,
        RegressionChildManifest canonical)
    {
        if (request.LegacyArguments is not null || request.Probe is not null || !request.Source.Available ||
            !MatchesIdentity(request.Source) ||
            !watchdog.Ready || !watchdog.Final || watchdog.FailureStage is not null || !watchdog.Contiguous ||
            watchdog.CaseFinishedWithIncompleteRoot || confirmed == 0 || confirmed >= request.CaseIds.Length ||
            watchdog.CompletedCaseCount != confirmed || observedFailure is null || observedFinal is null ||
            canonical.Complete || (canonical.AssertionModule ?? canonical.QuickFailureModule) != typeof(RegressionChildHost).Module.ModuleVersionId ||
            observedFailure.AssertionModule != canonical.AssertionModule ||
            observedFailure.QuickFailureModule != canonical.QuickFailureModule ||
            canonical.Cases[confirmed - 1].Outcome != "failed")
            return null;

        // Only the child writer's exact records can prove an untouched suffix.
        // Deserialization alone could manufacture a missing outcome as "not-run".
        var failure = JsonSerializer.SerializeToUtf8Bytes(observedFailure, RegressionProcessProtocol.Options);
        var final = JsonSerializer.SerializeToUtf8Bytes(observedFinal, RegressionProcessProtocol.Options);
        if (!Same(canonical, observedFinal) || !Same(observedFailure.Cases, canonical.Cases) ||
            !MatchesRecord(RegressionProcessProtocol.SnapshotPath(request, confirmed), failure) ||
            !MatchesRecord(RegressionProcessProtocol.SnapshotPath(request, request.CaseIds.Length + 1), final) ||
            !MatchesRecord(request.ManifestPath, final))
            throw new InvalidDataException("invalid-final-child-snapshot");
        return new(request.RunId, request.RequestId, request.Partition, request.CaseIds[confirmed - 1], confirmed);

        static bool MatchesRecord(string path, byte[] expected)
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (input.Length != expected.Length) return false;
            var bytes = new byte[expected.Length];
            input.ReadExactly(bytes);
            return bytes.AsSpan().SequenceEqual(expected);
        }

        static bool MatchesIdentity(RegressionSourceIdentity source) => source.Dirty
            ? source.DirtyScopeRecorded && source.Commit is { Length: 40 or 64 } commit &&
              source.Tree is { Length: 40 or 64 } tree && commit.All(char.IsAsciiHexDigitLower) &&
              tree.All(char.IsAsciiHexDigitLower) && ProjectInputManifest.IsDigest(source.Fingerprint)
            : RegressionSource.HasConsistentCleanIdentity(source);

        static bool Same<T>(T a, T b) => JsonSerializer.Serialize(a, RegressionProcessProtocol.Options) ==
            JsonSerializer.Serialize(b, RegressionProcessProtocol.Options);
    }
}
