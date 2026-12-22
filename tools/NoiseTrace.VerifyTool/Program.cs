using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using NoiseTrace.VerifyTool;

var windowsLanguage = CultureInfo.CurrentUICulture;
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
try
{
    Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
}
catch (IOException) { } // no console at all

var tool = new Tool(Console.Out, Console.Error, AppContext.BaseDirectory, windowsLanguage, TimeProvider.System);
var code = await tool.RunAsync(args);
// After files were dropped onto the program the window would vanish together with everything it says.
if (!tool.IsQuiet && !Console.IsInputRedirected && !Console.IsOutputRedirected && OwnWindow.IsMine())
{
    Console.WriteLine();
    Console.Write(tool.Text.Get("tool.pressEnter"));
    Console.ReadLine();
}
return (int)code;

internal static partial class OwnWindow
{
    /// <summary>Whether Windows opened the console window for this program alone, and not for a shell that stays.</summary>
    public static bool IsMine() => OperatingSystem.IsWindows() && GetConsoleProcessList(new uint[2], 2) == 1;

    [LibraryImport("kernel32.dll")]
    private static partial uint GetConsoleProcessList([Out] uint[] processes, uint count);
}
