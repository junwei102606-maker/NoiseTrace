using System.Net;
using System.Net.Sockets;
using System.Text;
using NoiseTrace.Audio;
using NoiseTrace.Audio.Wasapi;

namespace NoiseTrace.Audio.Tests;

/// <summary>NoiseTrace makes no network connections. Windows would, for files that only point to sound somewhere else.</summary>
public sealed class NetworkFileTests
{
    [Theory]
    [InlineData("list.m3u8", "#EXTM3U\n#EXT-X-TARGETDURATION:10\n#EXT-X-MEDIA-SEQUENCE:0\n#EXTINF:10,\n{0}/a.ts\n#EXTINF:10,\n{0}/b.ts\n#EXT-X-ENDLIST\n")]
    [InlineData("master.m3u8", "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=128000,CODECS=\"mp4a.40.2\"\n{0}/v.m3u8\n")]
    [InlineData("disguised.mp3", "#EXTM3U\n#EXT-X-TARGETDURATION:10\n#EXTINF:10,\n{0}/a.ts\n#EXT-X-ENDLIST\n")]
    [InlineData("list.m3u", "#EXTM3U\n#EXTINF:10,\n{0}/a.mp3\n")]
    [InlineData("list.asx", "<asx version=\"3.0\"><entry><ref href=\"{0}/a.wma\"/></entry></asx>")]
    [InlineData("list.wax", "<asx version=\"3.0\"><entry><ref href=\"{0}/a.wma\"/></entry></asx>")]
    [InlineData("list.wma", "[Reference]\r\nRef1={0}/a.wma\r\n")]
    [InlineData("stream.mpd", "<?xml version=\"1.0\"?><MPD xmlns=\"urn:mpeg:dash:schema:mpd:2011\" type=\"static\" mediaPresentationDuration=\"PT10S\" profiles=\"urn:mpeg:dash:profile:isoff-on-demand:2011\"><Period><AdaptationSet mimeType=\"audio/mp4\"><Representation id=\"1\" codecs=\"mp4a.40.2\" bandwidth=\"128000\"><BaseURL>{0}/a.mp4</BaseURL><SegmentBase indexRange=\"0-100\"/></Representation></AdaptationSet></Period></MPD>")]
    [InlineData("session.sdp", "v=0\r\no=- 0 0 IN IP4 127.0.0.1\r\ns=x\r\nc=IN IP4 127.0.0.1\r\nt=0 0\r\na=control:{0}\r\nm=audio 5004 RTP/AVP 0\r\n")]
    public void A_file_that_points_elsewhere_is_not_followed(string name, string content)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var folder = Directory.CreateTempSubdirectory("noisetrace-network-").FullName;
        try
        {
            var path = Path.Combine(folder, name);
            File.WriteAllText(path, content.Replace("{0}", $"http://{listener.LocalEndpoint}", StringComparison.Ordinal), new UTF8Encoding(false));
            Exception? problem = null;
            var reading = Task.Run(() =>
            {
                try
                {
                    using var reader = new WindowsMediaDecoder().Open(path);
                    reader.Read(new float[4096 * reader.Info.Channels]);
                }
                catch (Exception e) { problem = e; }
            }, TestContext.Current.CancellationToken);
            var connected = false;
            for (var i = 0; i < 100 && !connected && !(reading.IsCompleted && i > 10); i++)
            {
                connected = listener.Pending();
                Thread.Sleep(20);
            }
            Assert.False(connected, "a connection was opened");
            Assert.True(reading.IsCompleted, "still reading");
            Assert.IsType<MediaFileException>(problem);
        }
        finally
        {
            listener.Stop();
            Directory.Delete(folder, true);
        }
    }
}
