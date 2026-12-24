namespace FishAudioBuild;

internal sealed record BuildOptions(string Configuration, bool Clean, bool Test, string[] Selection)
{
    internal static BuildOptions Parse(string command, string[] args)
    {
        if (command == "test:quick")
        {
            var targets = new List<string> { "--quick-auto" };
            for (var i = 0; i < args.Length; i++)
            {
                if (args[i] is not ("--case" or "--group"))
                    throw new ArgumentException("test:quick accepts only --case and --group.");
                targets.Add(args[i]);
                targets.Add(Value(args, ref i));
            }
            return new("Release", true, true, targets.ToArray());
        }
        var release = command != "build";
        var test = command is "test" or "check";
        var clean = command == "test";
        var selection = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (command == "check") selection.Add("--affected");
        for (var i = 0; i < args.Length; i++)
        {
            var key = args[i];
            if (key is not ("--case" or "--group" or "--partition") && !seen.Add(key))
                throw new ArgumentException("Duplicate build option.");
            switch (key)
            {
                case "--release": release = true; break;
                case "--test": test = true; break;
                case "--clean": clean = true; break;
                case "--affected" when command == "check": break;
                case "--smoke-first" when command == "check": selection.Add(key); break;
                case "--affected" or "--all": selection.Add(key); break;
                case "--parallel" when command == "test": selection.Add(key); break;
                case "--quick" or "--quick-failed" when command == "test":
                case "--group" or "--case" or "--results" or "--partition" or "--base" or "--rerun-failed":
                    selection.Add(key);
                    selection.Add(Value(args, ref i));
                    break;
                default: throw new ArgumentException("Unknown build option.");
            }
        }
        if (seen.Contains("--parallel") && (!seen.Contains("--all") || selection.Contains("--partition")))
            throw new ArgumentException("--parallel requires a full local test run.");
        if (seen.Contains("--quick-failed") && !seen.Contains("--quick"))
            throw new ArgumentException("--quick-failed requires --quick.");
        if (seen.Contains("--quick") && selection.Any(option => option is "--all" or "--affected" or "--rerun-failed" or "--partition"))
            throw new ArgumentException("Quick feedback requires a separate test invocation.");
        if (!test && selection.Count > 0) throw new ArgumentException("Selection requires --test.");
        if (seen.Contains("--base") && !selection.Contains("--affected")) throw new ArgumentException("--base requires --affected.");
        if (seen.Contains("--all") && selection.Any(key => key is "--group" or "--case" or "--affected" or "--rerun-failed"))
            throw new ArgumentException("Cannot combine --all with a selection.");
        return new(release ? "Release" : "Debug", clean, test, selection.ToArray());
    }

    internal static string Value(string[] args, ref int index)
    {
        if (++index >= args.Length || string.IsNullOrWhiteSpace(args[index]) || args[index].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException("Missing option value.");
        return args[index];
    }
}
