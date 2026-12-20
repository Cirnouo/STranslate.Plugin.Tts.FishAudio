using System.Collections.Immutable;

internal sealed record RegressionCase(string Id, string Partition, Func<Task> Run)
{
    // Requires expands selection. After only constrains owners already in the plan.
    internal ImmutableArray<string> Requires { get; init; } = [];
    internal ImmutableArray<string> After { get; init; } = [];
    internal bool Smoke { get; init; }
}
