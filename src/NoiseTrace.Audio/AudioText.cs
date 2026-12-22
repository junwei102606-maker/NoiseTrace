using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.Audio;

/// <summary>
/// Localisation keys of the audio area (string tables <c>Strings/audio.*.json</c> embedded in this assembly).
/// Register them once with <c>localizer.RegisterAssembly(typeof(AudioText).Assembly)</c>.
/// </summary>
public static class AudioText
{
    /// <summary>Name to show for "follow the system default microphone" when no concrete device is known.</summary>
    public const string SystemDefaultDeviceKey = "audio.device.systemDefault";

    /// <summary>Format string "{0} (not connected)" for an endpoint with <see cref="AudioDeviceInfo.IsActive"/> = false.</summary>
    public const string NotConnectedDeviceKey = "audio.device.notConnected";

    /// <summary>Label for a stream captured in RAW mode.</summary>
    public const string RawModeKey = "audio.mode.raw";

    /// <summary>Label for a shared-mode stream that passes through Windows signal processing.</summary>
    public const string ProcessedModeKey = "audio.mode.processed";

    /// <summary>Label for an exclusive-mode stream.</summary>
    public const string ExclusiveModeKey = "audio.mode.exclusive";

    /// <summary>Form factor names reported in <see cref="AudioDeviceInfo.FormFactor"/> (not localised).</summary>
    public static IReadOnlyList<string> FormFactors { get; } =
    [
        "RemoteNetworkDevice", "Speakers", "LineLevel", "Headphones", "Microphone", "Headset", "Handset",
        "UnknownDigitalPassthrough", "Spdif", "DigitalAudioDisplayDevice", "Unknown",
    ];

    /// <summary>Key of the short label for a source state, e.g. "Capturing".</summary>
    public static string StateKey(AudioSourceState state) => "audio.state." + state;

    /// <summary>Key of the one-line title of an issue.</summary>
    public static string IssueKey(AudioIssue issue) => "audio.issue." + issue;

    /// <summary>Key of the sentence that tells the user what to do about an issue (empty text for None).</summary>
    public static string IssueHintKey(AudioIssue issue) => "audio.issue." + issue + ".hint";

    /// <summary>Key of the sentence that says why a file cannot be analysed and what can be done about it.</summary>
    public static string MediaProblemKey(MediaFileProblem problem) => "audio.file.problem." + problem;

    /// <summary>Key of the label for a source kind.</summary>
    public static string KindKey(AudioSourceKind kind) => "audio.kind." + kind;

    /// <summary>Key of the label for a yes/no/unknown fact.</summary>
    public static string TristateKey(Tristate value) => "audio.tristate." + value;

    /// <summary>
    /// Key of the label for an <see cref="AudioDeviceInfo.FormFactor"/> value. Values this assembly does not know
    /// (including null) map to the "Unknown" label.
    /// </summary>
    public static string FormFactorKey(string? formFactor)
    {
        foreach (var known in FormFactors)
            if (string.Equals(known, formFactor, StringComparison.OrdinalIgnoreCase)) return "audio.formFactor." + known;
        return "audio.formFactor.Unknown";
    }

    /// <summary>The device format as localisable text, e.g. "48000 Hz, 32-bit float, 2 ch".</summary>
    public static LocalizedText DescribeFormat(AudioFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        return new LocalizedText(format.IsFloat ? "audio.format.descriptionFloat" : "audio.format.description",
            format.SampleRate, format.BitsPerSample, format.Channels);
    }

    /// <summary>
    /// The name to show for a device: its own name as a literal, or the "system default microphone" text when the
    /// name is empty (a default-device source that has not resolved a concrete endpoint).
    /// </summary>
    public static LocalizedText DeviceDisplayName(AudioDeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (string.IsNullOrEmpty(device.Name)) return new LocalizedText(SystemDefaultDeviceKey);
        return device.IsActive ? LocalizedText.Literal(device.Name) : new LocalizedText(NotConnectedDeviceKey, device.Name);
    }
}
