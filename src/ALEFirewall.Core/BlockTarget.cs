using System;

namespace ALEFirewall.Core
{
    /// <summary>What to block: a path plus an optional display name.</summary>
    public sealed class BlockTarget
    {
        public BlockTarget(string path, string? ruleName)
        {
            Path = path;
            RuleName = ruleName;
        }

        public string Path { get; }
        public string? RuleName { get; }
    }
}
