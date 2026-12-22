using System.Diagnostics;
using NoiseTrace.Audio;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Dsp.Synthesis;

namespace NoiseTrace.Verification.Tests.Sound;

/// <summary>A clock that runs faster than the real one, so that a minute of sound takes a few seconds.</summary>
internal sealed class FastClock(double speed) : IClock
{
    private readonly Stopwatch _time = Stopwatch.StartNew();
    public double Now => 500 + _time.Elapsed.TotalSeconds * speed;
    /// <summary>Time stands still while the test calculates something that takes no time in reality.</summary>
    public T Frozen<T>(Func<T> work)
    {
        _time.Stop();
        try { return work(); }
        finally { _time.Start(); }
    }
    public DateTimeOffset UtcNow => new DateTimeOffset(2026, 12, 21, 14, 37, 12, TimeSpan.Zero).AddSeconds(Now - 500);
}

internal enum Processing { None, AutomaticGain, NoiseSuppression }

/// <summary>What the simulated loudspeaker, room and microphone do to a sound. All values are known, so the measurements can be checked against them.</summary>
internal sealed record RoomSettings
{
    public int SpeakerRate { get; init; } = 48000;
    /// <summary>What the microphone says it delivers.</summary>
    public int MicrophoneRate { get; init; } = 48000;
    /// <summary>How many samples it really takes per second.</summary>
    public double RealRate { get; init; } = double.NaN;
    /// <summary>From the start of playing to the first direct sound in the recording.</summary>
    public double DelaySeconds { get; init; } = 0.030;
    /// <summary>Loudspeaker to microphone. Headphones: nothing arrives.</summary>
    public double PathGainDb { get; init; } = -12;
    public bool Headphones { get; init; }
    public bool Muted { get; init; }
    public double RoomNoiseDb { get; init; } = -72;
    /// <summary>Time in which the echoes of the room fall by 60 dB; 0 for none.</summary>
    public double Reverberation { get; init; } = 0.35;
    /// <summary>Highest frequency the chain lets through.</summary>
    public double LowPassHz { get; init; } = double.NaN;
    public double HighPassHz { get; init; } = double.NaN;
    /// <summary>Input gain of the microphone after which everything beyond full scale is cut off.</summary>
    public double InputGainDb { get; init; }
    public Processing Processing { get; init; }
}

/// <summary>Loudspeakers, a room and a microphone that exist only here. What is played is heard after a known way through the room.</summary>
internal sealed class SimulatedRoom(RoomSettings settings, FastClock clock) : IAudioDeviceService, ISpeakerOutput
{
    private readonly Lock _gate = new();
    private readonly List<(double Start, float[] Sound)> _arriving = [];
    private readonly NoiseRandom _random = new(77);

    public RoomSettings Settings { get; } = settings;
    public List<double> PlayedPeaksDb { get; } = [];
    public List<ManualAudioSource> Sources { get; } = [];
    public int OpenMicrophones;
    /// <summary>Playing right now; after a cancelled run this has to be false.</summary>
    public bool IsPlaying { get; private set; }
    public double LastSoundEnded { get; private set; } = double.NaN;
    public AudioIssue Problem { get; set; }
    /// <summary>The microphone disappears after this many seconds of the shared clock.</summary>
    public double UnpluggedAt { get; set; } = double.PositiveInfinity;
    public Exception? SpeakerProblem { get; set; }
    public bool HasMicrophone { get; set; } = true;
    public Tristate MicrophoneAccessAllowed { get; set; } = Tristate.Yes;
    public bool MutedNow { get; set; } = settings.Muted;

    private AudioDeviceInfo Info => new() { Id = "room", Name = "Simulated Microphone X9000", IsDefault = true, Origin = DataOrigin.Simulated, Kind = AudioSourceKind.Simulator, MixFormat = new AudioFormat(Settings.MicrophoneRate, 1, 32, true) };
    public IReadOnlyList<AudioDeviceInfo> GetDevices() => HasMicrophone ? [Info] : [];
    public AudioDeviceInfo? GetDefaultDevice() => HasMicrophone ? Info : null;
    public event Action? DevicesChanged { add { } remove { } }
    public bool OpenPrivacySettings() => false;
    public bool OpenSoundSettings() => false;
    public void Dispose() { }

    public SpeakerInfo? GetDefault() => new()
    {
        Name = "Simulated Speakers Y7", IsHeadphones = Settings.Headphones ? Tristate.Yes : Tristate.No, Volume = 0.4f, Muted = MutedNow, SampleRate = Settings.SpeakerRate, Origin = DataOrigin.Simulated,
    };

    public async Task<double> PlayAsync(ReadOnlyMemory<float> samples, int sampleRate, CancellationToken cancellationToken = default)
    {
        if (SpeakerProblem is { } problem) throw problem;
        var peak = 0f;
        foreach (var x in samples.Span) peak = MathF.Max(peak, MathF.Abs(x));
        if (!(peak <= (float)Db.ToAmplitude(ISpeakerOutput.MaxLevelDb + 0.01))) throw new ArgumentException("too loud");
        PlayedPeaksDb.Add(Db.FromAmplitude(peak));
        var arriving = Settings.Headphones || MutedNow ? null : clock.Frozen(() => Propagate(samples.ToArray(), sampleRate));
        var start = clock.Now + 0.05;
        IsPlaying = true;
        try
        {
            if (arriving is not null) lock (_gate) _arriving.Add((start, arriving));
            while (clock.Now < start + samples.Length / (double)sampleRate)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    lock (_gate) _arriving.RemoveAll(a => ReferenceEquals(a.Sound, arriving));
                    break;
                }
                await Task.Delay(1, CancellationToken.None);
            }
        }
        finally
        {
            LastSoundEnded = clock.Now;
            IsPlaying = false;
        }
        return start;
    }

    /// <summary>The way through the room: delay, echoes, limited range. Index 0 of the result is the moment at which playing started.</summary>
    private float[] Propagate(float[] sound, int rate)
    {
        var target = double.IsNaN(Settings.RealRate) ? Settings.MicrophoneRate : Settings.RealRate;
        var highest = 0.47 * Math.Min(rate, target);
        if (double.IsFinite(Settings.LowPassHz)) highest = Math.Min(highest, Settings.LowPassHz);
        var limited = highest < 0.49 * rate ? Effects.BrickWallLowPass(sound, rate, highest) : sound;
        if (double.IsFinite(Settings.HighPassHz))
        {
            var below = Effects.BrickWallLowPass(limited, rate, Settings.HighPassHz);
            limited = [.. limited.Zip(below, (a, b) => a - b)];
        }

        // Direct sound, two distinct reflections and a tail of weak ones.
        var paths = new List<(double Delay, double Gain)> { (Settings.DelaySeconds, 1) };
        if (Settings.Reverberation > 0)
        {
            paths.Add((Settings.DelaySeconds + 0.0043, 0.5));
            paths.Add((Settings.DelaySeconds + 0.0091, -0.35));
            var echoes = new NoiseRandom(5);
            for (var t = 0.012; t < Settings.Reverberation; t += 0.002 * echoes.NextExponential())
                paths.Add((Settings.DelaySeconds + t, 0.12 * echoes.NextGaussian() * Math.Pow(10, -3 * t / Settings.Reverberation)));
        }
        var gain = Db.ToAmplitude(Settings.PathGainDb);
        // First on the grid of the microphone without echoes, then the echoes on that grid: a sinc for each of them would take minutes.
        const int side = 24;
        var ratio = rate / target;
        var length = (int)((limited.Length / (double)rate + Settings.DelaySeconds + Settings.Reverberation + 0.05) * target);
        var direct = new double[length];
        for (var i = 0; i < length; i++)
        {
            var position = i * ratio;
            var centre = (int)Math.Floor(position);
            double sum = 0;
            for (var k = centre - side + 1; k <= centre + side; k++)
            {
                if (k < 0 || k >= limited.Length) continue;
                var x = position - k;
                sum += limited[k] * (Math.Abs(x) < 1e-9 ? 1 : Math.Sin(Math.PI * x) / (Math.PI * x) * (0.5 + 0.5 * Math.Cos(Math.PI * x / side)));
            }
            direct[i] = sum;
        }
        var result = new float[length];
        foreach (var (delay, share) in paths)
        {
            var shift = (int)Math.Round(delay * target);
            var factor = (float)(share * gain);
            for (var i = shift; i < length; i++) result[i] += (float)(factor * direct[i - shift]);
        }
        return result;
    }

    public IAudioSource Open(string? deviceId, AudioCaptureOptions options)
    {
        var source = new ManualAudioSource(Info, Settings.MicrophoneRate, clock);
        Sources.Add(source);
        return new Microphone(this, source, clock);
    }

    /// <summary>Everything that arrives between two moments, with the noise of the room, before the microphone does anything to it.</summary>
    private void Listen(double time, double rate, float[] block)
    {
        var sigma = Db.ToAmplitude(Settings.RoomNoiseDb) / Math.Sqrt(2);
        lock (_gate)
        {
            for (var i = 0; i < block.Length; i++) block[i] = Settings.RoomNoiseDb < -200 ? 0 : (float)(sigma * _random.NextGaussian());
            foreach (var (start, sound) in _arriving)
            {
                var first = (int)Math.Round((time - start) * rate);
                for (var i = Math.Max(0, -first); i < block.Length && first + i < sound.Length; i++) block[i] += sound[first + i];
            }
            _arriving.RemoveAll(a => time > a.Start + a.Sound.Length / rate + 5);
        }
    }

    /// <summary>Delivers blocks of 10 ms when their time has come, with the processing some microphones apply.</summary>
    private sealed class Microphone(SimulatedRoom room, ManualAudioSource inner, IClock clock) : IAudioSource
    {
        private Thread? _thread;
        private volatile bool _stop;
        private double _slow = double.NaN, _gainDb = double.NaN;

        public AudioDeviceInfo Device => inner.Device;
        public int SampleRate => inner.SampleRate;
        public AudioSourceStatus Status => inner.Status;
        public event AudioBlockHandler? BlockAvailable { add => inner.BlockAvailable += value; remove => inner.BlockAvailable -= value; }
        public event Action<AudioSourceStatus>? StatusChanged { add => inner.StatusChanged += value; remove => inner.StatusChanged -= value; }

        public async Task StartAsync(CancellationToken cancellationToken = default)
        {
            await inner.StartAsync(cancellationToken);
            if (room.Problem != AudioIssue.None)
            {
                inner.FailStream(room.Problem);
                return;
            }
            Interlocked.Increment(ref room.OpenMicrophones);
            _thread = new Thread(Run) { IsBackground = true };
            _thread.Start();
        }

        public async Task StopAsync()
        {
            _stop = true;
            if (_thread is { } thread)
            {
                thread.Join();
                Interlocked.Decrement(ref room.OpenMicrophones);
                _thread = null;
            }
            await inner.StopAsync();
        }

        public async ValueTask DisposeAsync()
        {
            await StopAsync();
            await inner.DisposeAsync();
        }

        private void Run()
        {
            var real = double.IsNaN(room.Settings.RealRate) ? SampleRate : room.Settings.RealRate;
            var block = new float[SampleRate / 100];
            var time = clock.Now;
            while (!_stop)
            {
                if (clock.Now < time + block.Length / real)
                {
                    Thread.Sleep(1);
                    continue;
                }
                if (time > room.UnpluggedAt)
                {
                    inner.FailStream(AudioIssue.DeviceUnplugged);
                    return;
                }
                room.Listen(time, real, block);
                Process(block);
                inner.Write(block, time);
                time += block.Length / real;
            }
        }

        private void Process(float[] block)
        {
            var s = room.Settings;
            double power = 0;
            foreach (var x in block) power += (double)x * x / block.Length;
            var level = 10 * Math.Log10(2 * power + 1e-16);
            if (s.Processing == Processing.AutomaticGain)
            {
                // Everything is pulled towards -30 dBFS, quickly down and slowly up, by three quarters of the distance.
                var target = Math.Clamp(-0.75 * (level + 30), -40, 30);
                _gainDb = double.IsNaN(_gainDb) ? target : _gainDb + (target < _gainDb ? 0.10 : 0.02) * (target - _gainDb);
            }
            else if (s.Processing == Processing.NoiseSuppression)
            {
                // What stays the same counts as noise after about a second and is turned down by 25 dB.
                _slow = double.IsNaN(_slow) ? level : _slow + 0.012 * (level - _slow);
                var target = level > _slow + 4 ? 0 : -25;
                _gainDb = double.IsNaN(_gainDb) ? target : _gainDb + 0.1 * (target - _gainDb);
            }
            else _gainDb = 0;
            var gain = (float)Db.ToAmplitude(_gainDb + s.InputGainDb);
            for (var i = 0; i < block.Length; i++) block[i] = Math.Clamp(block[i] * gain, -1f, 1f);
        }
    }
}
