using NoiseTrace.Core.Localization;

namespace NoiseTrace.Charts;

/// <summary>
/// The few words charts draw themselves ("Paused", "Peak hold", "No data" ...). Keys live in
/// <c>Strings/charts.*.json</c> with the prefix <c>charts.</c>.
/// <para>
/// Stand-alone, the charts use their own English/Chinese tables in English. An application calls
/// <see cref="Use"/> once with its <see cref="ILocalizer"/> (after registering this assembly's tables, see
/// <see cref="Register"/>); charts then follow the application's language and repaint when it changes.
/// </para>
/// </summary>
public static class ChartStrings
{
    private static readonly Lock Gate = new();
    private static ILocalizer _localizer = CreateDefault();
    private static int _version;

    /// <summary>Raised (on the thread that changed the language) after the language or the localizer changed.</summary>
    public static event Action? Changed;

    /// <summary>The localizer charts currently resolve their text with.</summary>
    public static ILocalizer Localizer
    {
        get
        {
            lock (Gate) return _localizer;
        }
    }

    /// <summary>Incremented on every language change; scenes compare it to refresh cached strings.</summary>
    internal static int Version => Volatile.Read(ref _version);

    /// <summary>Adds the charts' string tables to an application localizer.</summary>
    public static JsonLocalizer Register(JsonLocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer.RegisterAssembly(typeof(ChartStrings).Assembly);
    }

    /// <summary>Makes charts resolve their text through <paramref name="localizer"/> and follow its language changes.</summary>
    public static void Use(ILocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        lock (Gate)
        {
            if (ReferenceEquals(_localizer, localizer)) return;
            _localizer.LanguageChanged -= OnLanguageChanged;
            _localizer = localizer;
            _localizer.LanguageChanged += OnLanguageChanged;
        }

        OnLanguageChanged();
    }

    /// <summary>Text for a key in the current language.</summary>
    public static string Get(string key) => Localizer.Get(key);

    /// <summary>Formatted text for a key in the current language.</summary>
    public static string Format(string key, params object?[] args) => Localizer.Format(key, args);

    private static JsonLocalizer CreateDefault()
    {
        var localizer = new JsonLocalizer().RegisterAssembly(typeof(ChartStrings).Assembly);
        localizer.LanguageChanged += OnLanguageChanged;
        return localizer;
    }

    private static void OnLanguageChanged()
    {
        Interlocked.Increment(ref _version);
        Changed?.Invoke();
    }
}

/// <summary>Keys of the charts' own strings.</summary>
internal static class ChartStringKeys
{
    public const string Paused = "charts.paused";
    public const string NoData = "charts.noData";
    public const string Live = "charts.trace.live";
    public const string PeakHold = "charts.trace.peakHold";
    public const string Average = "charts.trace.average";
    public const string Reference = "charts.trace.reference";
    public const string Clipping = "charts.clipping";
    public const string Rms = "charts.level.rms";
    public const string Peak = "charts.level.peak";
    public const string Difference = "charts.bars.difference";
    public const string Trend = "charts.scatter.trend";
    public const string Points = "charts.scatter.points";
    public const string HeatMapEstimate = "charts.heatmap.estimate";
    public const string HeatMapEstimated = "charts.heatmap.estimated";
    public const string HeatMapNoField = "charts.heatmap.noField";
    public const string Selection = "charts.selection";
    public const string More = "charts.legend.more";
    public const string NotMeasured = "charts.notMeasured";
    public const string Band = "charts.band";
}
