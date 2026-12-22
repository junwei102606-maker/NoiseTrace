using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using NoiseTrace.Core;

namespace NoiseTrace.Verification.Packages;

/// <summary>Names that belong to this user and this PC and must not leave it. They are only searched for, never written anywhere.</summary>
public sealed partial record PrivateNames
{
    public IReadOnlyList<string> Users { get; init; } = [];
    public IReadOnlyList<string> Computers { get; init; } = [];
    public IReadOnlyList<string> ProfilePaths { get; init; } = [];
    /// <summary>Wi-Fi names, as far as the app knows any (from the connection with a phone, for example).</summary>
    public IReadOnlyList<string> Networks { get; init; } = [];

    /// <summary>The account with its full name, the profile folder, and all names of the computer.</summary>
    public static PrivateNames FromEnvironment(params IReadOnlyList<string> networks)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new PrivateNames
        {
            Users = Distinct(Environment.UserName, Path.GetFileName(Path.TrimEndingDirectorySeparator(profile)), FullName()),
            Computers = Distinct(Environment.MachineName, HostName(), Environment.GetEnvironmentVariable("COMPUTERNAME"), Environment.UserDomainName),
            ProfilePaths = Distinct(profile), Networks = Distinct([.. networks]),
        };
    }

    private static string[] Distinct(params string?[] values) =>
        [.. values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)];

    private static string? HostName()
    {
        try
        {
            return Dns.GetHostName();
        }
        catch (System.Net.Sockets.SocketException)
        {
            return null;
        }
    }

    /// <summary>"First Last" as Windows shows it. A part of it is often what people sign their notes with.</summary>
    private static string? FullName()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            const int display = 3;
            uint size = 256;
            var buffer = new char[size];
            return GetUserNameExW(display, buffer, ref size) ? new string(buffer, 0, (int)size) : null;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    [LibraryImport("secur32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetUserNameExW(int nameFormat, [Out] char[] buffer, ref uint size);
}

/// <summary>
/// The last net below the list of allowed fields: every text that goes into a package passes it. Known names are replaced, and so is whatever has
/// the shape of an address, a path, a number of a device or a key. Rather too much than too little; the user sees the result before it is written.
/// A nickname in a note cannot be recognised.
/// </summary>
internal sealed partial class PrivacyFilter
{
    private const int Patience = 500; // milliseconds per pattern
    private const string User = "[user]", Computer = "[computer]", Network = "[network]";

    private readonly TextScrubber _names;
    private readonly string[] _longNames;

    /// <param name="names">Of the user and the PC.</param>
    /// <param name="hidden">Further names the user does not want in the package, with what stands there instead.</param>
    public PrivacyFilter(PrivateNames names, IEnumerable<(string Name, string Replacement)> hidden)
    {
        var rules = new List<(string, string)>();
        foreach (var path in names.ProfilePaths)
        {
            var trimmed = Path.TrimEndingDirectorySeparator(path);
            rules.Add((trimmed, "[path]"));
            rules.Add((trimmed.Replace('\\', '/'), "[path]"));
        }
        foreach (var user in names.Users)
        {
            rules.Add((user, User));
            // "Anna Maria Muster" also signs as "Anna" or "Muster".
            foreach (var part in user.Split([' ', '.', ','], StringSplitOptions.RemoveEmptyEntries)) rules.Add((part, User));
        }
        rules.AddRange(names.Computers.Select(c => (c, Computer)));
        rules.AddRange(names.Networks.Select(n => (n, Network)));
        rules.AddRange(hidden);
        _names = new TextScrubber(rules, scrubProfilePaths: true, User);
        _longNames = [.. names.Users.Concat(names.Computers).Concat(names.Networks).Where(n => n.Length >= 5).OrderByDescending(n => n.Length)];
    }

    /// <summary>Text NoiseTrace itself has written.</summary>
    public string Machine(string? text, int maxLength = 400) => Clean(text, maxLength, written: false);

    /// <summary>Text the user has written: also telephone numbers, and names inside of other words.</summary>
    public string Written(string? text, int maxLength = 4000) => Clean(text, maxLength, written: true);

    private string Clean(string? text, int maxLength, bool written)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        if (text.Length > 4 * maxLength) text = text[..(4 * maxLength)];
        text = Plain(text, written);
        try
        {
            // Shapes first: once the name in "name@example.org" is gone, nobody recognises an address any more.
            text = Email().Replace(text, "[e-mail]");
            text = Link().Replace(text, "[link]");
            text = SharePath().Replace(text, "[path]"); // before the others, which would take its beginning for one of their folders
            text = DrivePath().Replace(text, "[path]");
            text = Guid().Replace(text, "[id]");
            text = AccountId().Replace(text, "[id]");
            text = HardwareAddress().Replace(text, "[address]");
            text = InternetAddress6().Replace(text, "[address]");
            text = InternetAddress4().Replace(text, "[address]");
            text = SerialNumber().Replace(text, "[serial number]");
            text = LongHex().Replace(text, "[id]");
            text = SecretKey().Replace(text, "[key]");
            text = (written ? Telephone() : LongNumber()).Replace(text, "[number]");
        }
        catch (RegexMatchTimeoutException)
        {
            return "[removed]"; // what could not be checked is not passed on
        }
        text = _names.Apply(text);
        if (written)
            foreach (var name in _longNames) text = text.Replace(name, name.Contains(' ') ? User : "[name]", StringComparison.OrdinalIgnoreCase);
        return Shorten(text.Trim(), maxLength);
    }

    /// <summary>Control characters and direction marks could make the preview show something else than what is written.</summary>
    private static string Plain(string text, bool lines)
    {
        var result = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormC))
        {
            if (c == '\n' && lines) result.Append('\n');
            else if (c is '\r' && lines || c is >= '\u200B' and <= '\u200F' or >= '\u202A' and <= '\u202E' or >= '\u2060' and <= '\u206F' or '\uFEFF') continue;
            else result.Append(char.IsControl(c) ? ' ' : c);
        }
        return result.ToString();
    }

    private static string Shorten(string text, int length)
    {
        if (text.Length <= length) return text;
        if (char.IsHighSurrogate(text[length - 2])) length--;
        return text[..(length - 1)] + "…";
    }

    private const RegexOptions Loose = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"[\w.+%\-]+@[\w\-]+(?:\.[\w\-]+)+", Loose, Patience)]
    private static partial Regex Email();

    [GeneratedRegex(@"\b(?:https?|ftp|file|wss?)://[^\s""'<>]+|\bwww\.[^\s""'<>]+", Loose, Patience)]
    private static partial Regex Link();

    /// <summary>Folders may contain spaces when the path goes on; the last part also when it ends like a file.</summary>
    [GeneratedRegex(@"(?<![\w])[A-Z]:([\\/])(?:[^\\/""<>|*?\r\n]{1,120}\1)*(?:[^\\/""<>|*?\r\n]{1,120}?\.[A-Z0-9]{2,8}\b|[^\\/\s""'<>|*?,;]*)", Loose, Patience)]
    private static partial Regex DrivePath();

    [GeneratedRegex(@"\\\\[^\s\\/""<>|*?]+(?:[\\/][^\s""<>|*?]*)?", Loose, Patience)]
    private static partial Regex SharePath();

    [GeneratedRegex(@"\{?[0-9A-F]{8}-(?:[0-9A-F]{4}-){3}[0-9A-F]{12}\}?", Loose, Patience)]
    private static partial Regex Guid();

    [GeneratedRegex(@"\bS-1-\d+(?:-\d+){2,}", Loose, Patience)]
    private static partial Regex AccountId();

    [GeneratedRegex(@"(?<![\w:\-])[0-9A-F]{2}([:\-])[0-9A-F]{2}(?:\1[0-9A-F]{2}){4,6}(?![\w])|(?<![\w.])[0-9A-F]{4}\.[0-9A-F]{4}\.[0-9A-F]{4}(?![\w.])", Loose, Patience)]
    private static partial Regex HardwareAddress();

    /// <summary>A time such as 12:34:56 is none.</summary>
    [GeneratedRegex(@"(?<![\w:])(?:(?:[0-9A-F]{1,4}:){7}[0-9A-F]{1,4}|(?:[0-9A-F]{1,4}(?::[0-9A-F]{1,4}){0,6})?::(?:[0-9A-F]{1,4}(?::[0-9A-F]{1,4}){0,6})?)(?:%\w+)?(?![\w:])", Loose, Patience)]
    private static partial Regex InternetAddress6();

    [GeneratedRegex(@"(?<![\w.])(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)(?::\d{1,5})?(?![\w]|\.\d)", Loose, Patience)]
    private static partial Regex InternetAddress4();

    [GeneratedRegex(@"(?:(?<![\w])(?:S/?N|serial(?:\s*(?:no\.?|number|nr\.?|#))?)|序列号|产品编号|SN码)\s*(?:is|是|为)?\s*[:：#=]?\s*(?=[A-Z\-]*\d)[A-Z0-9][A-Z0-9\-]{4,}", Loose, Patience)]
    private static partial Regex SerialNumber();

    [GeneratedRegex(@"(?<![\w])(?=[A-F]*\d)(?=\d*[A-F])[0-9A-F]{12,}(?![\w])", Loose, Patience)]
    private static partial Regex LongHex();

    /// <summary>Keys and tokens: long, without a space, with small and capital letters and digits.</summary>
    [GeneratedRegex(@"(?<![\w+/=\-])(?=[^\s\d]{0,64}\d)(?=[^\sa-z]{0,64}[a-z])(?=[^\sA-Z]{0,64}[A-Z])[A-Za-z0-9+/_\-]{20,}={0,2}(?![\w])", RegexOptions.CultureInvariant, Patience)]
    private static partial Regex SecretKey();

    /// <summary>In texts of the program only what cannot be a list of values such as sample rates.</summary>
    [GeneratedRegex(@"(?<![\w.,])\d{9,}(?![\w])|(?<![\w])\+\d(?:[ \-/()]{0,3}\d){8,}(?![\w])", Loose, Patience)]
    private static partial Regex LongNumber();

    [GeneratedRegex(@"(?<![\w.,])\+?\(?\d(?:[ \-/()]{0,3}\d){8,}(?![\w])", Loose, Patience)]
    private static partial Regex Telephone();
}
