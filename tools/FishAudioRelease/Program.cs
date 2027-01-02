using FishAudioRelease;
using System.Text.Json.Nodes;

try
{
    if (args.SequenceEqual(new[] { "--self-test" }))
    {
        SelfTest.Run();
        await ReleaseChecksTests.Run();
        await PublisherTests.Run();
        await HttpTests.Run();
        await PreparationTests.Run();
        await CanonicalPackageTests.Run();
        WorkflowTests.Run(Directory.GetCurrentDirectory());
    }
    else if (args is ["--prepare-files", var targetVersion, var date, var baseline, var source, var destination])
    {
        await ReleasePreparation.Preview(targetVersion, date, baseline, source, destination);
    }
    else if (args is ["--prepare-pr"])
    {
        var input = PreparationInput.Read(Environment.GetEnvironmentVariable);
        using var io = new GitHubIO(input.Repository, Environment.GetEnvironmentVariable("GITHUB_TOKEN") ?? "",
            Directory.GetCurrentDirectory());
        Protocol.Require(io.Git("rev-parse", "--verify", "HEAD") == input.Sha, "Checkout differs from the reviewed main SHA.");
        var url = await new PreparationPullRequest(input, io).Open();
        Console.WriteLine("Release preparation PR " + url);
        var summary = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
        if (!string.IsNullOrEmpty(summary))
            await File.AppendAllTextAsync(summary, $"[Release preparation PR]({url}){Environment.NewLine}");
    }
    else if (args.SequenceEqual(new[] { "--canonicalize-package" }))
    {
        var path = Path.Combine(Directory.GetCurrentDirectory(), Publisher.AssetName);
        var manifest = await File.ReadAllTextAsync(Path.Combine(Directory.GetCurrentDirectory(), "STranslate.Plugin.Tts.FishAudio", "plugin.json"));
        var metadata = JsonNode.Parse(manifest);
        var version = Publisher.Text(metadata, "Version");
        Protocol.Version("v" + version);
        var normalized = CanonicalPackage.Normalize(await File.ReadAllBytesAsync(path));
        Publisher.PackageIdentity(manifest, normalized, version);
        var temporary = path + ".canonical.tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, normalized);
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }

        Console.WriteLine("Canonical package validated; payload names and bytes preserved.");
    }
    else if (args is ["--draft" or "--publish"])
    {
        static string Required(string key)
        {
            var value = Environment.GetEnvironmentVariable(key);
            return !string.IsNullOrWhiteSpace(value) ? value : throw new InvalidOperationException($"Missing {key}.");
        }
        var publish = args[0] == "--publish";
        var workflowEvent = JsonNode.Parse(await File.ReadAllTextAsync(Required("GITHUB_EVENT_PATH")));
        var input = Context.Read(Environment.GetEnvironmentVariable, workflowEvent, publish);
        var root = Directory.GetCurrentDirectory();
        var directory = Path.Combine(Required("RUNNER_TEMP"), "release-input");
        var files = Directory.GetFileSystemEntries(directory);
        Protocol.Require(files.Length == 1 && Path.GetFileName(files[0]) == Publisher.AssetName &&
            (File.GetAttributes(files[0]) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0,
            "The validation artifact must contain exactly one regular package.");
        var manifest = await File.ReadAllTextAsync(PreparationFiles.ManifestPath);
        var changelog = await File.ReadAllTextAsync(PreparationFiles.ChangelogPath);
        var package = await File.ReadAllBytesAsync(files[0]);
        using var io = new GitHubIO(input.Repository, Required("GITHUB_TOKEN"), root);
        var ticket = await new ReviewedRelease(input, io, package).Execute(manifest, changelog,
            publish ? Required("REVIEW_RECEIPT") : null, draft =>
            {
                // GitHub's draft html_url uses an untagged-* path, unlike the future stable URL.
                File.AppendAllText(Required("GITHUB_STEP_SUMMARY"), $"""
                    ### Review [{input.Tag}]({draft.Url})

                    * Preparation PR #{input.Pull} · main {input.Sha}
                    * Validation {input.Validation} / attempt {input.Attempt} · draft {draft.Id} · asset {draft.Asset}
                    * SHA-256 {draft.Digest}

                    Check notes, licenses, installation and upgrade of the attached package. Approve the release deployment to create the tag and publish, or reject to keep the draft private.
                    """ + "\n");
            });
        if (ticket is not null)
            await File.AppendAllTextAsync(Required("GITHUB_OUTPUT"), $"receipt={ticket}\n");
    }
    else
    {
        throw new InvalidOperationException("Use --self-test, --prepare-files, --prepare-pr, --canonicalize-package, --draft or --publish.");
    }
}
catch (Exception error) when (error is not OutOfMemoryException)
{
    Console.Error.WriteLine("Release operation failed: " + (error is InvalidOperationException ? error.Message : error.GetType().Name));
    Environment.ExitCode = 1;
}
