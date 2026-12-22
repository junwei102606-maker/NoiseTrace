using System.Runtime.CompilerServices;
using System.Runtime.Versioning;

[assembly: SupportedOSPlatform("windows")]
[assembly: InternalsVisibleTo("NoiseTrace.Audio.Tests")]
[assembly: InternalsVisibleTo("micprobe")] // tools/NoiseTrace.MicProbe: loopback verification
