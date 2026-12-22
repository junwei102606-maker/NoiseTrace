using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Engine;

/// <summary>What has to happen before a phase can be measured.</summary>
public enum GuidedCue
{
    /// <summary>The user confirms that the PC is in the requested state.</summary>
    Confirm,
    /// <summary>External power must be connected; detected automatically on PCs with a battery.</summary>
    PlugCharger,
    /// <summary>External power must be disconnected; detected automatically on PCs with a battery.</summary>
    UnplugCharger,
}

/// <summary>One condition that is measured for a fixed time.</summary>
/// <param name="Condition">Tag stored with the segment; equal tags are repeats of the same condition.</param>
/// <param name="Label">Short name of the condition.</param>
/// <param name="Instruction">What the user should do before the measurement.</param>
/// <param name="Seconds">Measuring time.</param>
/// <param name="Cue">How the start is recognised.</param>
public sealed record GuidedPhase(string Condition, LocalizedText Label, LocalizedText Instruction, double Seconds, GuidedCue Cue = GuidedCue.Confirm);

/// <summary>A guided test: phases that are repeated for several rounds so that a coincidence does not look like a cause.</summary>
public sealed record GuidedTestDefinition
{
    public required string Id { get; init; }
    public required IReadOnlyList<GuidedPhase> Phases { get; init; }
    public int Rounds { get; init; } = 2;
    /// <summary>Sensors that make the result more useful. Missing ones are announced before the test starts.</summary>
    public IReadOnlyList<SensorRole> UsefulSensors { get; init; } = [];
    public bool NeedsBattery { get; init; }

    public LocalizedText Title => new($"engine.test.{Id}.title");
    public LocalizedText Description => new($"engine.test.{Id}.description");
    public double TotalSeconds => Phases.Sum(p => p.Seconds + GuidedTestRunner.SettlingSeconds) * Rounds;

    private static GuidedPhase Phase(string condition, string test, double seconds, GuidedCue cue = GuidedCue.Confirm) =>
        new(condition, new LocalizedText($"engine.condition.{condition}"), new LocalizedText($"engine.test.{test}.{condition}"), seconds, cue);

    /// <summary>The built-in tests in the order they are offered.</summary>
    public static IReadOnlyList<GuidedTestDefinition> BuiltIn { get; } =
    [
        new()
        {
            Id = "electrical", Rounds = 2, UsefulSensors = [SensorRole.GpuPower, SensorRole.CpuPower],
            Phases = [Phase("idle", "electrical", 30), Phase("load", "electrical", 45)],
        },
        new()
        {
            Id = "gpu", Rounds = 2, UsefulSensors = [SensorRole.GpuPower, SensorRole.GpuFanRpm, SensorRole.FrameRate],
            Phases = [Phase("idle", "gpu", 30), Phase("uncapped", "gpu", 45), Phase("capped", "gpu", 45)],
        },
        new()
        {
            Id = "charger", Rounds = 3, NeedsBattery = true, UsefulSensors = [SensorRole.AcOnline, SensorRole.BatteryRate],
            Phases = [Phase("ac-off", "charger", 25, GuidedCue.UnplugCharger), Phase("ac-on", "charger", 25, GuidedCue.PlugCharger)],
        },
        new()
        {
            Id = "fan", Rounds = 1, UsefulSensors = [SensorRole.CpuFanRpm, SensorRole.GpuFanRpm, SensorRole.CaseFanRpm],
            Phases = [Phase("idle", "fan", 45), Phase("load", "fan", 120), Phase("cooldown", "fan", 120)],
        },
        new()
        {
            Id = "periodic", Rounds = 1, UsefulSensors = [SensorRole.CpuFanRpm, SensorRole.GpuFanRpm, SensorRole.DiskActivity],
            Phases = [Phase("steady", "periodic", 90)],
        },
        new()
        {
            Id = "game", Rounds = 1, UsefulSensors = [SensorRole.GpuPower, SensorRole.GpuLoad, SensorRole.FrameRate],
            Phases = [Phase("idle", "game", 30), Phase("game", "game", 180), Phase("idle", "game", 30)],
        },
    ];

    public const int MinSeconds = 10, MaxSeconds = 600, MaxRounds = 10;

    /// <summary>A user-defined A/B test.</summary>
    public static GuidedTestDefinition Custom(string nameA, string nameB, double seconds, int rounds)
    {
        seconds = Math.Clamp(seconds, MinSeconds, MaxSeconds);
        GuidedPhase Make(string tag, string name) => new(tag, LocalizedText.Literal(name),
            new LocalizedText("engine.test.custom.phase", LocalizedText.Literal(name)), seconds);
        return new GuidedTestDefinition
        {
            Id = "custom", Rounds = Math.Clamp(rounds, 1, MaxRounds), Phases = [Make("custom-a", nameA), Make("custom-b", nameB)],
        };
    }
}

public enum GuidedStage
{
    NotStarted,
    /// <summary>Waiting for the user (or the charger) to set up the next phase.</summary>
    Instruction,
    /// <summary>Short pause so that the click of a switch or a step away from the PC is not measured.</summary>
    Settling,
    Measuring,
    Finished,
}

/// <summary>
/// Leads through a <see cref="GuidedTestDefinition"/> and labels the recording. Holds no timer: the owner calls
/// <see cref="Tick"/> regularly (about ten times per second). Use from one thread.
/// </summary>
public sealed class GuidedTestRunner
{
    public const double SettlingSeconds = 3;

    private readonly SessionRecording _recording;
    private readonly Func<SensorRole, float> _reading;
    private double _stageStart;

    /// <param name="definition">The test to run.</param>
    /// <param name="recording">A recording that has been started for this test.</param>
    /// <param name="reading">Current value of the first sensor with a role, NaN when there is none.</param>
    public GuidedTestRunner(GuidedTestDefinition definition, SessionRecording recording, Func<SensorRole, float> reading)
    {
        Definition = definition;
        _recording = recording;
        _reading = reading;
    }

    public GuidedTestDefinition Definition { get; }
    public GuidedStage Stage { get; private set; }
    /// <summary>Zero-based index over all rounds.</summary>
    public int Step { get; private set; }
    public int StepCount => Definition.Phases.Count * Definition.Rounds;
    public int Round => Math.Min(Step / Definition.Phases.Count, Definition.Rounds - 1) + 1;
    public GuidedPhase Phase => Definition.Phases[Step % Definition.Phases.Count];
    public bool CanRedo => Stage is GuidedStage.Settling or GuidedStage.Measuring;

    /// <summary>Seconds left in the settling or measuring stage.</summary>
    public double Remaining { get; private set; }

    /// <summary>0..1 over all measuring time of the test.</summary>
    public double Progress
    {
        get
        {
            if (IsComplete) return 1;
            var total = Definition.Phases.Sum(p => p.Seconds) * Definition.Rounds;
            var done = 0.0;
            for (var i = 0; i < Step; i++) done += Definition.Phases[i % Definition.Phases.Count].Seconds;
            if (Stage == GuidedStage.Measuring) done += Phase.Seconds - Remaining;
            return Math.Clamp(done / total, 0, 1);
        }
    }

    /// <summary>
    /// For charger phases on a PC that reports its power source: whether the requested state is reached. Null when the
    /// user has to confirm.
    /// </summary>
    public bool? CueDetected
    {
        get
        {
            if (Phase.Cue == GuidedCue.Confirm) return null;
            // A desktop PC always reports "external power"; only with a battery does the value say anything.
            if (float.IsNaN(_reading(SensorRole.BatteryLevel))) return null;
            var ac = _reading(SensorRole.AcOnline);
            return float.IsNaN(ac) ? null : ac >= 0.5f == (Phase.Cue == GuidedCue.PlugCharger);
        }
    }

    public void Begin()
    {
        if (Stage != GuidedStage.NotStarted) throw new InvalidOperationException("The test has already started.");
        Stage = GuidedStage.Instruction;
    }

    /// <summary>The user confirms that the instruction has been followed.</summary>
    public void Confirm()
    {
        if (Stage == GuidedStage.Instruction) Enter(GuidedStage.Settling);
    }

    /// <summary>Throws the current measurement away and shows its instruction again.</summary>
    public void Redo()
    {
        if (!CanRedo) return;
        _recording.CancelSegment();
        Stage = GuidedStage.Instruction;
        Remaining = 0;
    }

    /// <summary>Ends the test early. Completed phases are kept.</summary>
    public void Finish()
    {
        if (Stage is GuidedStage.Finished or GuidedStage.NotStarted) return;
        _recording.CancelSegment();
        Stage = GuidedStage.Finished;
        Remaining = 0;
    }

    public void Tick()
    {
        var now = _recording.Elapsed;
        switch (Stage)
        {
            case GuidedStage.Instruction when CueDetected == true:
                Enter(GuidedStage.Settling);
                break;
            case GuidedStage.Settling:
                Remaining = SettlingSeconds - (now - _stageStart);
                if (Remaining > 0) break;
                if (!_recording.BeginSegment(Phase.Condition, Phase.Label)) break; // no sound has arrived yet
                Enter(GuidedStage.Measuring);
                break;
            case GuidedStage.Measuring:
                // Pulling the plug half-way would mix two conditions in one measurement.
                if (CueDetected == false) { Redo(); break; }
                Remaining = Phase.Seconds - (now - _stageStart);
                if (Remaining > 0) break;
                _recording.EndSegment();
                Step++;
                Remaining = 0;
                if (Step >= StepCount)
                {
                    Step = StepCount - 1;
                    IsComplete = true;
                    Stage = GuidedStage.Finished;
                }
                else
                {
                    Stage = GuidedStage.Instruction;
                }
                break;
        }
    }

    /// <summary>All phases of all rounds were measured.</summary>
    public bool IsComplete { get; private set; }

    private void Enter(GuidedStage stage)
    {
        Stage = stage;
        _stageStart = _recording.Elapsed;
        Remaining = stage == GuidedStage.Settling ? SettlingSeconds : Phase.Seconds;
    }
}

/// <summary>Result of listening to the room before a test.</summary>
public enum EnvironmentVerdict
{
    Good,
    /// <summary>The signal is close to the microphone's own noise; quiet sounds will be missed.</summary>
    TooQuiet,
    /// <summary>The microphone is overloaded.</summary>
    Clipping,
    /// <summary>Loud changes that do not come from the PC would spoil the comparison.</summary>
    Unsteady,
}

/// <summary>Judges a few seconds of level readings before a test.</summary>
public static class EnvironmentCheck
{
    public const double Seconds = 6;

    /// <param name="levels">Fast RMS levels in dBFS, about ten per second.</param>
    /// <param name="clipped">Whether the input clipped during that time.</param>
    public static EnvironmentVerdict Judge(IReadOnlyCollection<float> levels, bool clipped)
    {
        if (clipped) return EnvironmentVerdict.Clipping;
        var sorted = levels.Where(float.IsFinite).Order().ToArray();
        if (sorted.Length == 0) return EnvironmentVerdict.TooQuiet;
        // Below -85 dBFS a 16-bit microphone path mostly delivers its own noise.
        if (sorted[sorted.Length / 2] < -85) return EnvironmentVerdict.TooQuiet;
        var spread = sorted[(int)(0.95 * (sorted.Length - 1))] - sorted[(int)(0.1 * (sorted.Length - 1))];
        // A PC in a steady state stays within a few dB; speech or music moves by far more than 12 dB.
        return spread > 12 ? EnvironmentVerdict.Unsteady : EnvironmentVerdict.Good;
    }
}
