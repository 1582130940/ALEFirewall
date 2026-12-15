using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using ALEFirewall.Core.Wfp;

namespace ALEFirewall.Core;

/// <summary>
/// High-level facade over the WFP pieces ALEFirewall needs: a persistent sublayer
/// plus persistent BLOCK filters keyed on <c>FWPM_CONDITION_ALE_APP_ID</c>.
/// </summary>
/// <remarks>
/// Instances are cheap; open one per operation and dispose it. That keeps the
/// type thread-safe by construction for UI and CLI callers.
/// </remarks>
public sealed class WfpEngine : IDisposable
{
    private const uint BatchSize = 128;
    private const int MaxEnumerationItems = 100_000;

    private static readonly Lazy<Dictionary<string, string>> DosDeviceMap =
        new Lazy<Dictionary<string, string>>(BuildDosDeviceMap);

    private readonly Dictionary<Guid, string> _sublayerNames = new Dictionary<Guid, string>();
    private IntPtr _engine;
    private bool _sublayerReady;

    public WfpEngine()
    {
        if (IntPtr.Size != 8)
        {
            throw new PlatformNotSupportedException("ALEFirewall only supports 64-bit Windows.");
        }

        var status = NativeMethods.FwpmEngineOpen0(
            serverName: null,
            WfpConstants.RpcCAuthnWinnt,
            authIdentity: IntPtr.Zero,
            session: IntPtr.Zero,
            out _engine);

        if (status != WfpConstants.ErrorSuccess)
        {
            throw new WfpException("无法打开 WFP 引擎（需要管理员权限）", status);
        }
    }

    public void Dispose()
    {
        if (_engine == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.FwpmEngineClose0(_engine);
        _engine = IntPtr.Zero;
        _sublayerReady = false;
        _sublayerNames.Clear();
    }

    // ---------------------------------------------------------------- sublayer

    public bool SublayerExists()
    {
        var key = WfpConstants.SublayerKey;
        var status = NativeMethods.FwpmSubLayerGetByKey0(_engine, ref key, out var subLayer);

        switch (status)
        {
            case WfpConstants.ErrorSuccess:
                NativeMethods.FwpmFreeMemory0(ref subLayer);
                return true;
            case WfpConstants.ESublayerNotFound:
            case WfpConstants.ErrorNotFound:
                return false;
            default:
                throw new WfpException("查询子层失败", status);
        }
    }

    public void EnsureSublayer()
    {
        if (_sublayerReady || SublayerExists())
        {
            _sublayerReady = true;
            return;
        }

        using var name = NativeBuffer.StringUni(WfpConstants.SublayerName);
        using var description = NativeBuffer.StringUni(WfpConstants.SublayerDescription);

        var sublayer = new FwpmSublayer0
        {
            SubLayerKey = WfpConstants.SublayerKey,
            DisplayData = new FwpmDisplayData0 { Name = name.Pointer, Description = description.Pointer },
            Flags = WfpConstants.SublayerFlagPersistent,
            ProviderKey = IntPtr.Zero,
            ProviderData = default,
            Weight = WfpConstants.SublayerWeight,
        };

        var status = NativeMethods.FwpmSubLayerAdd0(_engine, ref sublayer, IntPtr.Zero);
        if (status is WfpConstants.ErrorSuccess or WfpConstants.EAlreadyExists)
        {
            _sublayerReady = true;
            return;
        }

        throw new WfpException("创建子层失败", status);
    }

    // ---------------------------------------------------------------- filters

    /// <summary>
    /// Installs persistent BLOCK filters for <paramref name="fullPath"/> on every layer.
    /// Existing filters for the same path/layer are replaced, so this is also how a
    /// rule gets renamed: the filters are re-created with the new display name.
    /// </summary>
    /// <param name="ruleName">Optional display name. Empty keeps the rule unnamed.</param>
    public AddBlockResult AddBlock(string fullPath, string? ruleName = null)
    {
        if (string.IsNullOrWhiteSpace(fullPath)) { throw new ArgumentException("路径不能为空", nameof(fullPath)); }

        EnsureSublayer();

        using var appId = AppIdBlob.FromFile(fullPath);

        var normalizedName = NormalizeRuleName(ruleName);
        var added = new List<NetworkLayer>(Layers.All.Count);
        var failures = new List<LayerFailure>();

        foreach (var layer in Layers.All)
        {
            var filterKey = FilterKeys.For(fullPath, layer.Key);

            // Replace an existing rule so a changed image path mapping or name is picked up.
            TryDeleteFilter(filterKey);

            try
            {
                try
                {
                    AddFilter(fullPath, normalizedName, layer, filterKey, appId);
                }
                catch (WfpException ex) when (ex.NativeError == WfpConstants.ESublayerNotFound)
                {
                    // The sublayer was removed by another process after it was cached.
                    _sublayerReady = false;
                    EnsureSublayer();
                    AddFilter(fullPath, normalizedName, layer, filterKey, appId);
                }

                added.Add(layer);
            }
            catch (Exception ex) when (ex is WfpException or Win32Exception)
            {
                failures.Add(new LayerFailure(layer, ex.Message));
            }
        }

        return new AddBlockResult(fullPath, added, failures);
    }

    /// <summary>
    /// Renames a rule by recreating its filters; returns false when it is not
    /// blocked or when the rule belongs to another program's sublayer.
    /// </summary>
    public bool RenameRule(string fullPath, string? ruleName)
    {
        var existing = GetFilters()
            .Where(f => string.Equals(f.Path, fullPath, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (existing.Count == 0 || !existing.Any(f => f.IsOwn))
        {
            return false;
        }

        var result = AddBlock(fullPath, ruleName);
        if (!result.Success)
        {
            return false;
        }

        // Drop older filters for this path from our sublayer (for example the
        // legacy AppBlock keys) now that the renamed ones are in place.
        var currentKeys = new HashSet<Guid>(Layers.All.Select(l => FilterKeys.For(fullPath, l.Key)));

        foreach (var filter in existing)
        {
            if (!filter.IsExternal && !currentKeys.Contains(filter.FilterKey))
            {
                TryDeleteFilter(filter.FilterKey);
            }
        }

        return true;
    }

    /// <summary>
    /// Display names are stored as <c>ALEFirewall|&lt;path&gt;</c>, optionally
    /// followed by <c>|&lt;rule name&gt;</c>. '|' cannot appear in a Windows path,
    /// so the format stays unambiguous.
    /// </summary>
    internal static string BuildDisplayName(string fullPath, string? ruleName) =>
        string.IsNullOrEmpty(ruleName)
            ? WfpConstants.FilterNamePrefix + fullPath
            : WfpConstants.FilterNamePrefix + fullPath + "|" + ruleName;

    /// <summary>
    /// Splits a display name written as <c>&lt;owner&gt;|&lt;path&gt;[|&lt;rule name&gt;]</c>.
    /// Known prefixes map to friendly source names; other owners are kept as-is
    /// when the second segment looks like an application path.
    /// </summary>
    internal static (string Source, string Path, string? RuleName)? ParseDisplayName(string displayName)
    {
        foreach (var prefix in WfpConstants.AllFilterNamePrefixes)
        {
            if (!displayName.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var source = prefix == WfpConstants.FilterNamePrefix
                ? FilterSources.AleFirewall
                : FilterSources.AppBlock;
            return ParsePathAndRule(source, displayName.Substring(prefix.Length));
        }

        var firstPipe = displayName.IndexOf('|');
        if (firstPipe > 0 && firstPipe <= 64)
        {
            var owner = displayName.Substring(0, firstPipe).Trim();
            var rest = displayName.Substring(firstPipe + 1);
            if (owner.Length > 0
                && owner.IndexOfAny(new[] { '\\', '/', ':' }) < 0
                && LooksLikePath(rest))
            {
                return ParsePathAndRule(owner, rest);
            }
        }

        return null;
    }

    private static (string Source, string Path, string? RuleName) ParsePathAndRule(string source, string rest)
    {
        var separator = rest.IndexOf("|", StringComparison.Ordinal);
        if (separator < 0)
        {
            return (source, rest, null);
        }

        var name = rest.Substring(separator + 1);
        return (source, rest.Substring(0, separator), string.IsNullOrWhiteSpace(name) ? null : name);
    }

    private static bool LooksLikePath(string value)
    {
        if (value.Length < 3)
        {
            return false;
        }

        if (char.IsLetter(value[0]) && value[1] == ':')
        {
            return true;
        }

        return value[0] == '\\' || value[0] == '/';
    }

    private string GetSublayerName(Guid key)
    {
        if (key == WfpConstants.SublayerKey)
        {
            return FilterSources.AleFirewall;
        }

        if (key == WfpConstants.SublayerKeyMpssvcWsh)
        {
            return FilterSources.WindowsServiceHardening;
        }

        if (key == WfpConstants.SublayerKeyMpssvcWf)
        {
            return FilterSources.WindowsFirewall;
        }

        if (_sublayerNames.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var name = FilterSources.Unknown;
        var lookupKey = key;
        var status = NativeMethods.FwpmSubLayerGetByKey0(_engine, ref lookupKey, out var pointer);
        if (status == WfpConstants.ErrorSuccess && pointer != IntPtr.Zero)
        {
            try
            {
                var sublayer = Marshal.PtrToStructure<FwpmSublayer0>(pointer);
                if (sublayer.DisplayData.Name != IntPtr.Zero)
                {
                    var text = Marshal.PtrToStringUni(sublayer.DisplayData.Name);
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        name = text.Trim();
                    }
                }
            }
            finally
            {
                NativeMethods.FwpmFreeMemory0(ref pointer);
            }
        }

        _sublayerNames[key] = name;
        return name;
    }

    private static string? NormalizeRuleName(string? ruleName)
    {
        if (string.IsNullOrWhiteSpace(ruleName))
        {
            return null;
        }

        // '|' delimits the encoded path from the name, so it cannot be part of one.
        var cleaned = ruleName!.Replace('|', ' ').Trim();
        return cleaned.Length == 0 ? null : cleaned;
    }

    /// <summary>Deletes the filters for one application. Returns how many were removed.</summary>
    public int RemoveBlock(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath)) { throw new ArgumentException("路径不能为空", nameof(fullPath)); }

        var removed = 0;
        foreach (var layer in Layers.All)
        {
            if (TryDeleteFilter(FilterKeys.For(fullPath, layer.Key)))
            {
                removed++;
            }

            // Legacy rules use a different derived key; clear those too.
            if (TryDeleteFilter(FilterKeys.LegacyFor(fullPath, layer.Key)))
            {
                removed++;
            }
        }

        // Also catch rules created with a different key derivation (or odd casing):
        // look the path up by its display name and delete whatever is left.
        // Windows-managed and transient rules are read-only and never removed.
        foreach (var filter in GetFilters())
        {
            if (!filter.IsSystem
                && string.Equals(filter.Path, fullPath, StringComparison.OrdinalIgnoreCase)
                && TryDeleteFilter(filter.FilterKey))
            {
                removed++;
            }
        }

        return removed;
    }

    public bool DeleteFilter(Guid filterKey)
    {
        var key = filterKey;
        var status = NativeMethods.FwpmFilterDeleteByKey0(_engine, ref key);

        switch (status)
        {
            case WfpConstants.ErrorSuccess:
                return true;
            case WfpConstants.EFilterNotFound:
            case WfpConstants.ENotFound:
            case WfpConstants.ErrorNotFound:
                return false;
            default:
                throw new WfpException("删除过滤器失败", status);
        }
    }

    /// <summary>
    /// Best-effort delete used on paths where a missing filter is expected.
    /// Genuine failures are rethrown: reporting them beats silently claiming success.
    /// </summary>
    private bool TryDeleteFilter(Guid filterKey)
    {
        try
        {
            return DeleteFilter(filterKey);
        }
        catch (WfpException ex) when (ex.NativeError is
            WfpConstants.EFilterNotFound or WfpConstants.ENotFound or WfpConstants.ErrorNotFound)
        {
            return false;
        }
    }

    private void AddFilter(
        string fullPath,
        string? ruleName,
        NetworkLayer layer,
        Guid filterKey,
        AppIdBlob appId)
    {
        using var name = NativeBuffer.StringUni(BuildDisplayName(fullPath, ruleName));
        using var description = NativeBuffer.StringUni(
            $"ALEFirewall persistent block rule | {layer.Name} | {fullPath}");

        var condition = new FwpmFilterCondition0
        {
            FieldKey = WfpConstants.ConditionAleAppId,
            MatchType = WfpConstants.FwpMatchEqual,
            ConditionValue = new FwpValue0
            {
                Type = WfpConstants.FwpByteBlob,
                Value = appId.Pointer,
            },
        };

        using var conditions = NativeBuffer.Struct(condition);

        var filter = new FwpmFilter0
        {
            FilterKey = filterKey,
            DisplayData = new FwpmDisplayData0 { Name = name.Pointer, Description = description.Pointer },
            Flags = WfpConstants.FilterFlagPersistent,
            ProviderKey = IntPtr.Zero,
            ProviderData = default,
            LayerKey = layer.Key,
            SubLayerKey = WfpConstants.SublayerKey,
            // FWP_EMPTY lets WFP pick a weight inside our top-weighted sublayer.
            Weight = new FwpValue0 { Type = WfpConstants.FwpEmpty, Value = IntPtr.Zero },
            NumFilterConditions = 1,
            FilterCondition = conditions.Pointer,
            Action = new FwpmAction0 { Type = WfpConstants.FwpActionBlock, FilterType = Guid.Empty },
            Context = default,
            Reserved = IntPtr.Zero,
            FilterId = 0,
            EffectiveWeight = default,
        };

        var status = NativeMethods.FwpmFilterAdd0(_engine, ref filter, IntPtr.Zero, out _);

        if (status is WfpConstants.ErrorSuccess or WfpConstants.EAlreadyExists)
        {
            return;
        }

        throw new WfpException($"添加过滤器失败（{layer.Name}）", status);
    }

    // ---------------------------------------------------------------- queries

    /// <summary>Enumerates every filter that belongs to the ALEFirewall sublayer.</summary>
    public IReadOnlyList<FilterRecord> GetFilters()
    {
        var results = new List<FilterRecord>();
        foreach (var layer in Layers.All)
        {
            results.AddRange(EnumerateLayer(layer));
        }

        return results;
    }

    public IReadOnlyList<BlockedApp> GetBlockedApps() => GetBlockedApps(GetFilters());

    /// <summary>
    /// Application paths that already have a blocking rule created by another
    /// program (including legacy AppBlock rules).
    /// </summary>
    public HashSet<string> GetOtherBlockedPaths()
    {
        return new HashSet<string>(
            GetFilters()
                .Where(f => !f.IsOwn && f.IsBlock)
                .Select(f => f.Path),
            StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Groups an already enumerated filter list into applications.</summary>
    public static IReadOnlyList<BlockedApp> GetBlockedApps(IReadOnlyList<FilterRecord> filters)
    {
        return filters
            .GroupBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
            .Select(g => BlockedApp.FromFilters(g.Key, g.ToList()))
            // Persistent rules first, then other removable rules, then
            // read-only system rules at the bottom.
            .OrderBy(a => a.IsSystem ? 2 : a.AllPersistent ? 0 : 1)
            .ThenBy(a => a.FileName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(a => a.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Removes every ALEFirewall filter and the sublayer itself.</summary>
    public PurgeResult Purge()
    {
        var deleted = 0;

        // Filters must go before the sublayer they reference. Enumerating also
        // catches orphans left behind by an interrupted run. Filters from other
        // sublayers are read-only from this tool's point of view and stay put.
        foreach (var filter in GetFilters())
        {
            if (filter.IsExternal)
            {
                continue;
            }

            if (DeleteFilter(filter.FilterKey))
            {
                deleted++;
            }
        }

        var key = WfpConstants.SublayerKey;
        var status = NativeMethods.FwpmSubLayerDeleteByKey0(_engine, ref key);
        var sublayerDeleted = status switch
        {
            WfpConstants.ErrorSuccess => true,
            WfpConstants.ESublayerNotFound or WfpConstants.ErrorNotFound => false,
            _ => throw new WfpException("删除子层失败", status),
        };

        _sublayerReady = false;
        return new PurgeResult(deleted, sublayerDeleted);
    }

    private List<FilterRecord> EnumerateLayer(NetworkLayer layer)
    {
        var results = new List<FilterRecord>();

        var template = new FwpmFilterEnumTemplate0
        {
            ProviderKey = IntPtr.Zero,
            LayerKey = layer.Key,
            EnumType = WfpConstants.FwpFilterEnumFullyContained,
            Flags = 0,
            ProviderContextTemplate = IntPtr.Zero,
            NumFilterConditions = 0,
            FilterCondition = IntPtr.Zero,
            ActionMask = uint.MaxValue,
            CalloutKey = IntPtr.Zero,
        };

        var status = NativeMethods.FwpmFilterCreateEnumHandle0(_engine, ref template, out var enumHandle);
        if (status != WfpConstants.ErrorSuccess)
        {
            throw new WfpException($"创建枚举句柄失败 ({layer.Name})", status);
        }

        try
        {
            var seen = 0;

            while (true)
            {
                status = NativeMethods.FwpmFilterEnum0(
                    _engine, enumHandle, BatchSize, out var entries, out var returned);

                if (status != WfpConstants.ErrorSuccess)
                {
                    throw new WfpException($"枚举过滤器失败 ({layer.Name})", status);
                }

                if (returned == 0)
                {
                    break;
                }

                try
                {
                    for (uint i = 0; i < returned; i++)
                    {
                        var item = Marshal.ReadIntPtr(
                            entries, (int)i * IntPtr.Size);

                        if (item == IntPtr.Zero)
                        {
                            continue;
                        }

                        var filter = Marshal.PtrToStructure<FwpmFilter0>(item);
                        var inOwnSublayer = filter.SubLayerKey == WfpConstants.SublayerKey;
                        var isBlock = (filter.Action.Type & 0x1001) == WfpConstants.FwpActionBlock;
                        var isPersistent = (filter.Flags & WfpConstants.FilterFlagPersistent) != 0;

                        // Other sublayers contain the operating system's own firewall
                        // rules. Application BLOCK filters are read from them even
                        // when not persistent: Windows service-hardening rules are
                        // dynamic and recreated at boot. Allow filters are not app blocks.
                        if (!inOwnSublayer && !isBlock)
                        {
                            continue;
                        }

                        var name = filter.DisplayData.Name == IntPtr.Zero
                            ? null
                            : Marshal.PtrToStringUni(filter.DisplayData.Name);

                        string path;
                        string? ruleName;
                        var source = string.Empty;
                        var isOwn = false;

                        if (name != null && ParseDisplayName(name) is { } parsed)
                        {
                            path = parsed.Path;
                            ruleName = parsed.RuleName;
                            source = parsed.Source;
                            isOwn = inOwnSublayer && source == FilterSources.AleFirewall;
                        }
                        else if (TryDecodeAppIdPath(filter) is { } decoded)
                        {
                            // A filter without an owner-prefixed display name: read the
                            // application path straight from its ALE_APP_ID condition.
                            path = decoded;
                            ruleName = string.IsNullOrWhiteSpace(name) ? null : name;
                        }
                        else
                        {
                            continue;
                        }

                        if (source.Length == 0)
                        {
                            source = GetSublayerName(filter.SubLayerKey);
                        }

                        var isSystem = !isOwn
                                       && (!isPersistent
                                           || filter.SubLayerKey == WfpConstants.SublayerKeyMpssvcWsh
                                           || filter.SubLayerKey == WfpConstants.SublayerKeyMpssvcWf);

                        results.Add(new FilterRecord(
                            path,
                            ruleName,
                            filter.FilterKey,
                            layer,
                            IsBlock: isBlock,
                            IsPersistent: isPersistent,
                            filter.FilterId,
                            Source: source,
                            IsExternal: !inOwnSublayer,
                            IsOwn: isOwn,
                            IsSystem: isSystem));
                    }
                }
                finally
                {
                    NativeMethods.FwpmFreeMemory0(ref entries);
                }

                seen += (int)returned;
                if (seen > MaxEnumerationItems)
                {
                    break;
                }
            }
        }
        finally
        {
            NativeMethods.FwpmFilterDestroyEnumHandle0(_engine, ref enumHandle);
        }

        return results;
    }

    /// <summary>
    /// Reads the application path out of a filter's <c>FWPM_CONDITION_ALE_APP_ID</c>
    /// condition. The value is a UTF-16 NT device path (for example
    /// <c>\device\harddiskvolume3\...</c>) terminated by a null character.
    /// </summary>
    private static string? TryDecodeAppIdPath(FwpmFilter0 filter)
    {
        if (filter.NumFilterConditions == 0 || filter.FilterCondition == IntPtr.Zero)
        {
            return null;
        }

        var size = Marshal.SizeOf<FwpmFilterCondition0>();

        for (var i = 0; i < filter.NumFilterConditions; i++)
        {
            var condition = Marshal.PtrToStructure<FwpmFilterCondition0>(
                IntPtr.Add(filter.FilterCondition, i * size));

            if (condition.FieldKey != WfpConstants.ConditionAleAppId
                || condition.MatchType != WfpConstants.FwpMatchEqual
                || condition.ConditionValue.Type != WfpConstants.FwpByteBlob
                || condition.ConditionValue.Value == IntPtr.Zero)
            {
                continue;
            }

            var blob = Marshal.PtrToStructure<FwpByteBlob>(condition.ConditionValue.Value);
            if (blob.Size < 2 || blob.Size > 65_536 || blob.Data == IntPtr.Zero)
            {
                continue;
            }

            var bytes = new byte[(int)blob.Size];
            Marshal.Copy(blob.Data, bytes, 0, bytes.Length);

            var length = 0;
            while (length + 1 < bytes.Length && (bytes[length] != 0 || bytes[length + 1] != 0))
            {
                length += 2;
            }

            if (length == 0)
            {
                continue;
            }

            return NormalizeDevicePath(Encoding.Unicode.GetString(bytes, 0, length));
        }

        return null;
    }

    private static string NormalizeDevicePath(string path)
    {
        if (path.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            path = path.Substring(4);
        }

        if (path.Length >= 2 && path[1] == ':')
        {
            return path;
        }

        foreach (var pair in DosDeviceMap.Value)
        {
            if (!path.StartsWith(pair.Key, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (path.Length > pair.Key.Length && path[pair.Key.Length] != '\\')
            {
                continue;
            }

            return pair.Value + path.Substring(pair.Key.Length);
        }

        return path;
    }

    private static Dictionary<string, string> BuildDosDeviceMap()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var buffer = new StringBuilder(1024);

        for (var letter = 'A'; letter <= 'Z'; letter++)
        {
            buffer.Clear();
            var drive = letter + ":";

            if (NativeMethods.QueryDosDeviceW(drive, buffer, (uint)buffer.Capacity) == 0)
            {
                continue;
            }

            var device = buffer.ToString();
            if (device.Length > 0 && !map.ContainsKey(device))
            {
                map[device] = drive;
            }
        }

        return map;
    }
}

public sealed record PurgeResult(int FiltersDeleted, bool SublayerDeleted);
