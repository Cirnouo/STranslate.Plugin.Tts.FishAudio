using System.Text.Json;
using System.Text.Json.Serialization;
using FishAudioBuild;

internal sealed record RegisteredBinding(string Id, string Partition, string[] Requires, string[] After);
internal sealed record ReaderBinding(string Kind, string Subject, string Read, string CaseId)
{
    internal RegressionInputReader Reader => new(CaseId, Read);
}

internal sealed record BindingManifest(string Format, string Commit, string Tree, string Revision, string Configuration,
    string Sdk, string RunnerSha256, RegisteredBinding[] Cases, ReaderBinding[] Readers)
{
    internal const string Version = "registered-readers-v1";
    internal const string WithMethods = "registered-readers-v2";

    // Keep the canonical v1 shape byte-for-byte when the optional table is absent.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MethodMap? MethodBindings { get; init; }

    internal static BindingManifest Create(RegressionTree tree, string revision, string configuration, string sdk,
        string runnerSha256, IReadOnlyList<RegressionCase> registry)
    {
        RegressionCaseGraph.Validate(registry);
        var cases = registry.Select(item => new RegisteredBinding(item.Id, item.Partition,
            item.Requires.ToArray(), item.After.ToArray())).ToArray();
        var readers = RegressionInputObservation.Declarations().Concat(FlagInputs.Declarations())
            .Concat(DocumentFixtureCase.Declarations(registry)).Concat(PlaybackFixtureReaders.Declarations(registry)).ToArray();
        var result = new BindingManifest(Version, tree.Commit, tree.Tree, revision, configuration,
            sdk, runnerSha256, cases, readers);
        if (!result.Matches(tree, sdk)) throw new InvalidDataException();
        return result;
    }

    internal bool Matches(RegressionTree tree, string? sdk)
    {
        if (Format != (MethodBindings is null ? Version : WithMethods) || Commit != tree.Commit || Revision != Commit || Tree != tree.Tree ||
            Configuration != "Release" || Sdk != sdk || !System.Version.TryParse(Sdk, out _) ||
            !ProjectInputManifest.IsDigest(RunnerSha256)) return false;
        if (Cases.Length == 0 || Readers.Length == 0 || Cases.Any(item => item is null) || Readers.Any(item => item is null))
            throw new InvalidDataException();

        // Reuse the registry's identity, partition and edge checks on inert data.
        var descriptors = Cases.Select(item => new RegressionCase(item.Id, item.Partition, static () => Task.CompletedTask)
        {
            Requires = [.. item.Requires], After = [.. item.After]
        }).ToArray();
        RegressionCaseGraph.Validate(descriptors);
        MethodBindings?.Validate(tree, Cases);
        var ids = Cases.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var unique = new HashSet<ReaderBinding>();
        foreach (var item in Readers)
        {
            if (!ids.Contains(item.CaseId) || !unique.Add(item) || !RegressionSelection.IsSafeId(item.Read) ||
                (item.Kind switch
                {
                    "path" => !ProjectInputManifest.SafeName(item.Subject) || item.Subject.Length > 1024,
                    "rule" => !RegressionSelection.IsSafeId(item.Subject),
                    _ => true
                })) throw new InvalidDataException();
        }
        return true;
    }

    internal static BindingManifest Decode(byte[] payload)
    {
        if (payload.Length is 0 or > ProjectInputManifest.MaxBytes) throw new InvalidDataException();
        var value = JsonSerializer.Deserialize<BindingManifest>(payload, new JsonSerializerOptions
        {
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            MaxDepth = 12
        }) ?? throw new InvalidDataException();
        if (!payload.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(value))) throw new InvalidDataException();
        return value;
    }
}

internal sealed record BindingEvidence(string Digest, string Status, BindingManifest? Manifest = null)
{
    internal const string Folder = ".scratch/input-evidence/bindings";

    internal static BindingEvidence Load(RepositoryLayout location, string digest, RegressionTree endpoint, string? sdk)
    {
        if (digest == "-") return new(digest, "missing");
        if (digest == "unsupported") return new(digest, "unsupported");
        if (!ProjectInputManifest.IsDigest(digest)) throw new InvalidDataException();
        try
        {
            var path = location.OwnedPath($"{Folder}/{digest}.json");
            if (!File.Exists(path)) return new(digest, "missing");
            using var file = File.OpenRead(path);
            if (file.Length is 0 or > ProjectInputManifest.MaxBytes) return new(digest, "invalid");
            var bytes = new byte[(int)file.Length];
            file.ReadExactly(bytes);
            if (ProjectInputManifest.Digest(bytes) != digest) return new(digest, "digest-mismatch");
            var manifest = BindingManifest.Decode(bytes);
            if (sdk is null) return new(digest, "unresolved-sdk");
            return manifest.Matches(endpoint, sdk) ? new(digest, "recorded", manifest) : new(digest, "stale");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or
            JsonException or InvalidOperationException or RegressionSelectionException or ArgumentException)
        {
            return new(digest, "invalid");
        }
    }

    internal object Summary() => new
    {
        Digest, Status, Revision = Manifest?.Revision, Sdk = Manifest?.Sdk, RunnerSha256 = Manifest?.RunnerSha256,
        CaseCount = Manifest?.Cases.Length, ReaderCount = Manifest?.Readers.Length,
        MethodStatus = Manifest is null ? "unresolved" : Manifest.MethodBindings is null ? "not-recorded" : "recorded",
        MethodCoverage = Manifest?.MethodBindings?.Summary()
    };
}
