using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using FishAudioBuild;

internal static class MethodSymbols
{
    private static readonly Guid Sha256 = new("8829d00f-11b8-4213-878b-770e8597ac16");

    internal static async Task<MethodMap> LocateAsync(MethodMap original, RepositoryLayout repo, RegressionTree tree, Stream image, string symbols)
    {
        image.Position = 0;
        using var pe = new PEReader(image, PEStreamOptions.LeaveOpen);
        var metadata = pe.GetMetadataReader();
        if (metadata.GetGuid(metadata.GetModuleDefinition().Mvid) != original.Module)
            throw new InvalidDataException();

        // Never follow a path in a debug record. Only the sibling PDB of the
        // reviewed runner and tracked, project-owned source bytes are eligible.
        try
        {
            var path = repo.OwnedPath(symbols);
            if (!File.Exists(path)) return original with { Symbols = "missing" };
            using var file = File.OpenRead(path);
            if (file.Length is <= 0 or > 64 * 1024 * 1024) return original;
            var digest = Convert.ToHexStringLower(SHA256.HashData(file));
            file.Position = 0;
            using var provider = MetadataReaderProvider.FromPortablePdbStream(file);
            var pdb = provider.GetMetadataReader();
            var headers = pe.ReadDebugDirectory().Where(entry => entry.Type == DebugDirectoryEntryType.CodeView).ToArray();
            var id = new BlobContentId(pdb.DebugMetadataHeader!.Id);
            if (headers.Length != 1 || pe.ReadCodeViewDebugDirectoryData(headers[0]).Guid != id.Guid ||
                headers[0].Stamp != id.Stamp)
                return original with { Symbols = "mismatched" };

            var sources = new Dictionary<DocumentHandle, (string Path, string Blob, WorkFileIdentity File)?>();
            async Task<MethodSite> ResolveAsync(MethodSite site)
            {
                var method = MetadataTokens.MethodDefinitionHandle(site.Token & 0xffffff);
                var info = pdb.GetMethodDebugInformation(method);
                var points = info.GetSequencePoints().Where(point => !point.IsHidden).ToArray();
                if (points.Length == 0) return site with { Status = "no-visible-points" };
                var docs = points.Select(point => point.Document.IsNil ? info.Document : point.Document).Distinct().ToArray();
                if (docs.Length != 1) return site with { Status = "multiple-documents" };
                var handle = docs.Single();
                if (!sources.TryGetValue(handle, out var match))
                    sources[handle] = match = await VerifiedDocumentAsync(pdb, handle, repo, tree);
                if (match is not { } verified) return site with { Status = "unverified-source" };
                return site with
                {
                    Status = "mapped",
                    Source = new(verified.Path, verified.Blob, verified.File.Comparison, verified.File.Sha256,
                        points.Select(point =>
                            new SourcePoint(point.StartLine, point.StartColumn, point.EndLine, point.EndColumn)).ToArray())
                };
            }

            var located = new List<MethodSite>();
            foreach (var site in original.Methods) located.Add(await ResolveAsync(site));
            return original with { Symbols = "matched", PdbSha256 = digest, Methods = located.ToArray() };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException
            or BadImageFormatException or ArgumentException or InvalidDataException or OverflowException)
        {
            return original;
        }
    }

    private static async Task<(string Path, string Blob, WorkFileIdentity File)?> VerifiedDocumentAsync(MetadataReader pdb, DocumentHandle handle,
        RepositoryLayout repo, RegressionTree tree)
    {
        if (handle.IsNil) return null;
        var doc = pdb.GetDocument(handle);
        var name = pdb.GetString(doc.Name);
        if (!Path.IsPathFullyQualified(name) || pdb.GetGuid(doc.HashAlgorithm) != Sha256) return null;
        var relative = Path.GetRelativePath(repo.Root, name).Replace('\\', '/');
        if (!ProjectInputManifest.SafeName(relative) || tree.BlobId(relative) is not { } blob) return null;
        using var stream = File.OpenRead(repo.OwnedPath(relative));
        // The PDB covers physical bytes. Prove their relationship to the
        // actual blob separately, retaining both identities even for CRLF.
        var identity = await WorkFileIdentity.ReadAsync(stream, blob, allowCrLf: true, CancellationToken.None);
        if (identity.Comparison is not ("equal" or "crlf") ||
            identity.Sha256 != Convert.ToHexStringLower(pdb.GetBlobBytes(doc.Hash))) return null;
        return (relative, blob, identity);
    }
}
