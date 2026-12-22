using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using NoiseTrace.App.Controls;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Settings;
using NoiseTrace.Probe;

namespace NoiseTrace.App.ViewModels;

/// <summary>A row in the list of paired phones.</summary>
public sealed record PairedPhone(string Id, string Name, string LastSeen);

/// <summary>Phone as a wireless microphone: switch it on, pair, watch the connection. Off until the user switches it on.</summary>
public sealed partial class ProbeViewModel : ObservableObject, IAsyncDisposable
{
    private readonly IProbeServer _server;
    private readonly MonitorService _monitor;
    private readonly ISettingsStore _settings;
    private readonly AppPaths _paths;
    private readonly ILogger _log;
    private readonly DispatcherTimer _timer;
    private PendingConfirmation? _pending;

    public ProbeViewModel(IProbeServer server, MonitorService monitor, ISettingsStore settings, AppPaths paths, ILogger<ProbeViewModel> log)
    {
        _server = server;
        _monitor = monitor;
        _settings = settings;
        _paths = paths;
        _log = log;
        server.StatusChanged += s => Dispatcher.UIThread.Post(() => OnStatus(s));
        server.PairingChanged += p => Dispatcher.UIThread.Post(() => { Pairing = p; RefreshTexts(); });
        server.ConfirmationRequested += p => Dispatcher.UIThread.Post(() => { _pending = p; RefreshTexts(); });
        server.PairedDevicesChanged += () => Dispatcher.UIThread.Post(RefreshPhones);
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => RefreshTexts());
        _timer.Stop();
        monitor.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(MonitorService.IsPhone) or nameof(MonitorService.IsListening)) ListenCommand.NotifyCanExecuteChanged(); };
        monitor.PhoneSource = () => IsOn ? server.CreateAudioSource() : null;
        Loc.Current.LanguageChanged += () => { RefreshPhones(); OnPropertyChanged(string.Empty); };
    }

    [ObservableProperty] public partial ProbeStatus Status { get; private set; } = new();
    [ObservableProperty] public partial PairingInfo? Pairing { get; private set; }
    [ObservableProperty] public partial bool IsStarting { get; private set; }
    private string? _errorKey;
    public string? Error => _errorKey is null ? null : Loc.T(_errorKey);
    public bool HasError => _errorKey is not null;

    public bool IsOff => Status.State is ProbeState.Off or ProbeState.Error;
    public bool IsOn => !IsOff;
    public bool IsPairing => Status.State == ProbeState.Listening;
    public bool IsConfirming => Status.State == ProbeState.AwaitingConfirmation && _pending is not null;
    public bool IsPhoneConnected => Status.State is ProbeState.Connected or ProbeState.Streaming or ProbeState.Reconnecting;
    public string StateText => Loc.T(ProbeText.StateKey(Status.State));
    public StatusKind StateKind => Status.State switch
    {
        ProbeState.Streaming => StatusKind.Accent,
        ProbeState.AwaitingConfirmation or ProbeState.Reconnecting => StatusKind.Attention,
        ProbeState.Error => StatusKind.Critical,
        ProbeState.Connected or ProbeState.Listening => StatusKind.Info,
        _ => StatusKind.Neutral,
    };

    public bool IsExpired => IsPairing && _server.PairingRemaining <= TimeSpan.Zero;
    public bool ShowQr => IsPairing && !IsExpired && Pairing is not null;
    public string ExpiresText => Loc.T("probe.pair.expiresIn", RecordingService.Format(_server.PairingRemaining.TotalSeconds));
    public string OriginText => Loc.T("probe.pair.step2", Status.Origin ?? "");
    public string FingerprintText => Status.CertificateSha256 ?? "";

    public string ConfirmQuestion => _pending is { } p ? Loc.T("probe.confirm.question", p.Code) : "";
    public string ConfirmDevice => _pending is not { } p ? ""
        : p.Client.IsNativeApp ? Loc.T("probe.confirm.deviceApp", p.Client.DeviceName.Length > 0 ? p.Client.DeviceName : p.Client.Platform, p.Client.RemoteAddress)
        : Loc.T("probe.confirm.device", Loc.T(ProbeText.BrowserKey(p.Client.Browser)), p.Client.Platform, p.Client.RemoteAddress);

    /// <summary>Phones with the NoiseTrace app that may connect without a new code.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPhones))] public partial IReadOnlyList<PairedPhone> Phones { get; private set; } = [];
    public bool HasPhones => Phones.Count > 0;
    public bool IsTestSignal => IsPhoneConnected && Status.Client?.CaptureSource == ProbeCaptureSource.TestSignal;

    public string? Latency => Number(Status.LatencyMs, "0");
    public string? RoundTrip => Number(Status.RoundTripMs, "0");
    public string? Drift => Number(Status.DriftPpm, "0.0");
    public string? Rate => Status.SampleRate > 0 ? (Status.SampleRate / 1000.0).ToString("0.0", CultureInfo.CurrentCulture) : null;
    public string Gaps => Status.Gaps.ToString(CultureInfo.CurrentCulture);
    public bool IsHidden => IsPhoneConnected && Status.PageHidden;
    public bool IsProcessed => IsPhoneConnected && Status.Client is { } c &&
        (c.EchoCancellation == Tristate.Yes || c.NoiseSuppression == Tristate.Yes || c.AutoGainControl == Tristate.Yes);

    /// <summary>The same connection wherever it is switched on: one certificate, so that a phone that was paired once is known.</summary>
    internal static ProbeServerOptions Options(AppPaths paths, AppSettings settings) => new()
    {
        CertificateDirectory = Path.Combine(paths.DataRoot, "Probe"), RecordingsDirectory = ReceivedFolder(paths), Port = settings.ProbePort,
    };

    [RelayCommand]
    private async Task SwitchOnAsync()
    {
        if (IsStarting) return;
        IsStarting = true;
        SetError(null);
        try
        {
            await Task.Run(() => _server.StartAsync(Options(_paths, _settings.Current)));
            _timer.Start();
        }
        catch (InvalidOperationException)
        {
            _timer.Start(); // somebody else was faster, and the connection is there
        }
        catch (ProbeServerException e)
        {
            _log.LogWarning(e, "Phone probe could not be started: {Reason}", e.Reason);
            SetError(ProbeText.ErrorKey(e.Reason));
        }
        finally
        {
            IsStarting = false;
        }
    }

    [RelayCommand]
    private async Task SwitchOffAsync()
    {
        _timer.Stop();
        if (_monitor.SourceKind == AudioSourceKind.PhoneProbe) await _monitor.StopAsync();
        await Task.Run(_server.StopAsync);
    }

    [RelayCommand] private void Renew() => _server.RegeneratePairing();
    [RelayCommand] private void Disconnect() => _server.Disconnect();
    [RelayCommand] private void Forget(PairedPhone phone) => _server.ForgetDevice(phone.Id);

    [RelayCommand]
    private void ConfirmPairing()
    {
        _pending?.Confirm();
        _pending = null;
        RefreshTexts();
    }

    [RelayCommand]
    private void RejectPairing()
    {
        _pending?.Reject();
        _pending = null;
        RefreshTexts();
    }

    /// <summary>Starting again would only interrupt the sound and end a recording.</summary>
    private bool CanListen() => !(_monitor.IsListening && _monitor.IsPhone);
    [RelayCommand(CanExecute = nameof(CanListen))] private Task Listen() => _monitor.StartPhoneAsync();

    public ValueTask DisposeAsync()
    {
        _timer.Stop();
        return _server.DisposeAsync();
    }

    private void OnStatus(ProbeStatus status)
    {
        var before = Status.State;
        Status = status;
        if (status.State == ProbeState.Error) SetError(ProbeText.ErrorKey(status.ErrorReason));
        if (status.State is not ProbeState.AwaitingConfirmation) _pending = null;
        _timer.IsEnabled = IsOn; // also when a check has switched it on
        // The user has just paired the phone and pressed "Start" on it: that is the wish to listen to it. A check listens itself.
        if (status.State == ProbeState.Streaming && before != ProbeState.Streaming && _monitor is { IsListening: false, IsLent: false }) _ = _monitor.StartPhoneAsync();
        RefreshTexts();
    }

    /// <summary>Where recordings from the phone app wait until they have been analysed.</summary>
    public static string ReceivedFolder(AppPaths paths) => Path.Combine(paths.DataRoot, "Probe", "Received");

    private void RefreshPhones() => Phones =
        [.. _server.PairedDevices.Select(d => new PairedPhone(d.Id, d.Name, Loc.T("probe.paired.lastSeen", d.LastSeen.LocalDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture))))];

    private void SetError(string? key)
    {
        _errorKey = key;
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(HasError));
    }

    private void RefreshTexts()
    {
        foreach (var name in new[]
                 {
                     nameof(IsOff), nameof(IsOn), nameof(IsPairing), nameof(IsConfirming), nameof(IsPhoneConnected), nameof(StateText), nameof(StateKind), nameof(IsExpired),
                     nameof(ShowQr), nameof(ExpiresText), nameof(OriginText), nameof(FingerprintText), nameof(ConfirmQuestion), nameof(ConfirmDevice), nameof(Latency),
                     nameof(RoundTrip), nameof(Drift), nameof(Rate), nameof(Gaps), nameof(IsHidden), nameof(IsProcessed), nameof(IsTestSignal),
                 })
            OnPropertyChanged(name);
    }

    private static string? Number(double value, string format) => double.IsFinite(value) ? value.ToString(format, CultureInfo.CurrentCulture) : null;
}
