using System.Text.Json;
using NoiseTrace.App.Localization;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Verification;

namespace NoiseTrace.App.Tests;

/// <summary>
/// Plays the checks of the validation centre from a script, fast and always the same, so that the page can be tested in every state. It
/// measures nothing. What it says about a check is only registered where the real one has no text of its own.
/// </summary>
internal sealed class ScriptedRunner(IVerificationHost host, IVerificationStore store) : IVerificationRunner
{
    private const CheckNeeds Mic = CheckNeeds.Microphone;
    private static readonly VerificationMode[] QuickAndFull = [VerificationMode.Quick, VerificationMode.Full];
    private static readonly VerificationMode[] FullOnly = [VerificationMode.Full];

    private sealed record Script(string Id, CheckGroup Group, double Seconds, CheckNeeds Needs, VerificationMode[] Modes, string En, string Zh, string OkEn, string OkZh);

    private static readonly Script[] Scripts =
    [
        new("system.info", CheckGroup.System, 3, 0, QuickAndFull, "Windows, processor and graphics card", "Windows、处理器与显卡", "This PC was recognised.", "已识别这台电脑。"),
        new("audio.devices", CheckGroup.Audio, 2, 0, QuickAndFull, "Microphones", "麦克风设备", "One microphone is ready.", "找到一个可用的麦克风。"),
        new("audio.input", CheckGroup.Audio, 8, Mic, QuickAndFull, "Sound arrives", "能否收到声音", "Sound arrives without interruptions.", "声音正常传入，没有中断。"),
        new("audio.quality", CheckGroup.Audio, 6, Mic, QuickAndFull, "Quality of the recording", "录音质量", "The microphone is quiet and not overdriven.", "麦克风底噪低，没有失真。"),
        new("signal.fft", CheckGroup.Signal, 2, 0, QuickAndFull, "Frequencies are calculated correctly", "频率计算是否正确", "Known tones were found where they belong.", "已知的单音都出现在正确的位置。"),
        new("sensors.list", CheckGroup.Sensors, 4, 0, QuickAndFull, "Hardware readings", "硬件读数", "The readings of this PC were found.", "已找到这台电脑的读数。"),
        new("sensors.refresh", CheckGroup.Sensors, 10, 0, QuickAndFull, "Readings are kept up to date", "读数能否及时更新", "New readings arrive every second.", "每秒都有新的读数。"),
        new("performance.basic", CheckGroup.Performance, 10, 0, QuickAndFull, "Processor and memory use", "处理器与内存占用", "NoiseTrace uses little of both.", "NoiseTrace 占用很少。"),
        new("storage.report", CheckGroup.Storage, 6, 0, QuickAndFull, "Saving and reports", "保存与报告", "A test recording was saved, read again and removed.", "测试录制已保存、重新读取并删除。"),
        new("audio.rates", CheckGroup.Audio, 20, Mic, FullOnly, "Different sample rates", "多种采样率", "All common sample rates work.", "常用的采样率都能使用。"),
        new("audio.continuous", CheckGroup.Audio, 300, Mic, FullOnly, "Long recording without gaps", "长时间连续录音", "Nothing was lost.", "没有丢失任何声音。"),
        new("audio.reconnect", CheckGroup.Audio, 40, Mic | CheckNeeds.User, FullOnly, "Unplugging the microphone", "拔插麦克风", "Listening went on by itself after the microphone came back.", "重新连接麦克风后，监听自动恢复。"),
        new("performance.load", CheckGroup.Performance, 90, Mic | CheckNeeds.User, FullOnly, "Changes under load", "负载变化", "Sound and readings changed at the same moment.", "声音与读数同时发生变化。"),
        new("storage.reopen", CheckGroup.Storage, 20, 0, FullOnly, "Opening and playing a recording again", "重新打开与回放", "The recording is the same after opening it again.", "重新打开后，录制内容完全一致。"),
        new("chain.tones", CheckGroup.SoundChain, 25, Mic | CheckNeeds.Speaker, [VerificationMode.SoundChain], "Known tones", "已知频率的单音", "All tones arrived with the right pitch.", "所有单音都以正确的音高传到。"),
        new("chain.range", CheckGroup.SoundChain, 30, Mic | CheckNeeds.Speaker, [VerificationMode.SoundChain], "Deep and high sounds", "低音与高音", "Loudspeakers and microphone pass on 120 Hz to 14 kHz.", "扬声器和麦克风可以传递 120 Hz 至 14 kHz。"),
        new("phone.connect", CheckGroup.Phone, 30, CheckNeeds.Phone | CheckNeeds.User, [VerificationMode.Phone], "Connection to the phone", "手机连接", "The phone is connected.", "手机已连接。"),
        new("phone.sound", CheckGroup.Phone, 40, CheckNeeds.Phone, [VerificationMode.Phone], "Sound from the phone", "手机传来的声音", "Sound arrives without interruptions.", "声音正常传入，没有中断。"),
        new("noise.environment", CheckGroup.Noise, 30, Mic | CheckNeeds.User, [VerificationMode.Noise], "The room without the PC", "环境声音", "The room is quiet enough.", "环境足够安静。"),
        new("noise.active", CheckGroup.Noise, 60, Mic | CheckNeeds.User, [VerificationMode.Noise], "The noise itself", "异响出现时", "The noise was recorded.", "已录下异响。"),
        new("noise.diagnosis", CheckGroup.Noise, 20, CheckNeeds.User, [VerificationMode.Noise], "Analysis and your judgement", "分析与你的判断", "The analysis is finished.", "分析已完成。"),
    ];

    private static readonly Dictionary<string, (string En, string Zh)> Texts = new()
    {
        ["verify.standin.problem"] = ("The microphone delivers only sound that Windows has processed.", "麦克风只提供经过 Windows 处理的声音。"),
        ["verify.standin.failed"] = ("A test recording could not be saved.", "无法保存测试录制。"),
        ["verify.standin.missing"] = ("There was no microphone to check it with.", "没有麦克风，无法检查。"),
        ["verify.standin.unsupported"] = ("This PC does not offer it.", "这台电脑不提供此功能。"),
        ["verify.standin.denied"] = ("Windows does not let NoiseTrace use the microphone.", "Windows 不允许 NoiseTrace 使用麦克风。"),
        ["verify.standin.confirm"] = ("The level changed only a little. Whether the noise was really there, only you can say.", "音量变化很小。异响当时是否出现，只有你能判断。"),
        ["verify.standin.skipped"] = ("This was skipped.", "已跳过。"),
        ["verify.standin.cause1"] = ("Noise suppression or automatic gain is switched on for this microphone.", "这个麦克风启用了降噪或自动增益。"),
        ["verify.standin.cause2"] = ("The driver of the microphone does not offer unprocessed sound.", "麦克风驱动不提供未经处理的声音。"),
        ["verify.standin.advice1"] = ("Switch off the audio enhancements in the sound settings of Windows.", "在 Windows 声音设置中关闭音频增强。"),
        ["verify.standin.advice2"] = ("Try another microphone if there is one.", "如果有其他麦克风，可以换一个试试。"),
        ["verify.standin.activity"] = ("Listening for interruptions. You can use the PC as usual.", "正在留意有没有中断，你可以照常使用电脑。"),
        ["verify.standin.headline"] = ("A high tone near 8 kHz rises and falls with the load of the graphics card", "8 kHz 附近的高频单音随显卡负载变化"),
        ["verify.standin.unplug"] = ("Unplug the microphone", "请拔下麦克风"),
        ["verify.standin.unplug.text"] = ("Wait two seconds, then plug it in again.", "等两秒钟，再重新插上。"),
        ["verify.standin.load"] = ("Can you start a game now?", "现在可以打开一个游戏吗？"),
        ["verify.standin.load.text"] = ("Any program that keeps the graphics card busy will do.", "任何能让显卡忙起来的程序都可以。"),
        ["verify.standin.load.yes"] = ("Yes, it is running now", "可以，已经在运行"),
        ["verify.standin.load.video"] = ("I will play a video instead", "我改为播放视频"),
        ["verify.standin.room"] = ("Recording the room", "正在录环境声音"),
        ["verify.standin.room.text"] = ("Please keep quiet for a moment.", "请安静片刻。"),
        ["verify.standin.noise"] = ("Make the noise appear", "让异响出现"),
        ["verify.standin.noise.text"] = ("Do what usually causes it, for example start the game. Press Done as soon as you hear it.", "做平时会引起异响的事，例如打开游戏。一听到就点击“完成了”。"),
        ["verify.standin.feedback"] = ("This is what NoiseTrace found", "NoiseTrace 的判断"),
        ["verify.standin.feedback.text"] = ("Compare it with what you know.", "请与你了解的情况对照。"),
        ["verify.standin.phone"] = ("Connect the phone", "连接手机"),
        ["verify.standin.phone.text"] = ("Scan the code below with the phone.", "用手机扫描下方的二维码。"),
        ["verify.measure.dropped_blocks"] = ("Lost blocks of sound", "丢失的声音块"),
        ["verify.measure.noise_floor"] = ("Background level of the microphone", "麦克风底噪"),
    };

    static ScriptedRunner()
    {
        foreach (var s in Scripts)
        {
            Texts[$"verify.check.{s.Id}.title"] = (s.En, s.Zh);
            Texts[$"verify.check.{s.Id}.description"] = ("Checks: " + s.En, "检查：" + s.Zh);
            Texts[$"verify.standin.{s.Id}.ok"] = (s.OkEn, s.OkZh);
        }
        var missing = Texts.Where(t => !Loc.Current.HasKey(t.Key, "en")).ToList();
        Loc.Current.RegisterTable("en", missing.ToDictionary(t => t.Key, t => t.Value.En));
        Loc.Current.RegisterTable("zh-CN", missing.ToDictionary(t => t.Key, t => t.Value.Zh));
    }

    // ------------------------------------------------------------------ what a test can decide

    /// <summary>Outcomes that differ from "passed", by id of the check.</summary>
    public Dictionary<string, CheckOutcome> Outcomes { get; } = [];
    /// <summary>The run stays inside this check until it is set to something else.</summary>
    public volatile string? HoldAt;
    /// <summary>Whether checks that need the user really ask.</summary>
    public bool Asks { get; set; } = true;
    public double LevelDb { get; set; } = -47;
    /// <summary>Thrown by the runner itself, which it must never do.</summary>
    public Exception? Breaks { get; set; }
    /// <summary>How long closing the devices takes after a cancellation.</summary>
    public int ClosingMilliseconds { get; set; }
    public List<VerificationRequest> Requests { get; } = [];
    public List<PromptReply> Replies { get; } = [];
    /// <summary>Notices the step itself, as a check does when the microphone is unplugged.</summary>
    public void Notice() => _noticed?.Cancel();
    private CancellationTokenSource? _noticed;
    /// <summary>What the host said while the run was going on.</summary>
    public DataOrigin? SeenOrigin { get; private set; }

    // ------------------------------------------------------------------ IVerificationRunner

    public IReadOnlyList<CheckInfo> Checks { get; } = [.. Scripts.Select(s => new CheckInfo { Id = s.Id, Group = s.Group, ExpectedSeconds = s.Seconds, Needs = s.Needs, Modes = s.Modes })];
    public bool IsRunning { get; private set; }
    public bool IsPaused { get; private set; }
    private volatile bool _pause;
    public void Pause() => _pause = true;
    public void Resume() => _pause = false;

    public IReadOnlyList<CheckInfo> Plan(VerificationRequest request) =>
    [
        .. Checks.Where(c => request.Mode == VerificationMode.Custom ? request.CheckIds.Contains(c.Id)
                : c.Modes.Contains(request.Mode) || request.Mode == VerificationMode.Full && (request.WithPhone && c.Group == CheckGroup.Phone || request.WithTestSounds && c.Group == CheckGroup.SoundChain))
            .Select(c => c.Id == "audio.continuous" ? c with { ExpectedSeconds = request.ContinuousSeconds } : c.Group == CheckGroup.Noise ? c with { ExpectedSeconds = c.ExpectedSeconds * request.Rounds } : c),
    ];

    public async Task<VerificationRun> RunAsync(VerificationRequest request, IVerificationUser user, IProgress<VerificationProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        if (Breaks is { } breaks) throw breaks;
        IsRunning = true;
        Requests.Add(request);
        SeenOrigin = host.Origin;
        var plan = Plan(request);
        var done = new List<CheckResult>();
        var run = new VerificationRun
        {
            Id = Guid.NewGuid(), Mode = request.Mode, StartedUtc = DateTimeOffset.UtcNow, AppVersion = AppInfo.Version, Origin = host.Origin, System = System(host.Origin),
            Performance = [new(0, 3.4, 176, 0, 0), new(1, 4.1, 183, 0, 0)],
            Noise = request.Mode == VerificationMode.Noise ? new NoiseObservation { Suspicion = request.Suspicion, CustomText = request.CustomSuspicion } : null,
        };
        var tick = 0;
        void Report(CheckInfo? current) => progress?.Report(new VerificationProgress
        {
            Plan = plan, Finished = [.. done], Current = current, Fraction = (done.Count + 0.4) / plan.Count, SecondsLeft = plan.Skip(done.Count).Sum(c => c.ExpectedSeconds), IsPaused = IsPaused,
            Activity = current?.Id == "audio.continuous" ? new LocalizedText("verify.standin.activity") : null, Performance = new(1, 4, 182, 0, 0),
            LevelDb = !IsPaused && current?.Needs.HasFlag(CheckNeeds.Microphone) == true ? LevelDb + tick++ % 3 : double.NaN,
        });
        async Task PauseAsync(CheckInfo check)
        {
            while (_pause)
            {
                IsPaused = true;
                Report(check);
                await Task.Delay(10, cancellationToken);
            }
            IsPaused = false;
        }
        var cancelled = false;
        try
        {
            foreach (var check in plan)
            {
                await PauseAsync(check);
                Report(check);
                if (Asks && Prompt(check) is { } prompt)
                {
                    using var noticed = _noticed = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    try
                    {
                        var reply = await user.AskAsync(prompt, noticed.Token);
                        Replies.Add(reply);
                        if (reply.Feedback is { } feedback) run = run with { Noise = run.Noise! with { Feedback = feedback } };
                    }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { } // the step was noticed
                    finally { _noticed = null; }
                }
                while (HoldAt == check.Id)
                {
                    await PauseAsync(check);
                    Report(check);
                    await Task.Delay(10, cancellationToken);
                }
                await Task.Delay(1, cancellationToken);
                if (check.Id == "noise.diagnosis") run = run with { Noise = run.Noise! with { Diagnosis = Diagnosis, DiagnosedUtc = DateTimeOffset.UtcNow } };
                done.Add(Result(check, Outcomes.TryGetValue(check.Id, out var o) ? o : Usual(check), host.Origin));
                store.Save(run = run with { Checks = Complete(plan, done) });
                Report(null);
            }
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
            await Task.Delay(ClosingMilliseconds, CancellationToken.None);
        }
        (IsRunning, IsPaused, _pause) = (false, false, false);
        store.Save(run = run with { Checks = Complete(plan, done), Cancelled = cancelled, Seconds = 1 });
        return run;
    }

    private CheckOutcome Usual(CheckInfo check) => check.Needs.HasFlag(CheckNeeds.Microphone) && !host.AudioDevices.GetDevices().Any(d => d.IsActive) ? CheckOutcome.NotConnected : CheckOutcome.Passed;

    private static VerificationPrompt? Prompt(CheckInfo check)
    {
        static LocalizedText Text(string key) => new("verify.standin." + key);
        return check.Id switch
        {
            "audio.reconnect" => new VerificationPrompt { Id = "unplug", Kind = PromptKind.Instruction, Title = Text("unplug"), Text = Text("unplug.text"), DetectsItself = true },
            "performance.load" => new VerificationPrompt { Id = "load", Kind = PromptKind.Choice, Title = Text("load"), Text = Text("load.text"), Options = [new("yes", Text("load.yes")), new("video", Text("load.video"))] },
            "phone.connect" => new VerificationPrompt { Id = "phone", Kind = PromptKind.Instruction, Title = Text("phone"), Text = Text("phone.text"), DetectsItself = true },
            "noise.environment" => new VerificationPrompt { Id = "room", Kind = PromptKind.Countdown, Title = Text("room"), Text = Text("room.text"), Seconds = RoomSeconds },
            "noise.active" => new VerificationPrompt { Id = "noise", Kind = PromptKind.Instruction, Title = Text("noise"), Text = Text("noise.text"), CanSkip = false },
            "noise.diagnosis" => new VerificationPrompt { Id = "feedback", Kind = PromptKind.Feedback, Title = Text("feedback"), Text = Text("feedback.text"), Diagnosis = Diagnosis },
            _ => null,
        };
    }
    public static double RoomSeconds { get; set; } = 0.2;

    // ------------------------------------------------------------------ results

    public static readonly DiagnosisFacts Diagnosis = new()
    {
        Headline = new LocalizedText("verify.standin.headline"), State = SoundState.WorthWatching, Confidence = ConfidenceLevel.Moderate, Traits = SoundTraits.HighTone | SoundTraits.Airflow,
        Sources = [new(NoiseSource.GpuElectronics, SupportLevel.Strong), new(NoiseSource.CpuPowerDelivery, SupportLevel.Weak)], Tones = [new(8210, -52, 17, 0.72), new(4105, -66, 9, 0.4)],
    };

    private static IReadOnlyList<CheckResult> Complete(IReadOnlyList<CheckInfo> plan, List<CheckResult> done) =>
        [.. done, .. plan.Skip(done.Count).Select(c => Result(c, CheckOutcome.NotRun, DataOrigin.Real))];

    public static CheckResult Result(CheckInfo check, CheckOutcome outcome, DataOrigin origin)
    {
        static LocalizedText Text(string key) => new("verify.standin." + key);
        var hasProblem = outcome is CheckOutcome.Attention or CheckOutcome.Failed or CheckOutcome.PermissionDenied;
        return new CheckResult
        {
            Id = check.Id, Group = check.Group, Outcome = outcome, Origin = origin, Seconds = outcome == CheckOutcome.NotRun ? 0 : 1.4,
            Summary = Text(outcome switch
            {
                CheckOutcome.Passed => $"{check.Id}.ok", CheckOutcome.Attention => "problem", CheckOutcome.Failed => "failed", CheckOutcome.NotConnected => "missing", CheckOutcome.NotSupported => "unsupported",
                CheckOutcome.PermissionDenied => "denied", CheckOutcome.NeedsConfirmation => "confirm", _ => "skipped",
            }),
            Causes = hasProblem ? [Text("cause1"), Text("cause2")] : [], Advice = hasProblem ? [Text("advice1"), Text("advice2")] : [],
            Measurements = outcome is CheckOutcome.Passed or CheckOutcome.Attention && check.Group == CheckGroup.Audio ? [new("dropped_blocks", 0), new("noise_floor", -71.25, "dBFS")] : [],
            Facts = check.Id == "audio.input" ? new Dictionary<string, string> { ["format"] = "48000 Hz / 32-bit float / 2 ch" } : [],
            Error = outcome == CheckOutcome.Failed ? "IOException 0x80070070" : null,
        };
    }

    public static SystemFacts System(DataOrigin origin) => new()
    {
        OsVersion = "Windows 11 26300", Architecture = "x64", Runtime = ".NET 10", CpuName = "Example processor with sixteen cores 5950X", GpuNames = ["Example graphics card 4080", "Integrated graphics"], LogicalProcessors = 32, MemoryMegabytes = 32680,
        Microphones = [new MicrophoneFacts { Name = "Microphone of the monitor on the desk (USB Audio Device)", IsDefault = true, IsActive = true, MixFormat = "48000 Hz / 32-bit float / 2 ch", Origin = origin }],
        Sensors = [new(SensorRole.GpuPower, HardwareKind.Gpu, 1, "NVML", null), new(SensorRole.CpuLoad, HardwareKind.Cpu, 1, "Windows", null), new(SensorRole.CpuTemperature, HardwareKind.Cpu, 0, null, UnavailableReason.NeedsDriver)],
    };

    /// <summary>A run as it could lie in the store.</summary>
    public static VerificationRun Sample(VerificationMode mode, int daysAgo, params CheckOutcome[] outcomes) => new()
    {
        Id = Guid.NewGuid(), Mode = mode, StartedUtc = DateTimeOffset.UtcNow.AddDays(-daysAgo), Seconds = 95, AppVersion = AppInfo.Version, System = System(DataOrigin.Real),
        Performance = [new(0, 3.4, 176, 0, 0), new(1, 4.1, 183, 0, 0)],
        Checks = [.. Scripts.Take(outcomes.Length).Select((s, i) => Result(new CheckInfo { Id = s.Id, Group = s.Group, ExpectedSeconds = 1 }, outcomes[i], DataOrigin.Real))],
        Noise = mode == VerificationMode.Noise ? new NoiseObservation { Suspicion = NoiseSuspicion.Fan, Diagnosis = Diagnosis, DiagnosedUtc = DateTimeOffset.UtcNow } : null,
    };
}

/// <summary>Runs in memory. Files that cannot be read are only counted, as the real store does.</summary>
internal sealed class MemoryRuns : IVerificationStore
{
    private readonly Lock _gate = new();
    private readonly List<VerificationRun> _runs = [];
    public Exception? Problem { get; set; }
    public int Damaged { get; set; }
    public event Action? Changed;
    public IReadOnlyList<VerificationRun> List() { lock (_gate) return [.. _runs.OrderByDescending(r => r.StartedUtc)]; }
    public VerificationRun? Get(Guid id) { lock (_gate) return _runs.Find(r => r.Id == id); }
    public void Save(VerificationRun run)
    {
        if (Problem is { } problem) throw problem;
        lock (_gate)
        {
            _runs.RemoveAll(r => r.Id == run.Id);
            _runs.Add(run);
        }
        Changed?.Invoke();
    }
    public void Delete(Guid id)
    {
        if (Problem is { } problem) throw problem;
        lock (_gate) _runs.RemoveAll(r => r.Id == id);
        Changed?.Invoke();
    }
    public int Recoveries { get; private set; }
    public IReadOnlyList<VerificationRun> RecoverInterrupted() { Recoveries++; return []; }
}

/// <summary>Packages that say truthfully what the options left in them.</summary>
internal sealed class ScriptedPackages : IVerificationPackages
{
    public Exception? Problem { get; set; }
    public List<PackageOptions> Previewed { get; } = [];
    public List<(PackageOptions Options, string Path, VerificationRun Run)> Exported { get; } = [];

    public PackagePreview Preview(VerificationRun run, PackageOptions options)
    {
        lock (Previewed) Previewed.Add(options);
        PackagePreviewLine Line(string en, string value, bool included = true) => new(LocalizedText.Literal(en), LocalizedText.Literal(value), included);
        return new PackagePreview
        {
            ApproximateBytes = 24_800 + (options.Audio ? 5_000_000 : 0),
            Json = JsonSerializer.Serialize(new { run.Mode, run.AppVersion, options, run.Checks }, new JsonSerializerOptions { WriteIndented = true }),
            Lines =
            [
                Line("NoiseTrace", run.AppVersion), Line("Windows", $"{run.System.OsVersion} {run.System.Architecture}"), Line("CPU, GPU", $"{run.System.CpuName}, {string.Join(", ", run.System.GpuNames)}", options.HardwareNames),
                Line("USB, Bluetooth", string.Join(", ", run.System.Microphones.Select(m => m.Name)), options.DeviceNames), Line("Checks", $"{run.Checks.Count}"), Line("Notes", run.Notes.Length > 0 ? run.Notes : "—", options.Notes),
                Line("WAV", "—", options.Audio), Line("IP, MAC, SSID", "—", included: false),
            ],
        };
    }

    public async Task ExportAsync(VerificationRun run, PackageOptions options, string path, CancellationToken cancellationToken = default)
    {
        if (Problem is { } problem) throw problem;
        await File.WriteAllTextAsync(path, Preview(run, options).Json, cancellationToken);
        Exported.Add((options, path, run));
    }

    public Task<PackageContent> ReadAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}

/// <summary>Loudspeakers that nobody hears.</summary>
internal sealed class FakeSpeaker : ISpeakerOutput
{
    public SpeakerInfo? Info { get; set; } = new() { Name = "Loudspeakers (USB Audio Device)", IsHeadphones = Tristate.Yes, Volume = 0.3f, Muted = true, SampleRate = 48000 };
    public List<float[]> Played { get; } = [];
    public bool WasStopped { get; private set; }
    public SpeakerInfo? GetDefault() => Info;
    public async Task<double> PlayAsync(ReadOnlyMemory<float> samples, int sampleRate, CancellationToken cancellationToken = default)
    {
        Played.Add(samples.ToArray());
        await Task.Delay(TimeSpan.FromSeconds((double)samples.Length / sampleRate), cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        WasStopped = cancellationToken.IsCancellationRequested;
        return 0;
    }
}
