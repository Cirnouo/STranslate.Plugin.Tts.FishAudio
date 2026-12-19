using FishAudioBuild;
using static TestAssertions;

internal static class PushCheckSuite
{
    private static readonly string Head = new('a', 40);
    private static readonly string Main = new('b', 40);
    private static readonly string Tree = new('c', 40);
    private static readonly string Base = new('d', 40);
    private static readonly string Remote = new('e', 40);
    private static readonly string NewBranch = new('0', 40);
    private static readonly string Attempt = new('1', 32);
    private const string Branch = "refs/heads/feat/topic";

    internal static async Task VerifyAsync()
    {
        foreach (var previous in new[] { NewBranch, Remote, Base })
        {
            using var fixture = new ManagedBuildSuite.Fixture();
            var processes = new Checkout(fixture);
            var check = new PushCheck(fixture.Repo, processes);
            string[] args = [Head, Main, previous, Attempt];
            AssertEqual(0, await check.RunAsync(args, default), "Successful release check");
            AssertEqual($"fish-push-v1 {Attempt} {Branch} {Head} {Tree} {Main} {Base} {previous}\n",
                File.ReadAllText(fixture.Repo.At($".scratch/push/{Attempt}/verified")), "Bind one complete update");
            var command = fixture.Calls.Single(call => call[0] == "run");
            var scope = RegressionPush.Parse(command[(Array.IndexOf(command, "--") + 1)..])!;
            AssertEqual(true, scope.Head == Head && scope.Baseline == Base && scope.Tree == Tree &&
                scope.PreviousTip == (previous == Remote ? Remote : null), "No arbitrary filters or redundant comparisons");
            try { await check.RunAsync(args, default); }
            catch (InvalidOperationException) { continue; }
            throw new InvalidOperationException("Attempt reused.");
        }

        foreach (var fault in new[] { "filter", "abbreviated", "dirty", "hidden", "main", "drift", "shallow", "ambiguous",
            "unknown", "rewind", "wrong-package", "test-failure", "no-report" })
        {
            using var fixture = new ManagedBuildSuite.Fixture();
            if (fault == "wrong-package") fixture.Fault = "wrong-dll";
            if (fault == "test-failure") fixture.TestExit = 17;
            var check = new PushCheck(fixture.Repo, new Checkout(fixture, fault));
            string[] args = [fault == "abbreviated" ? Head[..7] : Head, Main, Remote, Attempt];
            if (fault == "filter") args = [.. args, "--case", "one"];
            try
            {
                var result = await check.RunAsync(args, default);
                AssertEqual(true, fault == "test-failure" && result == 17, "Keep the runner failure");
            }
            catch (ArgumentException) when (fault is "filter" or "abbreviated") { }
            catch (InvalidDataException) when (fault is not ("filter" or "abbreviated" or "test-failure")) { }
            AssertEqual(false, File.Exists(fixture.Repo.At($".scratch/push/{Attempt}/verified")), $"No receipt after {fault}");
            if (fault == "drift")
                AssertEqual(true, fixture.Calls.Any(call => call[0] == "run"), "Detect checkout drift after testing");
        }
    }

    private sealed class Checkout(ManagedBuildSuite.Fixture fixture, string fault = "") : IProcessRunner
    {
        public async Task<CommandResult> RunAsync(string executable, string[] args, bool capture = false)
        {
            if (executable != "git")
            {
                var run = await fixture.RunAsync(executable, args, capture);
                if (args[0] == "run" && fault != "no-report") File.WriteAllText(args[^1], "test report");
                return run;
            }
            AssertEqual(true, capture, "Read Git output");
            if (fault == "unknown" && args[0] == "merge-base") return new(1);
            var value = args switch
            {
                ["symbolic-ref", "--quiet", "HEAD"] => fault == "main" ? "refs/heads/main" : Branch,
                ["rev-parse", "--is-shallow-repository"] => fault == "shallow" ? "true" : "false",
                ["rev-parse", "--verify", "HEAD"] => fault == "drift" && fixture.Calls.Count != 0 ? Remote : Head,
                ["rev-parse", "--verify", "HEAD^{tree}"] => Tree,
                ["rev-parse", "--verify", var commit] when commit == Main + "^{commit}" => Main,
                ["replace", "-l"] => "",
                ["status", ..] => fault == "dirty" ? "M  changed\0" : "",
                ["ls-files", "-v", "-z"] => fault == "hidden" ? "h file\0" : "H file\0",
                ["merge-base", "--all", var head, var other] when head == Head && other == Main =>
                    fault == "ambiguous" ? Base + "\n" + Remote : Base,
                ["merge-base", "--all", var head, var other] when head == Head && (other == Remote || other == Base) =>
                    fault == "rewind" ? Base : other,
                _ => throw new InvalidOperationException("Unexpected Git query.")
            };
            return new(0, value);
        }
    }
}
