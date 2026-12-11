namespace DeskBox.Services;

/// <summary>
/// Normalized identity tokens for display-set comparisons (spec 5.6): stable
/// ids when usable, geometry fallback tokens when degenerate, so removal
/// grace / startup settling compare display SETS instead of v3 signatures.
/// Tokens can REPEAT — two degenerate monitors with the same resolution map
/// to the same geo token — so the producers below keep duplicates and every
/// comparison must preserve counts (see <see cref="IsTrueSubset"/>), never
/// fold the tokens into a set.
/// </summary>
internal static class DisplayIdentityTokens
{
    public static string TokenFor(string? stableId, int width, int height)
    {
        if (!DisplayPlacementResolver.IsDegenerateIdentity(stableId))
        {
            return stableId!.Trim().ToUpperInvariant();
        }

        return $"geo:{width}x{height}";
    }

    public static string TokenFor(WidgetScreenInfo screen) =>
        TokenFor(screen.StableId, screen.Monitor.Width, screen.Monitor.Height);

    public static string TokenFor(Models.WidgetTopologyMonitorProfile monitor) =>
        TokenFor(monitor.StableId, monitor.MonitorWidth, monitor.MonitorHeight);

    /// <summary>
    /// Set-level tokens: a monitor whose PnP hardware id (EDID vendor +
    /// product, e.g. "TCL2702") is unique within the set is identified by
    /// that id alone. The instance segment of its interface path changes
    /// whenever Windows re-enumerates it (another port, a driver reinstall,
    /// an OS upgrade), which used to orphan the profile and make the same
    /// monitor look like a brand-new display. Same-model monitors in one
    /// set keep their full path so they stay distinguishable.
    /// </summary>
    public static IReadOnlyList<string> TokensFor(
        IReadOnlyList<(string StableId, int Width, int Height)> monitors)
    {
        string?[] hardwareIds = monitors.Select(monitor => HardwareIdOf(monitor.StableId)).ToArray();
        return monitors
            .Select((monitor, index) =>
                hardwareIds[index] is { } hardwareId &&
                hardwareIds.Count(other => string.Equals(other, hardwareId, StringComparison.OrdinalIgnoreCase)) == 1
                    ? HardwareToken(hardwareId)
                    : TokenFor(monitor.StableId, monitor.Width, monitor.Height))
            .ToList();
    }

    public static IReadOnlyList<string> TokensFor(IReadOnlyList<Models.WidgetTopologyMonitorProfile> monitors) =>
        TokensFor(monitors.Select(monitor => (monitor.StableId, monitor.MonitorWidth, monitor.MonitorHeight)).ToList());

    public static string HardwareToken(string hardwareId) => "hw:" + hardwareId.ToUpperInvariant();

    /// <summary>
    /// Hardware id of a monitor device interface path such as
    /// <c>\\?\DISPLAY#TCL2702#5&amp;3942a121&amp;0&amp;UID8451#{guid}</c>,
    /// or null for anything else (degenerate ids, legacy formats).
    /// </summary>
    public static string? HardwareIdOf(string? stableId)
    {
        if (DisplayPlacementResolver.IsDegenerateIdentity(stableId))
        {
            return null;
        }

        string[] parts = stableId!.Trim().Split('#');
        return parts.Length >= 4 &&
               parts[0].EndsWith("DISPLAY", StringComparison.OrdinalIgnoreCase) &&
               parts[1].Length > 0
            ? parts[1].ToUpperInvariant()
            : null;
    }

    public static IReadOnlyList<string> CurrentSet() =>
        TokensFor(WidgetScreenCatalog.Capture()
            .Select(screen => (screen.StableId, screen.Monitor.Width, screen.Monitor.Height))
            .ToList());

    /// <summary>
    /// The persisted display set of the active topology profile, duplicates
    /// preserved, or an empty list when no profile is active yet.
    /// </summary>
    public static IReadOnlyList<string> ActiveProfileSet(Models.AppSettings settings)
    {
        string? activeKey = settings.ActiveWidgetTopologyKey;
        if (string.IsNullOrWhiteSpace(activeKey) ||
            !settings.WidgetTopologyLayouts.TryGetValue(activeKey, out var profile) ||
            profile.Monitors is null)
        {
            return [];
        }

        return TokensFor(profile.Monitors);
    }

    /// <summary>
    /// True when <paramref name="subset"/> is missing at least one token from
    /// <paramref name="superset"/> and adds none (true subset = only removals).
    /// Counting semantics: each token's occurrences are compared one by one,
    /// so one geo unit out of an identical degenerate pair counts as a
    /// removal while the pair itself does not.
    /// </summary>
    public static bool IsTrueSubset(
        IReadOnlyCollection<string> subset,
        IReadOnlyCollection<string> superset)
    {
        if (subset.Count >= superset.Count)
        {
            return false;
        }

        Dictionary<string, int> supersetCounts = new(StringComparer.OrdinalIgnoreCase);
        foreach (string token in superset)
        {
            supersetCounts[token] = supersetCounts.GetValueOrDefault(token) + 1;
        }

        foreach (var group in subset.GroupBy(token => token, StringComparer.OrdinalIgnoreCase))
        {
            if (supersetCounts.GetValueOrDefault(group.Key) < group.Count())
            {
                return false;
            }
        }

        return true;
    }
}
