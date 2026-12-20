using System.Reflection;
using System.Runtime.CompilerServices;
using FishAudioBuild;

// Method tokens belong to one module in one exported runner, never to another build.
internal sealed record MatrixStep(double Width, int? Check);
internal sealed record MatrixBinding(MatrixInputs Inputs, int Body, MatrixStep[] Steps);
internal sealed record CaseMethod(string Id, int? Entry, MatrixBinding? Matrix);
internal sealed record SourcePoint(int Line, int Column, int EndLine, int EndColumn);
internal sealed record MethodSource(string Path, string BlobId, string Checkout, string Sha256, SourcePoint[] Points);
internal sealed record MethodSite(int Token, string Type, string Name, bool Generated, string Status, MethodSource? Source);
internal sealed record MethodMap(Guid Module, string Symbols, string? PdbSha256, MethodSite[] Methods, CaseMethod[] Entries)
{
    internal static Task<MethodMap> CaptureAsync(RepositoryLayout repo, RegressionTree tree, Stream image, string symbols,
        IReadOnlyList<RegressionCase> registry)
    {
        var module = typeof(MethodMap).Module;
        var sites = new Dictionary<int, MethodSite>();
        int Add(MethodInfo method)
        {
            if (method.Module != module || method.DeclaringType is not { } owner) throw new InvalidDataException();
            var token = method.MetadataToken;
            if (!sites.ContainsKey(token))
                sites.Add(token, new(token, owner.FullName ?? owner.Name, method.Name,
                    method.IsDefined(typeof(CompilerGeneratedAttribute)) || owner.IsDefined(typeof(CompilerGeneratedAttribute)),
                    "unresolved", null));
            return token;
        }

        CaseMethod Describe(RegressionCase item)
        {
            var run = item.Run;
            if (run.GetInvocationList().Length != 1 || run.Method.Module != module)
                return new(item.Id, null, null);
            var entry = Add(run.Method);
            if (run.Target is not IMatrixRegistration matrix || run != (Func<Task>)matrix.RunAsync)
                return new(item.Id, entry, null);

            return new(item.Id, entry, new(matrix.Inputs, Add(matrix.Body),
                matrix.Steps.Select(step => new MatrixStep(step.Width,
                    step.Check is null ? null : Add(step.Check))).ToArray()));
        }

        var entries = registry.Select(Describe).ToArray();
        var map = new MethodMap(module.ModuleVersionId, "unavailable", null, sites.Values.OrderBy(x => x.Token).ToArray(), entries);
        return MethodSymbols.LocateAsync(map, repo, tree, image, symbols);
    }

    internal object Summary() => new
    {
        Module, Symbols, PdbSha256,
        MethodCount = Methods.Length,
        MappedMethods = Methods.Count(method => method.Source is not null),
        EntriesWithMethod = Entries.Count(row => row.Entry is not null),
        ParameterizedCases = Entries.Count(row => row.Matrix is not null),
        Scope = "declared-steps-not-execution"
    };

    internal void Validate(RegressionTree tree, RegisteredBinding[] cases)
    {
        if (Module == Guid.Empty || Entries.Length != cases.Length ||
            Symbols is not ("matched" or "missing" or "mismatched" or "unavailable") ||
            (Symbols == "matched" ? !ProjectInputManifest.IsDigest(PdbSha256!) : PdbSha256 is not null))
            throw new InvalidDataException();

        var unused = new HashSet<int>();
        foreach (var site in Methods)
        {
            if (site is null || site.Token is <= 0x06000000 or > 0x06ffffff || !unused.Add(site.Token) ||
                !Identifier(site.Type) || !Identifier(site.Name)) throw new InvalidDataException();
            if (site.Source is not { } source)
            {
                if (Symbols != "matched" ? site.Status != "unresolved" :
                    site.Status is not ("no-visible-points" or "multiple-documents" or "unverified-source"))
                    throw new InvalidDataException();
                continue;
            }
            if (Symbols != "matched" || site.Status != "mapped" || tree.BlobId(source.Path) != source.BlobId ||
                source.Checkout is not ("equal" or "crlf") ||
                !ProjectInputManifest.IsDigest(source.Sha256) || source.Points.Length == 0 ||
                source.Points.Any(point => point is null || point.Line <= 0 || point.Column <= 0 ||
                    point.EndLine < point.Line || point.EndColumn <= 0 ||
                    point.Line == point.EndLine && point.EndColumn < point.Column)) throw new InvalidDataException();
        }
        var tokens = new HashSet<int>(unused);
        void Reference(int value)
        {
            if (!tokens.Contains(value)) throw new InvalidDataException();
            unused.Remove(value);
        }

        foreach (var (item, row) in cases.Zip(Entries))
        {
            if (row is null || row.Id != item.Id) throw new InvalidDataException();
            if (row.Entry is int entry) Reference(entry);
            if (row.Matrix is not { } matrix) continue;
            if (row.Entry is null || !RegressionSelection.IsSafeId(matrix.Inputs.Locale) ||
                matrix.Inputs.Locale.Length > 32 || matrix.Inputs.Dpi <= 0 || matrix.Steps.Length == 0)
                throw new InvalidDataException();
            Reference(matrix.Body);
            foreach (var step in matrix.Steps)
            {
                if (step is null || step.Width <= 0) throw new InvalidDataException();
                if (step.Check is int check) Reference(check);
            }
        }
        if (unused.Count != 0) throw new InvalidDataException();

        static bool Identifier(string value) => value.Length is > 0 and <= 1024 && !value.Any(char.IsControl)
            && !value.Contains('/') && !value.Contains('\\') && !value.Contains(':');
    }
}
