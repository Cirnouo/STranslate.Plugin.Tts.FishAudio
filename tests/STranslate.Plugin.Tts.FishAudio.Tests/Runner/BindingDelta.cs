using FishAudioBuild;

internal sealed record BindingDelta(string Status, RegisteredBinding[]? AddedCases, RegisteredBinding[]? RemovedCases,
    string[]? ChangedCases, bool? CommonOrderChanged, ReaderBinding[]? AddedReads, ReaderBinding[]? RemovedReads)
{
    internal static BindingDelta Compare(BindingEvidence before, BindingEvidence after)
    {
        if (before.Manifest is not { } left || after.Manifest is not { } right)
            return new("unresolved", null, null, null, null, null, null);

        var first = left.Cases.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var second = right.Cases.ToDictionary(item => item.Id, StringComparer.Ordinal);
        var priorOrder = left.Cases.Where(item => second.ContainsKey(item.Id)).Select(item => item.Id);
        var nextOrder = right.Cases.Where(item => first.ContainsKey(item.Id)).Select(item => item.Id).ToArray();
        bool Changed(string id)
        {
            var a = first[id];
            var b = second[id];
            return a.Partition != b.Partition || !a.Requires.ToHashSet(StringComparer.Ordinal).SetEquals(b.Requires) ||
                !a.After.ToHashSet(StringComparer.Ordinal).SetEquals(b.After);
        }

        // Keep the original owners even when their source file or case has gone.
        return new("compared", right.Cases.Where(item => !first.ContainsKey(item.Id)).ToArray(),
            left.Cases.Where(item => !second.ContainsKey(item.Id)).ToArray(),
            nextOrder.Where(Changed).ToArray(), !priorOrder.SequenceEqual(nextOrder, StringComparer.Ordinal),
            right.Readers.Except(left.Readers).ToArray(), left.Readers.Except(right.Readers).ToArray());
    }
}

internal sealed record InspectionOptions(int Endpoints, string[]? Projects, string[]? Bindings, bool CompareSelection)
{
    internal static InspectionOptions Parse(string[] args)
    {
        if (args.Length < 3 || args[0] != "--inspect-inputs") throw new InvalidDataException();
        var offset = 3;
        if (offset < args.Length && !args[offset].StartsWith("--", StringComparison.Ordinal)) offset++;
        var endpoints = offset - 1;

        string[]? Section(string option)
        {
            if (offset == args.Length || args[offset] != option) return null;
            offset++;
            if (args.Length - offset < endpoints) throw new InvalidDataException();
            var values = args[offset..(offset + endpoints)];
            if (values.Any(value => !ProjectInputManifest.IsDigest(value) && value != "-" &&
                !(option == "--bindings" && value == "unsupported"))) throw new InvalidDataException();
            offset += endpoints;
            return values;
        }

        var projects = Section("--projects");
        var bindings = Section("--bindings");
        var compare = endpoints == 2 && offset < args.Length && args[offset] == "--compare-selection";
        if (compare) offset++;
        if (offset != args.Length) throw new InvalidDataException();
        return new(endpoints, projects, bindings, compare);
    }

    internal async Task<BindingEvidence?> LoadBindingsAsync(RepositoryLayout location, int index, RegressionTree endpoint)
    {
        if (Bindings is null) return null;
        var digest = Bindings[index];
        var sdk = digest is "-" or "unsupported" ? null : await BindingExport.PinnedSdkAsync(location.Root, endpoint);
        return BindingEvidence.Load(location, digest, endpoint, sdk);
    }
}
