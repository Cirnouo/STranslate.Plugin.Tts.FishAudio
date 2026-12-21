using System.Text;

// These names are fixed by the consuming contracts. Never use an input path
// from an old report, a child request or the caller's working directory.
internal sealed class DocumentFixture : RegressionFixture
{
    internal static readonly IReadOnlyList<DocumentFixture> Overviews = Array.AsReadOnly(
        UiLocales.All.Select(locale => new DocumentFixture("overview", locale, locale switch
        {
            "zh-cn" => "README.md",
            "zh-tw" => "docs/README.zh-TW.md",
            _ => $"docs/README.{locale}.md",
        })).ToArray());

    internal static readonly IReadOnlyList<DocumentFixture> Guides = Array.AsReadOnly<DocumentFixture>(
    [
        new("guide", "zh-cn", "docs/user-guide/README.md"),
        new("guide", "en", "docs/user-guide/README.en.md"),
        new("guide", "zh-tw", "docs/user-guide/README.zh-TW.md"),
        new("guide", "ja", "docs/user-guide/README.ja.md"),
        new("guide", "ko", "docs/user-guide/README.ko.md"),
    ]);

    internal static readonly IReadOnlyList<DocumentFixture> All = Array.AsReadOnly(Overviews.Concat(Guides).ToArray());

    private DocumentFixture(string kind, string locale, string path) : base($"{kind}-{locale}")
    {
        Locale = locale;
        SourcePath = path;
    }

    internal string Locale { get; }
    internal string SourcePath { get; }

    internal override RegressionFixtureLease Open(string? sourceRoot, string outputRoot)
    {
        if (sourceRoot is null || IgnoredScope.Resolve(sourceRoot, SourcePath) is not FileInfo file)
            throw new FileNotFoundException("missing-document");
        var lease = new RegressionFixtureLease();
        try
        {
            var stream = lease.Pin(sourceRoot, SourcePath);
            IgnoredScope.VerifyHandle(file, stream);
            lease.Capture(stream);
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    internal string Read(string? root, string? expected)
    {
        using var lease = Open(root, AppContext.BaseDirectory);
        if (expected is not null && expected != lease.Digest) throw new InvalidDataException("changed-document");
        using var reader = new StreamReader(new MemoryStream(lease.Bytes, writable: false), Encoding.UTF8,
            detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}

internal sealed class DocumentFixtureCase : IRegressionFixtureCase
{
    internal const string Release = "repository.contract/release-build-uses-single-release-switch";
    internal const string Translations = "repository.presentation/translated-readmes-match-current-source-and-control-names";

    private readonly IReadOnlyList<DocumentFixture> _inputs;
    private readonly Action<IReadOnlyDictionary<string, string>> _run;
    private IReadOnlyDictionary<string, string>? _expected;

    private DocumentFixtureCase(IReadOnlyList<DocumentFixture> inputs, Action<IReadOnlyDictionary<string, string>> run)
    {
        _inputs = inputs;
        _run = run;
    }

    internal static RegressionCase ReleaseCase() => new(Release, "core",
        new DocumentFixtureCase(DocumentFixture.Overviews, RepositoryContractSuite.ReleaseBuildUsesSingleReleaseSwitch).ExecuteAsync);

    internal static RegressionCase TranslationCase() => new(Translations, "core",
        new DocumentFixtureCase(DocumentFixture.All, PresentationContractSuite.TranslatedReadmesMatchCurrentSourceAndControlNames).ExecuteAsync);

    IReadOnlyList<RegressionFixture> IRegressionFixtureCase.Inputs => _inputs;

    void IRegressionFixtureCase.Bind(IReadOnlyDictionary<string, string> digests)
    {
        if (_expected is not null) throw new InvalidDataException("invalid-fixture-proof");
        _expected = digests;
    }

    private Task ExecuteAsync()
    {
        var root = RegressionSource.FindSourceRoot();
        var texts = _inputs.ToDictionary(input => input.SourcePath,
            input => input.Read(root, _expected?[input.Key]), StringComparer.Ordinal);
        _run(texts);
        return Task.CompletedTask;
    }

    // The same ID with a different delegate cannot justify a smaller run.
    internal static bool Matches(IReadOnlyList<RegressionCase> registry)
    {
        var remaining = new HashSet<string>([Release, Translations], StringComparer.Ordinal);
        foreach (var item in registry)
        {
            if (item.Run.GetInvocationList().Length != 1) return false;
            if (item.Run.Target is not DocumentFixtureCase owner)
            {
                if (item.Id is Release or Translations) return false;
                continue;
            }
            if (item.Partition != "core" || !remaining.Remove(item.Id) || item.Run != (Func<Task>)owner.ExecuteAsync ||
                owner._inputs != (item.Id == Release ? DocumentFixture.Overviews : DocumentFixture.All)) return false;
        }
        return remaining.Count == 0;
    }

    internal static IEnumerable<ReaderBinding> Declarations(IEnumerable<RegressionCase> cases)
    {
        foreach (var item in cases)
            if (item.Run.Target is DocumentFixtureCase owner)
                foreach (var input in owner._inputs)
                    yield return new("path", input.SourcePath, RegressionInputObservation.DocumentRead, item.Id);
    }
}
