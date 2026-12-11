using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Windows.Storage;

namespace HDRImageViewerCS
{
    internal sealed class MotionPhoto
    {
        public StorageFile File;
        public long Offset;
        public long Length;
        public bool Embedded;
    }

    internal static class MotionPhotoService
    {
        // Layout follows immich_ohos metadata.service.ts and MovingPhotoFileUtils.
        public static async Task<MotionPhoto> FindAsync(StorageFile photo)
        {
            using (var stream = await photo.OpenStreamForReadAsync())
            {
                long length = stream.Length;
                int tailSize = (int)Math.Min(length, 2 * 1024 * 1024);
                var tail = new byte[tailSize];
                stream.Seek(-tailSize, SeekOrigin.End);
                int count = 0;
                while (count < tail.Length) { int n = await stream.ReadAsync(tail, count, tail.Length - count); if (n == 0) break; count += n; }
                if (MotionPhotoLayout.TryParse(tail, count, length, out long start, out long videoLength))
                    return new MotionPhoto { File = photo, Offset = start, Length = videoLength, Embedded = true };
                string text = Encoding.ASCII.GetString(tail, 0, count);
                if (text.Contains("MovingPhotoMeta") || text.Contains("XtStyle"))
                {
                    var folder = await photo.GetParentAsync();
                    if (folder != null)
                    {
                        var item = await folder.TryGetItemAsync(Path.GetFileNameWithoutExtension(photo.Name) + ".mp4");
                        if (item is StorageFile video) return new MotionPhoto { File = video };
                    }
                }
            }
            return null;
        }

        public static async Task<StorageFile> MaterializeAsync(MotionPhoto motion)
        {
            if (!motion.Embedded) return motion.File;
            var output = await ApplicationData.Current.TemporaryFolder.CreateFileAsync("motion-" + Guid.NewGuid().ToString("N") + ".mp4");
            try
            {
                using (var input = await motion.File.OpenStreamForReadAsync())
                using (var dest = await output.OpenStreamForWriteAsync())
                {
                    input.Seek(motion.Offset, SeekOrigin.Begin);
                    byte[] buffer = new byte[128 * 1024];
                    long remaining = motion.Length;
                    while (remaining > 0)
                    {
                        int read = await input.ReadAsync(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                        if (read == 0) throw new EndOfStreamException();
                        await dest.WriteAsync(buffer, 0, read);
                        remaining -= read;
                    }
                }
                return output;
            }
            catch { await output.DeleteAsync(); throw; }
        }
    }
}
