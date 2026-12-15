namespace ALEFirewall.Core;

/// <summary>
/// An application that currently has at least one ALEFirewall filter installed.
/// </summary>
public sealed class BlockedApp
{
    private BlockedApp(string path, string? ruleName, IReadOnlyList<FilterRecord> filters)
    {
        Path = path;
        RuleName = ruleName;
        Filters = filters;

        var sources = filters
            .Select(f => f.Source)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (sources.Count == 0)
        {
            sources.Add(FilterSources.Unknown);
        }

        Sources = sources;
        SourceText = string.Join("、", sources);
        CanRename = filters.Any(f => f.IsOwn);
        CanRemove = filters.Any(f => !f.IsSystem);
        IsSystem = filters.All(f => f.IsSystem);

        CoveredLayers = filters
            .Select(f => f.Layer)
            .GroupBy(l => l.Key)
            .Select(g => g.First())
            .OrderBy(l => Layers.All.ToList().IndexOf(l))
            .ToList();

        FileExists = SafeFileExists(path);
    }

    public string Path { get; }

    /// <summary>Custom rule name; empty when the rule was created without one.</summary>
    public string? RuleName { get; }

    public bool HasRuleName => !string.IsNullOrWhiteSpace(RuleName);

    public IReadOnlyList<FilterRecord> Filters { get; }

    public IReadOnlyList<NetworkLayer> CoveredLayers { get; }

    public string FileName => System.IO.Path.GetFileName(Path);

    /// <summary>False when the executable was moved or deleted; the rule is then stale.</summary>
    public bool FileExists { get; }

    public int CoveredLayerCount => CoveredLayers.Count;

    public bool FullyCovered => CoveredLayerCount == Layers.All.Count;

    public bool AllPersistent => Filters.All(f => f.IsPersistent);

    public bool AllBlock => Filters.All(f => f.IsBlock);

    /// <summary>True when every filter for this path lives in another program's sublayer.</summary>
    public bool IsExternal => Filters.All(f => f.IsExternal);

    /// <summary>Display names of the programs that created these filters.</summary>
    public IReadOnlyList<string> Sources { get; }

    /// <summary>Sources joined for single-line display.</summary>
    public string SourceText { get; }

    /// <summary>True only when this tool owns at least one filter for the path.</summary>
    public bool CanRename { get; }

    /// <summary>True when at least one filter for the path can be removed.</summary>
    public bool CanRemove { get; }

    /// <summary>True when every filter for the path is managed by Windows or another program as a transient rule.</summary>
    public bool IsSystem { get; }


    public static BlockedApp FromFilters(string path, IReadOnlyList<FilterRecord> filters) =>
        new(path, filters.Select(f => f.RuleName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)), filters);

    private static bool SafeFileExists(string path)
    {
        try
        {
            return File.Exists(path);
        }
        catch
        {
            return false;
        }
    }
}
