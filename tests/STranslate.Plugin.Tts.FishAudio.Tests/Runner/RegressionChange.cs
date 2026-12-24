using System.Text;

internal enum RegressionContent { Unknown, ManifestVersion, ModelNotice }

// A path alone cannot prove that both sides are ordinary files. Keep modes and status until analysis.
internal sealed record RegressionChange(string Path, char Status, string OldMode, string NewMode,
    RegressionContent Content = RegressionContent.Unknown)
{
    internal const int MaxContentBytes = 1024 * 1024;

    private bool AddedObject { get; init; }
    private bool RemovedObject { get; init; }
    internal bool IsRegularDeletion => Status == 'D' && OldMode == "100644" && NewMode == "000000" && RemovedObject;
    internal bool IsRegularAddition => Status == 'A' && OldMode == "000000" && NewMode == "100644" && AddedObject;
    internal bool IsRegularEdit => Status == 'M' && OldMode == "100644" && NewMode == OldMode;

    private string? VerifiedLocalPath { get; init; }
    internal bool HasLocalProof => Status == '?' && OldMode == "" && NewMode == "" && VerifiedLocalPath == Path;

    internal static RegressionChange[]? ParseLocal(byte[] raw, byte[] others, string? head, UntrackedCapture? capture)
    {
        if (capture is null) return others.Length == 0 ? Parse(raw, others) : null;
        if (!capture.Matches(head, others)) return null;
        var files = Parse(raw, others);
        if (files is null || files.Select(file => file.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() != files.Length)
            return null;
        for (var i = 0; i < files.Length; i++)
        {
            var file = files[i];
            if (file.Status == '?' && DocumentImpact.ForLocalName(file.Path) is not null)
                files[i] = file with { VerifiedLocalPath = file.Path };
        }
        return files;
    }

    internal static RegressionChange[]? Parse(byte[] raw, byte[] untracked)
    {
        var encoding = new UTF8Encoding(false, true);
        if ((raw.Length != 0 && raw[^1] != 0) || (untracked.Length != 0 && untracked[^1] != 0)) return null;
        try
        {
            var fields = encoding.GetString(raw).Split('\0');
            if (fields.Length % 2 != 1) return null;
            var changes = new List<RegressionChange>();
            var paths = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < fields.Length - 1; index += 2)
            {
                var header = fields[index].Split(' ');
                var path = fields[index + 1];
                if (header.Length != 5 || header[0].Length != 7 || !header[0].StartsWith(':') ||
                    header[1].Length != 6 || header[2].Length is not (40 or 64) || header[3].Length != header[2].Length ||
                    !header[2].All(Uri.IsHexDigit) || !header[3].All(Uri.IsHexDigit) ||
                    !IsMode(header[0][1..]) || !IsMode(header[1]) ||
                    (header[4] == "M" && header[2].All(c => c == '0')) ||
                    header[4] is not ("M" or "A" or "D" or "T") || !Accept(path)) return null;
                changes.Add(new(path, header[4][0], header[0][1..], header[1])
                {
                    // The working-tree side can have a zero object ID even for a tracked path.
                    AddedObject = header[4] == "A" && header[2].All(c => c == '0') && header[3].Any(c => c != '0'),
                    RemovedObject = header[4] == "D" && header[2].Any(c => c != '0') && header[3].All(c => c == '0')
                });
            }
            var others = encoding.GetString(untracked).Split('\0');
            for (var index = 0; index < others.Length - 1; index++)
            {
                if (!Accept(others[index])) return null;
                changes.Add(new(others[index], '?', "", ""));
            }
            return changes.ToArray();

            static bool IsMode(string mode) => mode is "000000" or "100644" or "100755" or "120000" or "160000";
            bool Accept(string path) => path.Length != 0 && !path.Contains('\\') && paths.Add(path);
        }
        catch (DecoderFallbackException) { return null; }
    }
}

internal sealed record RegressionChanges(string BaseCommit, RegressionChange[] Files)
{
    internal string? PushHead { get; init; }
    internal string? PreviousTip { get; init; }

    // Keep both sides of a regular edit even when they have the same path.
    // A proof relative to main says nothing about the previous remote tip.
    internal RegressionChanges WithPrevious(RegressionChanges update) =>
        this with
        {
            Files = Files.Length == 0 || update.Files.Length == 0 ? [] : [.. Files, .. update.Files],
            PreviousTip = update.BaseCommit
        };

    internal bool HasLocalProof => Files.Any(file => file.HasLocalProof);
    internal bool HasContentProof => Files.Any(file => file.Content != RegressionContent.Unknown);
}
