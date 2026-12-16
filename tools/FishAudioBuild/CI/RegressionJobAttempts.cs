using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FishAudioBuild;

internal static class RegressionJobAttempts
{
    internal static async Task CaptureAsync(string path, CancellationToken cancellation)
    {
        var token = Environment.GetEnvironmentVariable("GITHUB_TOKEN");
        var repository = Environment.GetEnvironmentVariable("GITHUB_REPOSITORY") ?? "";
        if (string.IsNullOrWhiteSpace(token) ||
            !long.TryParse(Environment.GetEnvironmentVariable("GITHUB_RUN_ID"), NumberStyles.None, CultureInfo.InvariantCulture, out var runId) ||
            !int.TryParse(Environment.GetEnvironmentVariable("GITHUB_RUN_ATTEMPT"), NumberStyles.None, CultureInfo.InvariantCulture, out var attempt))
            throw new InvalidDataException("Missing job history context.");

        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri("https://api.github.com/"), Timeout = TimeSpan.FromSeconds(30)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("FishAudioBuild/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var snapshot = await FetchAsync(repository, runId, attempt, async endpoint =>
        {
            var bytes = await client.GetByteArrayAsync(endpoint, cancellation);
            return JsonSerializer.Deserialize<JsonElement>(bytes);
        });
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await output.WriteAsync(snapshot, cancellation);
        output.Flush(flushToDisk: true);
    }

    internal static async Task<byte[]> FetchAsync(string repository, long runId, int currentAttempt, Func<string, Task<JsonElement>> fetch)
    {
        if (!Regex.IsMatch(repository, @"\A[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+\z") ||
            repository.Split('/').Any(part => part is "." or "..") || runId <= 0 || currentAttempt <= 0)
            throw new InvalidDataException("Invalid job history context.");
        var endpoint = $"repos/{repository}/actions/runs/{runId}";
        var jobs = new List<JsonElement>();
        var ids = new HashSet<long>();
        int? totalCount = null;
        for (var page = 1; ; page++)
        {
            var data = await fetch($"{endpoint}/jobs?filter=all&per_page=100&page={page}");
            var count = data.GetProperty("total_count").GetInt32();
            var entries = data.GetProperty("jobs");
            totalCount ??= count;
            if (count < 0 || totalCount != count || entries.GetArrayLength() > 100)
                throw new InvalidDataException("Inconsistent job page.");
            foreach (var job in entries.EnumerateArray())
            {
                var id = job.GetProperty("id").GetInt64();
                if (id <= 0 || job.GetProperty("run_id").GetInt64() != runId || !ids.Add(id))
                    throw new InvalidDataException("Foreign or duplicate job.");
                jobs.Add(job);
            }
            if (jobs.Count == count) break;
            if (jobs.Count > count || entries.GetArrayLength() < 100)
                throw new InvalidDataException("Incomplete job pagination.");
        }

        var attempts = new List<object>();
        var previous = DateTimeOffset.MinValue;
        for (var number = 1; number <= currentAttempt; number++)
        {
            var record = await fetch($"{endpoint}/attempts/{number}");
            var start = record.GetProperty("run_started_at").GetString();
            if (record.GetProperty("id").GetInt64() != runId || record.GetProperty("run_attempt").GetInt32() != number ||
                start is null || !Regex.IsMatch(start, @"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?(?:Z|\+00:00)\z") ||
                !DateTimeOffset.TryParse(start, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var instant) ||
                instant.Offset != TimeSpan.Zero || instant <= previous)
                throw new InvalidDataException("Invalid attempt owner or start time.");
            attempts.Add(new { runAttempt = number, runStartedAt = start });
            previous = instant;
        }
        return JsonSerializer.SerializeToUtf8Bytes(new { repository, runId, filter = "all", totalCount, jobs, attempts });
    }
}
