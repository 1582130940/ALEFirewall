using System.Collections.Generic;
using System.Runtime.Serialization;

namespace ALEFirewall.Core.Broker
{
    /// <summary>One path to block, with the display name chosen by the user.</summary>
    [DataContract]
    public sealed class TargetDto
    {
        [DataMember(Name = "path", Order = 0)]
        public string Path { get; set; } = string.Empty;

        [DataMember(Name = "ruleName", Order = 1, EmitDefaultValue = false)]
        public string? RuleName { get; set; }
    }

    /// <summary>Request from the window to the elevated worker.</summary>
    [DataContract]
    public sealed class BrokerRequest
    {
        [DataMember(Name = "command", Order = 0)]
        public string Command { get; set; } = string.Empty;

        [DataMember(Name = "targets", Order = 1, EmitDefaultValue = false)]
        public TargetDto[] Targets { get; set; } = new TargetDto[0];

        [DataMember(Name = "enabled", Order = 2, EmitDefaultValue = false)]
        public bool Enabled { get; set; }

        /// <summary>Skip targets that already have a rule from another program.</summary>
        [DataMember(Name = "skipForeignExisting", Order = 3, EmitDefaultValue = false)]
        public bool SkipForeignExisting { get; set; }
    }

    /// <summary>Flat snapshot of one blocked application.</summary>
    [DataContract]
    public sealed class AppSnapshot
    {
        [DataMember(Name = "path", Order = 0)]
        public string Path { get; set; } = string.Empty;

        [DataMember(Name = "fileName", Order = 1)]
        public string FileName { get; set; } = string.Empty;

        [DataMember(Name = "ruleName", Order = 2, EmitDefaultValue = false)]
        public string? RuleName { get; set; }

        [DataMember(Name = "fileExists", Order = 3)]
        public bool FileExists { get; set; }

        [DataMember(Name = "coveredLayers", Order = 4)]
        public int CoveredLayers { get; set; }

        [DataMember(Name = "totalLayers", Order = 5)]
        public int TotalLayers { get; set; }

        [DataMember(Name = "allBlock", Order = 6)]
        public bool AllBlock { get; set; }

        [DataMember(Name = "allPersistent", Order = 7)]
        public bool AllPersistent { get; set; }

        [DataMember(Name = "source", Order = 8, EmitDefaultValue = false)]
        public string Source { get; set; } = string.Empty;

        [DataMember(Name = "canRename", Order = 9, EmitDefaultValue = false)]
        public bool CanRename { get; set; }

        [DataMember(Name = "canRemove", Order = 10, EmitDefaultValue = false)]
        public bool CanRemove { get; set; }

        [DataMember(Name = "system", Order = 11, EmitDefaultValue = false)]
        public bool System { get; set; }

        [DataMember(Name = "filters", Order = 12)]
        public int Filters { get; set; }

        [DataMember(Name = "persistentFilters", Order = 13)]
        public int PersistentFilters { get; set; }
    }

    [DataContract]
    public sealed class CheckSnapshot
    {
        [DataMember(Name = "name", Order = 0)]
        public string Name { get; set; } = string.Empty;

        [DataMember(Name = "passed", Order = 1)]
        public bool Passed { get; set; }

        [DataMember(Name = "detail", Order = 2)]
        public string Detail { get; set; } = string.Empty;
    }

    /// <summary>Response to one request; always carries the current rule list.</summary>
    [DataContract]
    public sealed class BrokerResponse
    {
        [DataMember(Name = "ok", Order = 0)]
        public bool Ok { get; set; }

        [DataMember(Name = "error", Order = 1, EmitDefaultValue = false)]
        public string? Error { get; set; }

        [DataMember(Name = "notices", Order = 2)]
        public string[] Notices { get; set; } = new string[0];

        [DataMember(Name = "apps", Order = 3)]
        public AppSnapshot[] Apps { get; set; } = new AppSnapshot[0];

        [DataMember(Name = "checks", Order = 4)]
        public CheckSnapshot[] Checks { get; set; } = new CheckSnapshot[0];

        /// <summary>Number of targets skipped because another program already blocks them.</summary>
        [DataMember(Name = "skipped", Order = 5, EmitDefaultValue = false)]
        public int Skipped { get; set; }
    }

    public static class BrokerCommands
    {
        public const string Hello = "hello";
        public const string Add = "add";
        public const string Remove = "remove";
        public const string Rename = "rename";
        public const string Purge = "purge";
        public const string SelfTest = "selftest";
        public const string SetFirewall = "setFirewall";
        public const string Shutdown = "shutdown";
    }
}
