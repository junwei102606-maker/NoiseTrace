using System.Globalization;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Audio.Wasapi;

/// <summary>HRESULT values the capture path reacts to (audioclient.h, winerror.h).</summary>
internal static class HResults
{
    public const int E_ACCESSDENIED = unchecked((int)0x80070005);
    public const int E_INVALIDARG = unchecked((int)0x80070057);
    public const int E_NOTFOUND = unchecked((int)0x80070490);
    public const int E_NOINTERFACE = unchecked((int)0x80004002);
    public const int RPC_E_DISCONNECTED = unchecked((int)0x80010108);
    public const int RPC_S_SERVER_UNAVAILABLE = unchecked((int)0x800706BA);
    public const int RPC_S_CALL_FAILED = unchecked((int)0x800706BE);

    public const int AUDCLNT_E_DEVICE_INVALIDATED = unchecked((int)0x88890004);
    public const int AUDCLNT_E_UNSUPPORTED_FORMAT = unchecked((int)0x88890008);
    public const int AUDCLNT_E_DEVICE_IN_USE = unchecked((int)0x8889000A);
    public const int AUDCLNT_E_EXCLUSIVE_MODE_NOT_ALLOWED = unchecked((int)0x8889000E);
    public const int AUDCLNT_E_ENDPOINT_CREATE_FAILED = unchecked((int)0x8889000F);
    public const int AUDCLNT_E_SERVICE_NOT_RUNNING = unchecked((int)0x88890010);
    public const int AUDCLNT_E_BUFDURATION_PERIOD_NOT_EQUAL = unchecked((int)0x88890013);
    public const int AUDCLNT_E_BUFFER_ERROR = unchecked((int)0x88890018);
    public const int AUDCLNT_E_BUFFER_SIZE_NOT_ALIGNED = unchecked((int)0x88890019);
    public const int AUDCLNT_E_INVALID_DEVICE_PERIOD = unchecked((int)0x88890020);
    public const int AUDCLNT_E_RESOURCES_INVALIDATED = unchecked((int)0x88890026);
    public const int AUDCLNT_E_RAW_MODE_UNSUPPORTED = unchecked((int)0x88890027);

    public static string Name(int hresult) => hresult switch
    {
        E_ACCESSDENIED => "E_ACCESSDENIED",
        E_INVALIDARG => "E_INVALIDARG",
        E_NOTFOUND => "E_NOTFOUND",
        E_NOINTERFACE => "E_NOINTERFACE",
        RPC_E_DISCONNECTED => "RPC_E_DISCONNECTED",
        RPC_S_SERVER_UNAVAILABLE => "RPC_S_SERVER_UNAVAILABLE",
        RPC_S_CALL_FAILED => "RPC_S_CALL_FAILED",
        AUDCLNT_E_DEVICE_INVALIDATED => "AUDCLNT_E_DEVICE_INVALIDATED",
        AUDCLNT_E_UNSUPPORTED_FORMAT => "AUDCLNT_E_UNSUPPORTED_FORMAT",
        AUDCLNT_E_DEVICE_IN_USE => "AUDCLNT_E_DEVICE_IN_USE",
        AUDCLNT_E_EXCLUSIVE_MODE_NOT_ALLOWED => "AUDCLNT_E_EXCLUSIVE_MODE_NOT_ALLOWED",
        AUDCLNT_E_ENDPOINT_CREATE_FAILED => "AUDCLNT_E_ENDPOINT_CREATE_FAILED",
        AUDCLNT_E_SERVICE_NOT_RUNNING => "AUDCLNT_E_SERVICE_NOT_RUNNING",
        AUDCLNT_E_BUFDURATION_PERIOD_NOT_EQUAL => "AUDCLNT_E_BUFDURATION_PERIOD_NOT_EQUAL",
        AUDCLNT_E_BUFFER_ERROR => "AUDCLNT_E_BUFFER_ERROR",
        AUDCLNT_E_BUFFER_SIZE_NOT_ALIGNED => "AUDCLNT_E_BUFFER_SIZE_NOT_ALIGNED",
        AUDCLNT_E_INVALID_DEVICE_PERIOD => "AUDCLNT_E_INVALID_DEVICE_PERIOD",
        AUDCLNT_E_RESOURCES_INVALIDATED => "AUDCLNT_E_RESOURCES_INVALIDATED",
        AUDCLNT_E_RAW_MODE_UNSUPPORTED => "AUDCLNT_E_RAW_MODE_UNSUPPORTED",
        _ => "",
    };

    public static string Format(int hresult)
    {
        var name = Name(hresult);
        var hex = "0x" + ((uint)hresult).ToString("X8", CultureInfo.InvariantCulture);
        return name.Length == 0 ? hex : hex + " " + name;
    }
}

/// <summary>What the supervisor should do about a failed open or a stream that ended with an error.</summary>
internal enum FailureAction
{
    /// <summary>Open again at once; nothing is wrong (the default device changed).</summary>
    Reopen,
    /// <summary>Try again with back-off; give up after a bounded number of attempts.</summary>
    RetryBounded,
    /// <summary>Try again at the slow cadence for as long as the source is started (the condition is known to be temporary).</summary>
    RetryIndefinitely,
    /// <summary>Do not poll: wait for a device notification, then try again.</summary>
    WaitForDevice,
    /// <summary>Stop trying; the user has to change something.</summary>
    Halt,
}

/// <summary>A classified capture failure: what to tell the user and how to proceed.</summary>
internal readonly record struct CaptureFailure(FailureAction Action, AudioIssue Issue, string Detail, int HResult = 0)
{
    /// <summary>
    /// Classifies an exception thrown while opening a stream or by the capture loop. The HRESULT is examined on any
    /// exception type, because NAudio surfaces WASAPI errors through several of them.
    /// </summary>
    /// <param name="exception">The exception.</param>
    /// <param name="exclusive">Whether exclusive mode was requested.</param>
    /// <param name="whileRunning">True when the stream had been running (as opposed to failing during open).</param>
    public static CaptureFailure FromException(Exception exception, bool exclusive, bool whileRunning)
    {
        if (exception is EndpointUnavailableException unavailable)
            return new CaptureFailure(FailureAction.WaitForDevice, unavailable.Issue, unavailable.Message);

        var hr = exception.HResult;
        var detail = HResults.Format(hr) + ": " + FirstLine(exception.Message);
        switch (hr)
        {
            case HResults.E_ACCESSDENIED:
                return new CaptureFailure(FailureAction.Halt, AudioIssue.PermissionDenied, detail, hr);

            case HResults.AUDCLNT_E_DEVICE_IN_USE:
                // Exclusive request: taking the endpoint later, unasked, would silence other applications by surprise.
                // Shared request: somebody else holds it exclusively and will release it at some point.
                return new CaptureFailure(exclusive && !whileRunning ? FailureAction.Halt : FailureAction.RetryIndefinitely,
                    AudioIssue.DeviceInUseExclusively, detail, hr);

            case HResults.AUDCLNT_E_EXCLUSIVE_MODE_NOT_ALLOWED:
                return new CaptureFailure(FailureAction.Halt, AudioIssue.FormatNotSupported,
                    detail + " (exclusive mode is switched off for this device in the Windows sound settings)", hr);

            case HResults.AUDCLNT_E_UNSUPPORTED_FORMAT:
            case HResults.AUDCLNT_E_BUFDURATION_PERIOD_NOT_EQUAL:
            case HResults.AUDCLNT_E_INVALID_DEVICE_PERIOD:
                // In shared mode the mix format is always accepted, so this means the format is changing under us.
                return new CaptureFailure(exclusive ? FailureAction.Halt : FailureAction.RetryBounded,
                    AudioIssue.FormatNotSupported, detail, hr);

            case HResults.AUDCLNT_E_SERVICE_NOT_RUNNING:
            case HResults.RPC_S_SERVER_UNAVAILABLE:
            case HResults.RPC_S_CALL_FAILED:
            case HResults.RPC_E_DISCONNECTED:
                // The Windows audio service is restarting.
                return new CaptureFailure(FailureAction.RetryIndefinitely, AudioIssue.Unknown, detail, hr);

            case HResults.AUDCLNT_E_DEVICE_INVALIDATED:
            case HResults.AUDCLNT_E_RESOURCES_INVALIDATED:
            case HResults.AUDCLNT_E_ENDPOINT_CREATE_FAILED:
            case HResults.AUDCLNT_E_BUFFER_ERROR:
                // Unplugged, reconfigured, format changed, exclusive-mode override. Not an issue of its own: the next
                // open attempt finds out whether the endpoint is gone (DeviceUnplugged) or simply needs re-opening.
                return new CaptureFailure(FailureAction.RetryBounded, AudioIssue.None, detail, hr);

            case HResults.E_NOTFOUND:
                return new CaptureFailure(FailureAction.WaitForDevice, AudioIssue.DeviceNotFound, detail, hr);

            default:
                return new CaptureFailure(FailureAction.RetryBounded, AudioIssue.Unknown, detail, hr);
        }
    }

    private static string FirstLine(string message)
    {
        var end = message.AsSpan().IndexOfAny('\r', '\n');
        return end < 0 ? message : message[..end];
    }
}
