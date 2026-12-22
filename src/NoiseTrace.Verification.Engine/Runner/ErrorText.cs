using NoiseTrace.Core.Localization;

namespace NoiseTrace.Verification.Engine;

/// <summary>Errors without their messages, which may contain paths and names.</summary>
internal static class ErrorText
{
    private const int DiskFull = unchecked((int)0x80070070);
    private const int HandleDiskFull = unchecked((int)0x80070027);

    /// <summary>Type and code, with the cause behind it when there is one: "SessionStorageException 0x80131500 / IOException 0x80070070".</summary>
    public static string Of(Exception error)
    {
        var parts = new List<string>();
        for (var e = Unwrap(error); e is not null && parts.Count < 3; e = e.InnerException) parts.Add($"{e.GetType().Name} 0x{e.HResult:X8}");
        return string.Join(" / ", parts);
    }

    public static bool IsDiskFull(Exception error) => Chain(error).Any(e => e.HResult is DiskFull or HandleDiskFull);

    /// <summary>What a layperson can make of an error, as far as the kind of error says it.</summary>
    public static (LocalizedText? Cause, LocalizedText? Advice) Explain(Exception error) =>
        IsDiskFull(error) ? (new("verify.why.diskFull"), new("verify.do.freeSpace"))
        : Chain(error).Any(e => e is UnauthorizedAccessException) ? (new("verify.why.noWriteAccess"), new("verify.do.writeAccess"))
        : (null, null);

    private static IEnumerable<Exception> Chain(Exception error)
    {
        for (var e = Unwrap(error); e is not null; e = e.InnerException) yield return e;
    }

    private static Exception Unwrap(Exception e) => e is AggregateException { InnerExceptions.Count: 1 } a ? a.InnerExceptions[0] : e;
}
