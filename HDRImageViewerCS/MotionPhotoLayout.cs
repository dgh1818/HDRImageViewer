using System;
using System.Text;
using System.Text.RegularExpressions;

namespace HDRImageViewerCS
{
    // OpenHarmony trailer: image | video | optional cine data | version | duration | LIVE_size.
    internal static class MotionPhotoLayout
    {
        internal static bool TryParse(byte[] tail, int count, long fileLength, out long offset, out long length)
        {
            offset = length = 0;
            if (tail == null || count < 60 || count > tail.Length || fileLength < count) return false;
            string live = Encoding.ASCII.GetString(tail, count - 20, 20).TrimEnd('\0', ' ');
            string version = Encoding.ASCII.GetString(tail, count - 60, 20).Trim('\0', ' ');
            var sizeMatch = Regex.Match(live, @"^LIVE_(\d+)");
            var versionMatch = Regex.Match(version, @"^[vV]\d+_[fF]\d+(_c)?$");
            if (!sizeMatch.Success || !versionMatch.Success || !long.TryParse(sizeMatch.Groups[1].Value, out long liveSize)) return false;
            long extra = 60;
            if (versionMatch.Groups[1].Success)
            {
                if (count < 64) return false;
                extra += 4 + ((long)tail[count - 64] << 24 | (long)tail[count - 63] << 16 | (long)tail[count - 62] << 8 | tail[count - 61]);
            }
            if (liveSize <= 20 || liveSize >= fileLength - 40) return false;
            long start = fileLength - liveSize - 40, end = fileLength - extra;
            if (start <= 0 || end <= start || end > fileLength || end - start > 512L * 1024 * 1024) return false;
            offset = start;
            length = end - start;
            return true;
        }
    }
}
