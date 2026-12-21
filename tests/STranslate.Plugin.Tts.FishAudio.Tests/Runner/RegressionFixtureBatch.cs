internal sealed class RegressionFixtureBatch : IDisposable
{
    private readonly Dictionary<RegressionFixture, RegressionFixtureLease> _pins = [];

    internal RegressionCase[] Prepare(RegressionCase[] cases, RegressionReport report,
        Func<RegressionFixture, RegressionFixtureLease> open)
    {
        if (!cases.Any(item => RegressionFixture.InputsFor(item).Count != 0)) return cases;
        var rows = report.Cases.ToDictionary(row => row.Id, StringComparer.Ordinal);
        var failed = new Dictionary<RegressionFixture, RegressionFixtureBlock>();
        var pending = new List<RegressionCase>();
        foreach (var item in cases)
        {
            var row = rows[item.Id];
            var blockers = item.Requires.Where(id => rows[id].InputBlock is not null || rows[id].BlockedBy is not null).ToArray();
            if (blockers.Length != 0)
            {
                row.BlockedBy = blockers;
                continue;
            }
            foreach (var input in RegressionFixture.InputsFor(item))
            {
                if (_pins.ContainsKey(input)) continue;
                if (!failed.TryGetValue(input, out var failure))
                {
                    try { _pins.Add(input, open(input)); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
                    {
                        var reason = error switch
                        {
                            FileNotFoundException or DirectoryNotFoundException => "missing",
                            InvalidDataException => "mismatch",
                            _ => "unreadable"
                        };
                        failed[input] = failure = new(input.Key, reason);
                    }
                }
                if (failure is not null)
                {
                    row.InputBlock = failure;
                    break;
                }
            }
            if (row.InputBlock is null) pending.Add(item);
        }
        return pending.ToArray();
    }

    internal RegressionFixtureProof[]? Proofs(RegressionCase[] cases)
    {
        var proofs = Inputs(cases).Select(input => new RegressionFixtureProof(input.Key, _pins[input].Digest)).ToArray();
        return proofs.Length == 0 ? null : proofs;
    }

    internal static void Bind(RegressionCase[] selected, RegressionFixtureProof[]? proofs)
    {
        var inputs = Inputs(selected);
        if (inputs.Length == 0 && proofs is null) return;
        if (proofs is not { Length: > 0 } || inputs.Length != proofs.Length ||
            proofs.Any(proof => proof is null || !ProjectInputManifest.IsDigest(proof.Digest)) ||
            !inputs.Select(input => input.Key).SequenceEqual(proofs.Select(proof => proof.Key), StringComparer.Ordinal))
            throw new InvalidDataException("invalid-fixture-proof");
        var digests = proofs.ToDictionary(proof => proof.Key, proof => proof.Digest, StringComparer.Ordinal);
        foreach (var item in selected)
            if (item.Run.Target is IRegressionFixtureCase owner) owner.Bind(digests);
    }

    private static RegressionFixture[] Inputs(RegressionCase[] cases) =>
        cases.SelectMany(RegressionFixture.InputsFor).Distinct().ToArray();

    public void Dispose()
    {
        foreach (var lease in _pins.Values) lease.Dispose();
        _pins.Clear();
    }
}
