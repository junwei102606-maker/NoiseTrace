using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using NoiseTrace.Core.Hardware;
using static NoiseTrace.Hardware.Windows.Interop.NativeMethods;

namespace NoiseTrace.Hardware.Windows;

/// <summary>
/// Parser for the header and application table of the RivaTuner Statistics Server shared memory, version 2.x.
/// Works on a byte span with explicit offsets, so it never depends on struct layout or on the RTSS headers.
/// </summary>
/// <remarks>
/// Header (32-bit little-endian fields): 0 signature, 4 version, 8 application entry size, 12 application table
/// offset, 16 application table length. Application entry: 0 process id, 268 period start, 272 period end (both in
/// GetTickCount milliseconds), 276 frames presented in the period.
/// </remarks>
internal static class RtssSharedMemory
{
    public const string MappingName = "RTSSSharedMemoryV2";

    /// <summary>The multi-character constant 'RTSS'. RTSS overwrites it with 0xDEAD when it shuts down.</summary>
    public const uint Signature = 0x52545353;

    private const int HeaderLength = 20;
    private const int EntryFieldsLength = 280;

    /// <summary>An application that has not completed a measuring period for this long is not presenting frames.</summary>
    private const uint StaleMilliseconds = 3000;

    public enum State
    {
        Ok,
        /// <summary>RTSS has shut down or has not finished starting.</summary>
        NotRunning,
        /// <summary>A version or table layout this parser does not understand.</summary>
        UnknownLayout,
    }

    public static State Check(ReadOnlySpan<byte> memory)
    {
        if (memory.Length < HeaderLength || U32(memory, 0) != Signature) return State.NotRunning;
        if (U32(memory, 4) >> 16 != 2) return State.UnknownLayout;
        var size = U32(memory, 8);
        var offset = U32(memory, 12);
        var count = U32(memory, 16);
        return size >= EntryFieldsLength && count is > 0 and <= 4096 && offset + (ulong)size * count <= (ulong)memory.Length
            ? State.Ok
            : State.UnknownLayout;
    }

    /// <summary>
    /// Frame rate of the foreground application. When that one draws no frames RTSS knows of (the user has switched to
    /// NoiseTrace while a game keeps running), the application that presented most recently is used.
    /// NaN when no application is presenting.
    /// </summary>
    /// <param name="memory">The mapped view.</param>
    /// <param name="foregroundProcess">Process id of the foreground window, 0 if unknown.</param>
    /// <param name="ownProcess">NoiseTrace's own process id; its window redraws are never reported as a frame rate.</param>
    /// <param name="tickCount">Current GetTickCount value.</param>
    public static float FrameRate(ReadOnlySpan<byte> memory, uint foregroundProcess, uint ownProcess, uint tickCount)
    {
        if (Check(memory) != State.Ok) return float.NaN;
        var size = (int)U32(memory, 8);
        var offset = (int)U32(memory, 12);
        var count = (int)U32(memory, 16);

        var best = float.NaN;
        var bestAge = uint.MaxValue;
        for (var i = 0; i < count; i++)
        {
            var entry = memory.Slice(offset + i * size, EntryFieldsLength);
            var process = U32(entry, 0);
            if (process == 0 || process == ownProcess) continue;
            var start = U32(entry, 268);
            var end = U32(entry, 272);
            var frames = U32(entry, 276);
            // Unsigned arithmetic keeps working when the 49.7-day tick counter wraps around.
            var period = end - start;
            if (start == 0 || frames == 0 || period is 0 or > 60_000) continue;
            var age = tickCount - end;
            if (age > 0x80000000) age = 0; // Finished between our clock read and this one.
            if (age > StaleMilliseconds) continue;

            var rate = 1000f * frames / period;
            if (process == foregroundProcess) return rate;
            if (age < bestAge)
            {
                best = rate;
                bestAge = age;
            }
        }
        return best;
    }

    private static uint U32(ReadOnlySpan<byte> memory, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(memory[offset..]);
}

/// <summary>
/// Frame rate of the foreground application from RivaTuner Statistics Server (installed with MSI Afterburner), read
/// from its shared memory while it runs. The mapping is opened read-only.
/// </summary>
/// <remarks>
/// Whether the sensor exists is decided during discovery. If RTSS is started later, call
/// <see cref="HardwareMonitor.RediscoverAsync"/>; if it exits during a run the sensor delivers NaN.
/// </remarks>
public sealed unsafe class RtssTelemetryProvider : ITelemetryProvider
{
    private const double ReopenSeconds = 5;

    private SensorDescriptor[] _sensors = [];
    private MemoryMappedFile? _file;
    private MemoryMappedViewAccessor? _view;
    private byte* _pointer;
    private int _length;
    private long _nextOpen;

    /// <inheritdoc />
    public string Name => "RTSS";

    /// <inheritdoc />
    public IReadOnlyList<SensorDescriptor> Sensors => _sensors;

    /// <inheritdoc />
    public IReadOnlyList<UnavailableSensor> Unavailable { get; private set; } = [];

    /// <inheritdoc />
    public ProviderStatus Initialize()
    {
        Close();
        _sensors = [];
        Unavailable = [];
        var state = TryOpen() ? RtssSharedMemory.Check(Memory) : RtssSharedMemory.State.NotRunning;
        if (state != RtssSharedMemory.State.Ok)
        {
            Close();
            var (reason, detail) = state == RtssSharedMemory.State.UnknownLayout
                ? (UnavailableReason.VendorInterfaceUnavailable, WindowsText.RtssLayout)
                : (UnavailableReason.ExternalAppNotRunning, WindowsText.RtssNotRunning);
            Unavailable = [new UnavailableSensor(SensorRole.FrameRate, HardwareKind.System, reason, detail)];
            return new ProviderStatus(Name, false, 0, detail);
        }

        _sensors =
        [
            new SensorDescriptor
            {
                Id = SensorId.Create("rtss", HardwareKind.System, 0, SensorKind.FrameRate),
                Hardware = HardwareKind.System,
                HardwareName = "RTSS",
                Kind = SensorKind.FrameRate,
                Role = SensorRole.FrameRate,
                Name = SensorNames.FrameRate,
                Unit = SensorDescriptor.UnitFor(SensorKind.FrameRate),
                Provider = Name,
                // RTSS counts the frames of one-second periods.
                AveragingWindowSeconds = 1,
            },
        ];
        return new ProviderStatus(Name, true, 1);
    }

    /// <inheritdoc />
    public void Poll(Span<float> values)
    {
        values.Fill(float.NaN);
        if (_sensors.Length == 0) return;
        if (_view is not null && RtssSharedMemory.Check(Memory) != RtssSharedMemory.State.Ok) Close();
        if (_view is null)
        {
            var now = Environment.TickCount64;
            if (now < _nextOpen) return;
            _nextOpen = now + (long)(ReopenSeconds * 1000);
            if (!TryOpen()) return;
        }
        _ = GetWindowThreadProcessId(GetForegroundWindow(), out var process);
        values[0] = RtssSharedMemory.FrameRate(Memory, process, (uint)Environment.ProcessId, (uint)Environment.TickCount);
    }

    /// <inheritdoc />
    public void Dispose() => Close();

    private ReadOnlySpan<byte> Memory => new(_pointer, _length);

    private bool TryOpen()
    {
        try
        {
            _file = MemoryMappedFile.OpenExisting(RtssSharedMemory.MappingName, MemoryMappedFileRights.Read);
            _view = _file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            byte* pointer = null;
            _view.SafeMemoryMappedViewHandle.AcquirePointer(ref pointer);
            _pointer = pointer + _view.PointerOffset;
            _length = (int)Math.Min(_view.Capacity, int.MaxValue);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Close();
            return false;
        }
    }

    private void Close()
    {
        if (_pointer != null) _view!.SafeMemoryMappedViewHandle.ReleasePointer();
        _pointer = null;
        _length = 0;
        _view?.Dispose();
        _view = null;
        _file?.Dispose();
        _file = null;
    }
}
