using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace NoiseTrace.Probe.Tests;

/// <summary>
/// An installed Edge or Chrome, headless, with its own temporary profile, a WAV file as microphone and no access to
/// any host except 127.0.0.1. Controlled over the DevTools protocol; ended by process id.
/// </summary>
internal sealed class HeadlessBrowser : IAsyncDisposable
{
    private readonly TempFolder _profile;
    private readonly Process _process;
    private readonly ClientWebSocket _socket = new();
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private Task _reader = Task.CompletedTask;
    private string? _session;
    private volatile string? _workerSession;
    private int _nextId;

    private HeadlessBrowser(Process process, TempFolder profile)
    {
        _process = process;
        _profile = profile;
    }

    /// <summary>Console messages and uncaught exceptions of the page.</summary>
    public ConcurrentQueue<string> Console { get; } = new();

    public static string? Find(string name)
    {
        var relative = name == "edge" ? @"Microsoft\Edge\Application\msedge.exe" : @"Google\Chrome\Application\chrome.exe";
        return new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData }
            .Select(folder => Path.Combine(Environment.GetFolderPath(folder), relative)).FirstOrDefault(File.Exists);
    }

    public static async Task<HeadlessBrowser> StartAsync(string executable, string microphoneWav)
    {
        var profile = new TempFolder();
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var argument in new[]
                 {
                     "--headless=new", "--remote-debugging-port=0", $"--user-data-dir={profile.Path}", "--no-first-run", "--no-default-browser-check",
                     "--disable-background-networking", "--disable-component-update", "--disable-sync", "--disable-extensions", "--mute-audio",
                     "--host-resolver-rules=MAP * ~NOTFOUND , EXCLUDE 127.0.0.1",
                     "--use-fake-device-for-media-stream", "--use-fake-ui-for-media-stream", $"--use-file-for-fake-audio-capture={microphoneWav}",
                     "about:blank",
                 })
            start.ArgumentList.Add(argument);
        var process = Process.Start(start)!;
        process.OutputDataReceived += static (_, _) => { };
        process.ErrorDataReceived += static (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        var browser = new HeadlessBrowser(process, profile);
        try
        {
            await browser.AttachAsync();
            return browser;
        }
        catch
        {
            await browser.DisposeAsync();
            throw;
        }
    }

    private async Task AttachAsync()
    {
        var portFile = Path.Combine(_profile.Path, "DevToolsActivePort");
        string[] lines = [];
        await Eventually.TrueAsync(() =>
        {
            try
            {
                lines = File.ReadAllLines(portFile);
            }
            catch (IOException)
            {
            }
            return lines.Length >= 2;
        }, "the browser's DevTools port", 20);
        await _socket.ConnectAsync(new Uri($"ws://127.0.0.1:{lines[0]}{lines[1]}"), TestContext.Current.CancellationToken);
        _reader = Task.Run(ReadLoopAsync);
        var target = (await SendAsync("Target.createTarget", new { url = "about:blank" })).GetProperty("targetId").GetString();
        _session = (await SendAsync("Target.attachToTarget", new { targetId = target, flatten = true })).GetProperty("sessionId").GetString();
        await SendAsync("Page.enable");
        await SendAsync("Runtime.enable");
        await SendAsync("Log.enable");
        await SendAsync("Target.setAutoAttach", new { autoAttach = true, waitForDebuggerOnStart = false, flatten = true });
    }

    public Task<JsonElement> SendAsync(string method, object? parameters = null) => SendAsync(_session, method, parameters);

    private async Task<JsonElement> SendAsync(string? session, string method, object? parameters)
    {
        var id = Interlocked.Increment(ref _nextId);
        var completion = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = completion;
        var message = new Dictionary<string, object> { ["id"] = id, ["method"] = method, ["params"] = parameters ?? new { } };
        if (session is not null) message["sessionId"] = session;
        await _sendGate.WaitAsync(TestContext.Current.CancellationToken);
        try
        {
            await _socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message), WebSocketMessageType.Text, true, TestContext.Current.CancellationToken);
        }
        finally
        {
            _sendGate.Release();
        }
        return await completion.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
    }

    /// <summary>Evaluates an expression in the page, as if in response to a tap, and returns its JSON value.</summary>
    public Task<JsonElement> EvaluateAsync(string expression) => EvaluateAsync(_session, expression);

    /// <summary>Evaluates an expression in the page's network worker.</summary>
    public Task<JsonElement> EvaluateInWorkerAsync(string expression) =>
        EvaluateAsync(_workerSession ?? throw new InvalidOperationException("No worker is running."), expression);

    private async Task<JsonElement> EvaluateAsync(string? session, string expression)
    {
        var result = await SendAsync(session, "Runtime.evaluate", new { expression, returnByValue = true, awaitPromise = true, userGesture = true });
        if (result.TryGetProperty("exceptionDetails", out var details)) throw new InvalidOperationException(details.GetRawText());
        return result.GetProperty("result").TryGetProperty("value", out var value) ? value : default;
    }

    public async Task<string> TextAsync(string id) =>
        (await EvaluateAsync($"document.getElementById('{id}')?.innerText ?? ''")).GetString() ?? "";

    public async Task WaitForAsync(string expression, double seconds = 10)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (true)
        {
            try
            {
                if ((await EvaluateAsync($"!!({expression})")).ValueKind == JsonValueKind.True) return;
            }
            catch (InvalidOperationException)
            {
                // The page is being replaced.
            }
            if (DateTime.UtcNow > deadline)
            {
                var body = await EvaluateAsync("location.href + '\\n' + document.body.innerText");
                Assert.Fail($"Timed out waiting for {expression}\nPage: {body}\nConsole: {string.Join('\n', Console)}");
            }
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }

    public async Task ScreenshotAsync(string path)
    {
        var data = (await SendAsync("Page.captureScreenshot", new { format = "png", captureBeyondViewport = true })).GetProperty("data").GetString()!;
        await File.WriteAllBytesAsync(path, Convert.FromBase64String(data), TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            _session = null;
            if (_socket.State == WebSocketState.Open) await SendAsync("Browser.close");
        }
        catch (Exception ex) when (ex is WebSocketException or TimeoutException or OperationCanceledException or InvalidOperationException or IOException)
        {
        }
        _socket.Abort();
        await _reader;
        _socket.Dispose();
        using (var patience = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
        {
            try
            {
                await _process.WaitForExitAsync(patience.Token);
            }
            catch (OperationCanceledException)
            {
                _process.Kill(entireProcessTree: true); // only the process started above and its children
                await _process.WaitForExitAsync(CancellationToken.None);
            }
        }
        _process.Dispose();
        _profile.Dispose();
    }

    private async Task ReadLoopAsync()
    {
        var buffer = new byte[1 << 16];
        using var message = new MemoryStream();
        try
        {
            while (true)
            {
                message.SetLength(0);
                ValueWebSocketReceiveResult result;
                do
                {
                    result = await _socket.ReceiveAsync(buffer.AsMemory(), CancellationToken.None);
                    message.Write(buffer, 0, result.Count);
                } while (!result.EndOfMessage);
                if (result.MessageType == WebSocketMessageType.Close) break;
                using var document = JsonDocument.Parse(message.GetBuffer().AsMemory(0, (int)message.Length));
                Dispatch(document.RootElement.Clone());
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException or IOException)
        {
        }
        foreach (var pending in _pending.Values) pending.TrySetException(new WebSocketException("The browser closed the connection."));
    }

    private void Dispatch(JsonElement message)
    {
        if (message.TryGetProperty("id", out var id))
        {
            if (!_pending.TryRemove(id.GetInt32(), out var completion)) return;
            if (message.TryGetProperty("error", out var error)) completion.TrySetException(new InvalidOperationException(error.GetRawText()));
            else completion.TrySetResult(message.GetProperty("result"));
            return;
        }
        var method = message.GetProperty("method").GetString();
        if (method == "Target.attachedToTarget" &&
            message.GetProperty("params").GetProperty("targetInfo").GetProperty("type").GetString() == "worker")
            _workerSession = message.GetProperty("params").GetProperty("sessionId").GetString();
        if (method is "Runtime.exceptionThrown" or "Runtime.consoleAPICalled" or "Log.entryAdded")
            Console.Enqueue($"{method}: {message.GetProperty("params").GetRawText()}");
    }
}
