using NoiseTrace.App.Localization;
using NoiseTrace.Audio;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Simulation;

namespace NoiseTrace.App.Services;

/// <summary>
/// Microphone and loudspeakers of the simulated PC. The validation centre works with them in Demo Mode, so that no real device is opened.
/// What the loudspeakers play arrives at the microphone a little later and quieter, as in a room.
/// </summary>
internal sealed class SimulatedAudioDevices(SimulatedPc pc) : IAudioDeviceService, ISpeakerOutput
{
    private const double LeadSeconds = 0.05, WaySeconds = 0.045, RoomGainDb = -6, FadeSeconds = 0.05;

    private readonly Lock _gate = new();
    private readonly List<Playing> _playing = [];

    private sealed class Playing(double start, int rate, float[] samples)
    {
        public double Start { get; } = start;
        public int Rate { get; } = rate;
        public float[] Samples { get; } = samples;
        /// <summary>From here on it fades away because it was stopped.</summary>
        public double End { get; set; } = double.PositiveInfinity;
    }

    private AudioDeviceInfo Device => field ??= pc.CreateAudioSource().Device with { IsDefault = true, SupportedSampleRates = [44100, 48000, 96000] };

    public IReadOnlyList<AudioDeviceInfo> GetDevices() => [Device];
    public AudioDeviceInfo? GetDefaultDevice() => Device;
    public event Action? DevicesChanged { add { } remove { } }
    public Tristate MicrophoneAccessAllowed => Tristate.Yes;
    public bool OpenPrivacySettings() => false;
    public bool OpenSoundSettings() => false;
    public void Dispose() { }
    public IAudioSource Open(string? deviceId, AudioCaptureOptions options) => new Microphone(this, pc.CreateAudioSource(options.SampleRate ?? 48000));

    public SpeakerInfo? GetDefault() => new()
    {
        Name = Loc.T("verifyview.demo.speaker"), IsHeadphones = Tristate.No, Volume = 0.4f, Muted = false, SampleRate = 48000, Origin = DataOrigin.Simulated,
    };

    public async Task<double> PlayAsync(ReadOnlyMemory<float> samples, int sampleRate, CancellationToken cancellationToken = default)
    {
        var power = 0.0;
        foreach (var sample in samples.Span) power += (double)sample * sample;
        if (Db.FromPower(power / Math.Max(1, samples.Length)) > ISpeakerOutput.MaxLevelDb + 0.1) throw new ArgumentException("The test sound is louder than allowed.", nameof(samples));
        var clock = MonotonicClock.Shared;
        var sound = new Playing(clock.Now + LeadSeconds, sampleRate, samples.ToArray());
        lock (_gate)
        {
            _playing.RemoveAll(p => clock.Now > p.Start + (double)p.Samples.Length / p.Rate + 1);
            _playing.Add(sound);
        }
        await Task.Delay(TimeSpan.FromSeconds(LeadSeconds + (double)samples.Length / sampleRate), cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (cancellationToken.IsCancellationRequested) sound.End = clock.Now;
        return sound.Start;
    }

    /// <summary>Adds what is being played to a block of the microphone.</summary>
    private void AddTo(Span<float> block, double time, int sampleRate)
    {
        Playing[] sounds;
        lock (_gate)
        {
            if (_playing.Count == 0) return;
            sounds = [.. _playing];
        }
        var gain = Db.ToAmplitude(RoomGainDb);
        foreach (var sound in sounds)
            for (var i = 0; i < block.Length; i++)
            {
                var at = time + (double)i / sampleRate - WaySeconds;
                var position = (at - sound.Start) * sound.Rate;
                if (position < 0 || position >= sound.Samples.Length - 1 || at >= sound.End + FadeSeconds) continue;
                var index = (int)position;
                var share = position - index;
                var fade = at <= sound.End ? 1 : 1 - (at - sound.End) / FadeSeconds;
                block[i] += (float)(gain * fade * (sound.Samples[index] * (1 - share) + sound.Samples[index + 1] * share));
            }
    }

    private sealed class Microphone : PushAudioSource
    {
        private readonly SimulatedAudioDevices _room;
        private readonly SimulatedAudioSource _pc;
        private float[] _block = [];

        public Microphone(SimulatedAudioDevices room, SimulatedAudioSource pc) : base(pc.Device, pc.SampleRate)
        {
            (_room, _pc) = (room, pc);
            pc.BlockAvailable += OnBlock;
        }

        protected override async Task OnStartAsync(CancellationToken cancellationToken)
        {
            await _pc.StartAsync(cancellationToken).ConfigureAwait(false);
            var status = _pc.Status;
            UpdateStatus(_ => status);
        }

        protected override Task OnStopAsync() => _pc.StopAsync();
        protected override ValueTask OnDisposeAsync() => _pc.DisposeAsync();

        private void OnBlock(in AudioBlock block)
        {
            if (_block.Length != block.Count) _block = new float[block.Count];
            block.Samples.Span.CopyTo(_block);
            _room.AddTo(_block, block.Timestamp, block.SampleRate);
            Emit(_block, block.Timestamp, block.Flags);
        }
    }
}