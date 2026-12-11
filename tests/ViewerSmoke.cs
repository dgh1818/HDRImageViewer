using System;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.UI.Xaml;

namespace HDRImageViewerCS
{
    public sealed partial class DXViewerPage
    {
        private async Task RunViewerSmokeAsync()
        {
            var report = new StringBuilder();
            try
            {
                System.IO.File.AppendAllText(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "viewer-stages.txt"), "Smoke started\n");
                await Task.Delay(500); // Let the test window and its swap chain initialize.
                foreach (var sample in new[] {
                    (name: "pq.avif", transfer: 16u, depth: 10u), (name: "hlg.avif", transfer: 18u, depth: 10u),
                    (name: "pq.png", transfer: 16u, depth: 16u), (name: "hlg.png", transfer: 18u, depth: 16u) })
                {
                    var file = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Smoke/" + sample.name));
                    var timer = Stopwatch.StartNew();
                    System.IO.File.AppendAllText(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "viewer-stages.txt"), "Loading " + sample.name + "\n");
                    await LoadImageAsync(file);
                    timer.Stop();
                    if (!isImageValid || imageInfo.sourceTransfer != sample.transfer || imageInfo.bitsPerChannel != sample.depth)
                        throw new Exception(sample.name + " failed: valid=" + isImageValid + ", transfer=" + imageInfo.sourceTransfer +
                            ", bits=" + imageInfo.bitsPerChannel + "; " + DetailsStatus.Text);
                    var bins = renderer.GetHistogram();
                    if (bins.Length != 576 || bins.Sum() <= 0) throw new Exception(sample.name + " histogram is empty");
                    if (sample.name.EndsWith(".avif")) using (var stream = await file.OpenReadAsync())
                    {
                        var thumbnail = await Task.Run(() => DXRenderer.HeifThumbnailProvider.Decode(stream, 160));
                        if (thumbnail.Length <= 8) throw new Exception(sample.name + " thumbnail failed");
                    }
                    report.AppendLine("PASS " + sample.name + " " + sample.depth + "-bit HDR and histogram; load " + timer.ElapsedMilliseconds + " ms");
                }

                System.IO.File.AppendAllText(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "viewer-stages.txt"), "Loading sample.heic\n");
                var heic = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Smoke/sample.heic"));
                await LoadImageAsync(heic);
                System.IO.File.AppendAllText(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "viewer-stages.txt"), "Loaded sample.heic; checking histogram\n");
                if (!isImageValid || !imageInfo.isHeif || imageInfo.bitsPerChannel != 8 || renderer.GetHistogram().Sum() <= 0)
                    throw new Exception("HEIC image or histogram failed: " + DetailsStatus.Text);
                using (var stream = await heic.OpenReadAsync())
                    if ((await Task.Run(() => DXRenderer.HeifThumbnailProvider.Decode(stream, 160))).Length <= 8)
                        throw new Exception("HEIC thumbnail failed");
                System.IO.File.AppendAllText(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "viewer-stages.txt"), "HEIC passed\n");
                report.AppendLine("PASS HEIC decoded with bundled HEVC library and thumbnail");

                var exifFile = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Smoke/metadata-exif.jpg"));
                var details = await PhotoDetailsService.ReadAsync(exifFile);
                if (details.Fields.FirstOrDefault(f => f.Key == "拍摄时间").Value != "2024:05:06 07:08:09" ||
                    !details.Latitude.HasValue || !details.Longitude.HasValue ||
                    Math.Abs(details.Latitude.Value - 31.2304) > 0.00001 || Math.Abs(details.Longitude.Value - 121.4737) > 0.00001)
                    throw new Exception("EXIF time or GPS was not read");
                report.AppendLine("PASS EXIF capture time and GPS coordinates");

                var video = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Smoke/split.mp4"));
                await LoadImageAsync(video);
                if (!showingVideo || motionSource?.CurrentVideoStream == null)
                    throw new Exception("HDR video source failed: " + DetailsStatus.Text);
                bool videoPlaying = await WaitForSmokePlaybackAsync();
                if (!videoPlaying || !motionSource.CurrentVideoStream.HasHdrMetadata)
                    throw new Exception("HDR video metadata or playback failed: " + DetailsStatus.Text);
                report.AppendLine("PASS video source " + motionSource.CurrentVideoStream.CodecName +
                    ", bits=" + motionSource.CurrentVideoStream.BitsPerSample +
                    ", hdrMetadata=" + motionSource.CurrentVideoStream.HasHdrMetadata +
                    ", hdrActive=" + motionSource.CurrentVideoStream.IsHdrActive +
                    ", playback=" + MotionPlayer.MediaPlayer.PlaybackSession.PlaybackState);

                foreach (var sample in new[] { (name: "embedded.jpg", embedded: true), (name: "split.jpg", embedded: false) })
                {
                    var file = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Smoke/" + sample.name));
                    await LoadImageAsync(file);
                    currentMotion = await MotionPhotoService.FindAsync(file);
                    if (currentMotion == null || currentMotion.Embedded != sample.embedded)
                        throw new Exception(sample.name + " motion payload was not detected");
                    MotionButton_Click(null, null);
                    bool playing = false;
                    for (int i = 0; i < 40; i++)
                    {
                        await Task.Delay(100);
                        if (MotionFrame.Visibility == Visibility.Visible &&
                            MotionPlayer.MediaPlayer.PlaybackSession.PlaybackState == MediaPlaybackState.Playing)
                        { playing = true; break; }
                    }
                    if (!playing) throw new Exception(sample.name + " playback did not start: " + DetailsStatus.Text);
                    report.AppendLine("PASS " + sample.name + " motion detected and playback started");
                    StopMotion();
                }

                await HandleActivationAsync(new DXViewerLaunchArgs { initialFile = heic });
                if (!isImageValid || currentPhoto?.Path != heic.Path)
                    throw new Exception("An existing viewer did not accept a later file activation");
                report.AppendLine("PASS existing viewer accepted another file");

                // The driver uses the shell's file activation API. The app may
                // create another window because it supports multiple instances.
                string activationPath = System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "viewer-activation.txt");
                System.IO.File.WriteAllText(activationPath, "");
                System.IO.File.AppendAllText(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "viewer-stages.txt"), "Waiting for file activation\n");
                bool activated = false;
                for (int i = 0; i < 100; i++)
                {
                    try { if (System.IO.File.ReadAllText(activationPath) == "PASS") { activated = true; break; } }
                    catch (System.IO.IOException) { }
                    await Task.Delay(100);
                }
                if (!activated) throw new Exception("Shell file activation did not open the requested photo");
                report.AppendLine("PASS shell file activation opened the requested photo");
            }
            catch (Exception ex) { report.AppendLine("FAIL " + ex); }
            finally
            {
                var output = await ApplicationData.Current.LocalFolder.CreateFileAsync("viewer-smoke.txt", CreationCollisionOption.ReplaceExisting);
                await FileIO.WriteTextAsync(output, report.ToString());
                Application.Current.Exit();
            }
        }

        private async Task<bool> WaitForSmokePlaybackAsync()
        {
            for (int i = 0; i < 40; i++)
            {
                if (MotionPlayer.MediaPlayer.PlaybackSession.PlaybackState == MediaPlaybackState.Playing) return true;
                await Task.Delay(100);
            }
            return false;
        }
    }
}
