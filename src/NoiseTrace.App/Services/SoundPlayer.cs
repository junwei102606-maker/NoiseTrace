using NoiseTrace.Audio.Wasapi;

namespace NoiseTrace.App.Services;

/// <summary>Plays the sound of a recording.</summary>
public interface ISoundPlayer : IAsyncDisposable
{
    /// <summary>The end was reached or the device failed. Raised on any thread.</summary>
    event Action? Ended;
    bool IsPlaying { get; }
    double Position { get; }
    /// <summary>Plays from a time (null = where it stopped) to a time (null = to the end).</summary>
    void Play(double? from = null, double? to = null);
    void Pause();
    void Seek(double seconds);
}

/// <summary>Plays through the speakers chosen in Windows.</summary>
internal sealed class WindowsSoundPlayer : ISoundPlayer
{
    private readonly AudioFilePlayer _player;

    public WindowsSoundPlayer(string path)
    {
        _player = new AudioFilePlayer(path);
        _player.Ended += () => Ended?.Invoke();
    }

    public event Action? Ended;
    public bool IsPlaying => _player.IsPlaying;
    public double Position => _player.Position;
    public void Play(double? from = null, double? to = null) => _player.Play(from, to);
    public void Pause() => _player.Pause();
    public void Seek(double seconds) => _player.Seek(seconds);
    public ValueTask DisposeAsync() => _player.DisposeAsync();
}
