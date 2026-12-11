using System;
using System.IO;
using System.Linq;
using System.Text;
using HDRImageViewerCS;

static class Program
{
    static byte[] Tag(string value) => Encoding.ASCII.GetBytes(value.PadRight(20, ' '));
    static byte[] Build(string version, int videoLength, int cineLength = 0, string sizeOverride = null)
    {
        var image = Enumerable.Repeat((byte)0x11, 100).ToArray();
        var video = Enumerable.Repeat((byte)0x22, videoLength).ToArray();
        bool cine = version.EndsWith("_c", StringComparison.Ordinal);
        var extra = cine ? Enumerable.Repeat((byte)0x33, cineLength).Concat(new byte[] {
            (byte)(cineLength >> 24), (byte)(cineLength >> 16), (byte)(cineLength >> 8), (byte)cineLength }).ToArray() : Array.Empty<byte>();
        string live = sizeOverride ?? (videoLength + extra.Length + 20).ToString();
        return image.Concat(video).Concat(extra).Concat(Tag(version)).Concat(Tag("0:600")).Concat(Tag("LIVE_" + live)).ToArray();
    }

    static void Expect(bool value, string name)
    {
        if (!value) throw new Exception("FAILED: " + name);
        Console.WriteLine("PASS: " + name);
    }

    static void Main()
    {
        foreach (var test in new[] { (version: "v3_f12", cine: 0), (version: "v3_f12_c", cine: 10) })
        {
            var bytes = Build(test.version, 300, test.cine);
            Expect(MotionPhotoLayout.TryParse(bytes, bytes.Length, bytes.Length, out var start, out var length), test.version + " detected");
            Expect(start == 100 && length == 300 && bytes.Skip((int)start).Take((int)length).All(b => b == 0x22), test.version + " extracts exactly the video");
        }
        var badSize = Build("v3_f12", 300, sizeOverride: "9999999");
        Expect(!MotionPhotoLayout.TryParse(badSize, badSize.Length, badSize.Length, out _, out _), "out-of-bounds trailer rejected");
        var badVersion = Build("invalid", 300);
        Expect(!MotionPhotoLayout.TryParse(badVersion, badVersion.Length, badVersion.Length, out _, out _), "invalid version rejected");
        Expect(!MotionPhotoLayout.TryParse(new byte[59], 59, 59, out _, out _), "short trailer rejected");
    }
}
