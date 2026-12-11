using FFmpegInteropX;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.AccessCache;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Shapes;

namespace HDRImageViewerCS
{
    public sealed partial class DXViewerPage
    {
        private static readonly HashSet<string> VideoExtensions = new HashSet<string> { ".mp4", ".mov", ".mkv", ".m4v" };
        private readonly Dictionary<string, Task<ImageSource>> thumbnails = new Dictionary<string, Task<ImageSource>>(StringComparer.OrdinalIgnoreCase);
        private readonly LinkedList<string> thumbnailOrder = new LinkedList<string>();
        private static readonly SemaphoreSlim ThumbnailGate = new SemaphoreSlim(2);
        private bool showingVideo;
        private bool stillZoomActive;
        private float motionZoomFactor = 1.0f;

        private async Task<ImageSource> ThumbnailAsync(StorageFile file)
        {
            string key = file.Path;
            if (thumbnails.TryGetValue(key, out var existing)) return await existing;
            var task = ReadThumbnailAsync(file);
            thumbnails[key] = task;
            thumbnailOrder.AddLast(key);
            while (thumbnailOrder.Count > 64)
            {
                string oldest = thumbnailOrder.First.Value;
                thumbnailOrder.RemoveFirst();
                thumbnails.Remove(oldest);
            }
            return await task;
        }

        private static async Task<ImageSource> ReadThumbnailAsync(StorageFile file)
        {
            await ThumbnailGate.WaitAsync();
            try
            {
                var mode = VideoExtensions.Contains(file.FileType.ToLowerInvariant()) ? ThumbnailMode.VideosView : ThumbnailMode.PicturesView;
                try
                {
                    using (var thumbnail = await file.GetThumbnailAsync(mode, 160, ThumbnailOptions.UseCurrentScale))
                    {
                        if (thumbnail != null && thumbnail.Size > 0)
                        {
                            var image = new BitmapImage { DecodePixelWidth = 160 };
                            await image.SetSourceAsync(thumbnail);
                            return image;
                        }
                    }
                }
                catch (Exception) { }
                string extension = file.FileType.ToLowerInvariant();
                if (extension == ".heic" || extension == ".heif" || extension == ".avif")
                {
                    using (var input = await file.OpenReadAsync())
                    {
                        byte[] pixels = await Task.Run(() => DXRenderer.HeifThumbnailProvider.Decode(input, 160));
                        if (pixels.Length < 8) return null;
                        int width = BitConverter.ToInt32(pixels, 0), height = BitConverter.ToInt32(pixels, 4);
                        if (width < 1 || height < 1 || width > 160 || height > 160 || pixels.Length != 8 + width * height * 4) return null;
                        var bitmap = new WriteableBitmap(width, height);
                        using (var output = bitmap.PixelBuffer.AsStream()) output.Write(pixels, 8, pixels.Length - 8);
                        bitmap.Invalidate();
                        return bitmap;
                    }
                }
                if (VideoExtensions.Contains(extension))
                {
                    using (var input = await file.OpenReadAsync())
                    using (var grabber = await FrameGrabber.CreateFromStreamAsync(input))
                    using (var output = new Windows.Storage.Streams.InMemoryRandomAccessStream())
                    {
                        grabber.DecodePixelWidth = 160;
                        var frame = await grabber.ExtractVideoFrameAsync(TimeSpan.Zero);
                        if (frame == null) return null;
                        await frame.EncodeAsJpegAsync(output);
                        output.Seek(0);
                        var bitmap = new BitmapImage { DecodePixelWidth = 160 };
                        await bitmap.SetSourceAsync(output);
                        return bitmap;
                    }
                }
                return null;
            }
            catch (Exception) { return null; }
            finally { ThumbnailGate.Release(); }
        }

        private async void Filmstrip_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs e)
        {
            var container = e.ItemContainer;
            var item = e.Item as FilmstripItem;
            var root = container.ContentTemplateRoot as FrameworkElement;
            var image = root?.FindName("PreviewThumbnail") as Image;
            if (image == null) return;
            image.Source = null;
            if (e.InRecycleQueue || item == null) return;
            var bitmap = await ThumbnailAsync(item.File);
            if (ReferenceEquals(container.Content, item)) image.Source = bitmap;
        }

        private async Task PrefetchThumbnailsAsync(int index, int generation)
        {
            // Prefetch near the current image, not the whole directory.
            for (int distance = 0; distance <= 8; distance++)
            {
                foreach (int i in distance == 0 ? new[] { index } : new[] { index + distance, index - distance })
                {
                    if (generation != photoGeneration) return;
                    if (i < 0 || i >= filmstripItems.Count) continue;
                    var item = filmstripItems[i];
                    var bitmap = await ThumbnailAsync(item.File);
                    if (generation != photoGeneration) return;
                    var container = Filmstrip.ContainerFromItem(item) as ListViewItem;
                    var root = container?.ContentTemplateRoot as FrameworkElement;
                    var image = root?.FindName("PreviewThumbnail") as Image;
                    if (image != null && ReferenceEquals(container.Content, item)) image.Source = bitmap;
                }
            }
        }

        private async void Filmstrip_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (updatingFilmstrip || !(Filmstrip.SelectedItem is FilmstripItem item)) return;
            if (currentPhoto != null && item.File.Path.Equals(currentPhoto.Path, StringComparison.OrdinalIgnoreCase)) return;
            try { await LoadImageAsync(item.File); }
            catch (Exception ex) { DetailsStatus.Text = "打开失败: " + ex.Message; }
        }

        private async Task LoadPhotoDetailsAsync(StorageFile file, int generation)
        {
            try
            {
                var details = await PhotoDetailsService.ReadAsync(file);
                if (generation != photoGeneration) return;
                ExifFields.Children.Clear();
                foreach (var field in details.Fields)
                {
                    var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(74) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    var label = new TextBlock { Text = field.Key, Foreground = new SolidColorBrush(Color.FromArgb(255, 143, 151, 163)), FontSize = 12 };
                    var value = new TextBlock { Text = field.Value, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
                    Grid.SetColumn(value, 1);
                    row.Children.Add(label); row.Children.Add(value); ExifFields.Children.Add(row);
                }
                DetailsStatus.Text = "";
                if (details.Latitude.HasValue && details.Longitude.HasValue)
                {
                    string key = PhotoDetailsService.GetApiKey();
                    if (string.IsNullOrWhiteSpace(key)) { LocationText.Text = "配置 Petal Maps API key 后可显示地点"; return; }
                    LocationText.Text = "正在查询地点…";
                    try
                    {
                        var location = await PhotoDetailsService.ReverseGeocodeAsync(details.Latitude.Value, details.Longitude.Value, key);
                        if (generation == photoGeneration) LocationText.Text = string.IsNullOrWhiteSpace(location) ? "未找到地点" : "地点  " + location;
                    }
                    catch (Exception ex) { if (generation == photoGeneration) LocationText.Text = "地点查询失败: " + ex.Message; }
                }
            }
            catch (Exception ex) { if (generation == photoGeneration) DetailsStatus.Text = "无法读取照片信息: " + ex.Message; }
        }

        private async void MapSettings_Click(object sender, RoutedEventArgs e)
        {
            var input = new PasswordBox { PlaceholderText = PhotoDetailsService.GetApiKey() == null ? "输入 Petal Maps API key" : "输入新密钥；留空删除已保存的密钥" };
            var content = new StackPanel { Spacing = 12 };
            content.Children.Add(new TextBlock { Text = "密钥保存在 Windows 凭据管理器。配置后，包含 GPS 信息的照片会将坐标发送至 Petal Maps 查询地点。", TextWrapping = TextWrapping.Wrap });
            content.Children.Add(input);
            var dialog = new ContentDialog { Title = "Petal Maps 逆地理编码", Content = content, PrimaryButtonText = "保存", CloseButtonText = "取消" };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                try
                {
                    PhotoDetailsService.SaveApiKey(input.Password);
                    if (currentPhoto != null && !showingVideo) _ = LoadPhotoDetailsAsync(currentPhoto, photoGeneration);
                }
                catch (Exception ex) { LocationText.Text = "保存密钥失败: " + ex.Message; }
            }
        }

        private async void OpenFolderButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
                picker.FileTypeFilter.Add("*");
                var folder = await picker.PickSingleFolderAsync();
                if (folder == null) return;
                StorageApplicationPermissions.FutureAccessList.AddOrReplace("viewer-folder", folder);
                var files = await folder.GetFilesAsync();
                var first = files.Where(f => _allowedImageExtensions.Contains(f.FileType.ToLowerInvariant()))
                    .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                if (first == null) { DetailsStatus.Text = "文件夹中没有支持的照片或视频"; return; }
                _currentFolder = null;
                await LoadImageAsync(first);
            }
            catch (Exception ex) { DetailsStatus.Text = "无法打开文件夹: " + ex.Message; }
        }

        private async Task DetectMotionAsync(StorageFile file, int generation)
        {
            try
            {
                var motion = await MotionPhotoService.FindAsync(file);
                if (generation != photoGeneration) return;
                currentMotion = motion;
                MotionButton.Visibility = motion == null ? Visibility.Collapsed : Visibility.Visible;
                ExternalVideoButton.Visibility = motion == null ? Visibility.Collapsed : Visibility.Visible;
            }
            catch (Exception) { }
        }

        private async void MotionButton_Click(object sender, RoutedEventArgs e)
        {
            if (currentMotion == null) return;
            if (MotionFrame.Visibility == Visibility.Visible) { StopMotion(); return; }
            var requestedMotion = currentMotion;
            int generation = ++motionGeneration;
            int photo = photoGeneration;
            Windows.Storage.Streams.IRandomAccessStream pendingStream = null;
            FFmpegMediaSource pendingSource = null;
            StorageFile pendingTemp = null;
            MotionButton.IsEnabled = false;
            try
            {
                // Match the fitted still before zooming both layers by the same amount.
                renderer.FitImageToWindow(false);
                UpdateMotionFrame();
                var playable = await MotionPhotoService.MaterializeAsync(requestedMotion);
                if (requestedMotion.Embedded) pendingTemp = playable;
                if (generation != motionGeneration || photo != photoGeneration) return;
                pendingStream = await playable.OpenReadAsync();
                pendingSource = await FFmpegMediaSource.CreateFromStreamAsync(pendingStream);
                if (generation != motionGeneration || photo != photoGeneration) return;
                motionTempFile = pendingTemp; pendingTemp = null;
                motionStream = pendingStream; pendingStream = null;
                motionSource = pendingSource; pendingSource = null;
                MotionPlayer.AreTransportControlsEnabled = false;
                MotionFrame.IsHitTestVisible = false;
                MotionPlayer.MediaPlayer.Source = motionSource.CreateMediaPlaybackItem();
                if (!await AnimateStillAsync(generation, photo, 220)) return;
                MotionFrame.Visibility = Visibility.Visible;
                MotionPlayer.MediaPlayer.Play();
                MotionButton.Content = "■  停止动态";
            }
            catch (Exception ex) { if (generation == motionGeneration) { StopMotion(); DetailsStatus.Text = "动态照片播放失败: " + ex.Message; } }
            finally
            {
                pendingSource?.Dispose();
                pendingStream?.Dispose();
                if (pendingTemp != null) _ = DeleteTempAsync(pendingTemp);
                MotionButton.IsEnabled = true;
            }
        }

        private async Task LoadVideoAsync(StorageFile file, int generation)
        {
            showingVideo = true;
            isImageValid = false;
            ExportImageButton.IsEnabled = false;
            ExposureAdjustSlider.IsEnabled = false;
            RenderEffectCombo.IsEnabled = false;
            ImageACKind.Text = "视频";
            ImageTransfer.Text = "HDR 视频：根据内容和显示器自动输出";
            ImageHasProfile.Text = ImageBitDepth.Text = ImageIsFloat.Text = ImageGainmapType.Text = ImageMaxCLL.Text = "";
            DetailsStatus.Text = "正在打开视频…";
            ExternalVideoButton.Visibility = Visibility.Visible;
            try
            {
                motionStream = await file.OpenReadAsync();
                motionSource = await FFmpegMediaSource.CreateFromStreamAsync(motionStream);
                if (generation != photoGeneration) { StopMotion(); return; }
                UpdateMotionFrame();
                MotionFrame.IsHitTestVisible = true;
                MotionPlayer.AreTransportControlsEnabled = true;
                MotionPlayer.MediaPlayer.Source = motionSource.CreateMediaPlaybackItem();
                MotionFrame.Visibility = Visibility.Visible;
                MotionPlayer.MediaPlayer.Play();
                DetailsStatus.Text = "";
                SetWindowTitle(file.Name);
                _ = LoadPhotoDetailsAsync(file, generation);
            }
            catch (Exception ex) { DetailsStatus.Text = "视频播放失败: " + ex.Message; StopMotion(); showingVideo = true; }
        }

        private async void ExternalVideoButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                StorageFile file = showingVideo ? currentPhoto : currentMotion == null ? null : await MotionPhotoService.MaterializeAsync(currentMotion);
                if (file != null) await Launcher.LaunchFileAsync(file, new LauncherOptions { DisplayApplicationPicker = true });
            }
            catch (Exception ex) { DetailsStatus.Text = "无法打开外部应用: " + ex.Message; }
        }

        private async void MotionPlayer_MediaEnded(MediaPlayer sender, object args)
        {
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => { if (!showingVideo) StopMotion(); });
        }

        private async void MotionPlayer_MediaOpened(MediaPlayer sender, object args)
        {
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (!showingVideo || motionSource?.CurrentVideoStream == null) return;
                var video = motionSource.CurrentVideoStream;
                ImageTransfer.Text = video.HasHdrMetadata
                    ? (video.IsHdrActive ? "视频 HDR: 已启用" : "视频 HDR: 检测到元数据，输出取决于显示器")
                    : "视频色彩: SDR 或无 HDR 元数据";
            });
        }

        private async void MotionPlayer_MediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
        {
            await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => { bool wasVideo = showingVideo; DetailsStatus.Text = "视频播放失败: " + args.ErrorMessage; StopMotion(); showingVideo = wasVideo; });
        }

        private void StopMotion()
        {
            motionGeneration++;
            MotionPlayer.MediaPlayer?.Pause();
            MotionPlayer.MediaPlayer.Source = null;
            motionSource?.Dispose(); motionSource = null;
            motionStream?.Dispose(); motionStream = null;
            if (motionTempFile != null) { _ = DeleteTempAsync(motionTempFile); motionTempFile = null; }
            MotionFrame.Visibility = Visibility.Collapsed;
            MotionButton.Content = "▶  动态照片";
            if (stillZoomActive)
            {
                stillZoomActive = false;
                motionZoomFactor = 1.0f;
                if (isImageValid) renderer.SetMotionZoom(1.0f);
            }
            showingVideo = false;
        }

        private static async Task DeleteTempAsync(StorageFile file) { try { await file.DeleteAsync(); } catch (Exception) { } }

        private async Task<bool> AnimateStillAsync(int generation, int photo, int milliseconds)
        {
            stillZoomActive = true;
            var timer = Stopwatch.StartNew();
            while (generation == motionGeneration && photo == photoGeneration)
            {
                double progress = Math.Min(1.0, timer.Elapsed.TotalMilliseconds / milliseconds);
                double eased = 1.0 - Math.Pow(1.0 - progress, 3);
                motionZoomFactor = (float)(1.0 + 0.1 * eased);
                renderer.SetMotionZoom(motionZoomFactor);
                if (progress >= 1.0) return true;
                await Task.Delay(16);
            }
            return false;
        }

        private void UpdateMotionFrame()
        {
            double w = ImageViewport.ActualWidth, h = ImageViewport.ActualHeight;
            if (w <= 0 || h <= 0) return;
            if (!showingVideo && imageInfo.pixelSize.Width > 0 && imageInfo.pixelSize.Height > 0)
            {
                double fit = Math.Min(1, Math.Min(w / imageInfo.pixelSize.Width, h / imageInfo.pixelSize.Height));
                w = imageInfo.pixelSize.Width * fit; h = imageInfo.pixelSize.Height * fit;
            }
            MotionFrame.Width = w; MotionFrame.Height = h;
            MotionFrame.Clip = new RectangleGeometry { Rect = new Rect(0, 0, w, h) };
            MotionScale.ScaleX = MotionScale.ScaleY = showingVideo ? 1 : 1.1;
        }

        private void ImageViewport_SizeChanged(object sender, SizeChangedEventArgs e) { UpdateMotionFrame(); }
        private void ToggleDetails_Click(object sender, RoutedEventArgs e) { ControlsPanel.Visibility = ControlsPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; }
        private void FullscreenButton_Click(object sender, RoutedEventArgs e) { SetUIFullscreen(!Windows.UI.ViewManagement.ApplicationView.GetForCurrentView().IsFullScreenMode); }

        private async Task AnalyzeImageAsync(int generation)
        {
            // Yield a frame before optional analysis so activation is not delayed by it.
            await Task.Delay(500);
            if (generation != photoGeneration || showingVideo) return;
            try
            {
                imageCLL = renderer.AnalyzeImage();
                if (imageCLL.maxNits255 >= 0)
                    ImageMaxCLL.Text = UIStrings.LABEL_MAXCLL + Math.Min(imageCLL.maxNits255, Hdr10MaxNits).ToString("N1") + UIStrings.LABEL_LUMINANCE_NITS;
                UpdateRenderOptions();
                histogram = renderer.GetHistogram();
                HistogramKind.Text = imageInfo.imageKind == Windows.Graphics.Display.AdvancedColorKind.HighDynamicRange ? "原图 HDR" : "原图 SDR";
                DrawHistogram();
            }
            catch (Exception) { HistogramCaption.Text = "此格式暂时无法计算直方图"; }
        }

        private void HistogramCanvas_SizeChanged(object sender, SizeChangedEventArgs e) { DrawHistogram(); }

        private void DrawHistogram()
        {
            if (HistogramCanvas == null) return;
            HistogramCanvas.Children.Clear();
            const int bins = HistogramGeometry.Bins;
            if (histogram == null || histogram.Length != bins * 2 * 3 || HistogramCanvas.ActualWidth <= 0) return;
            double w = HistogramCanvas.ActualWidth, h = HistogramCanvas.ActualHeight;
            float peak = histogram.Max();
            if (peak <= 0) return;
            // UGREEN draws one filled path per channel on one shared scale.
            // The 96 SDR and 96 HDR points lie at bin centres; neither side
            // is independently normalized or snapped onto the divider.
            Color[] colors = {
                Color.FromArgb(164, 154, 160, 165), Color.FromArgb(133, 216, 63, 77),
                Color.FromArgb(122, 54, 163, 104), Color.FromArgb(122, 45, 112, 199)
            };
            for (int channel = -1; channel < 3; channel++)
            {
                var area = new Polygon { Fill = new SolidColorBrush(colors[channel + 1]) };
                area.Points.Add(new Point(0, h));
                foreach (var point in HistogramGeometry.Curve(histogram, channel, w, h, peak))
                    area.Points.Add(new Point(point.X, point.Y));
                area.Points.Add(new Point(w, h));
                HistogramCanvas.Children.Add(area);
            }
            var gridBrush = new SolidColorBrush(Color.FromArgb(45, 210, 220, 230));
            for (int i = 1; i <= 3; i++)
            {
                double y = h - (h - 3) * i / 4;
                HistogramCanvas.Children.Add(new Line { X1 = 0, X2 = w, Y1 = y, Y2 = y, Stroke = gridBrush, StrokeThickness = 0.7 });
                double x = w / 2 + (w / 2) * i / 4;
                for (double dashY = 2; dashY < h; dashY += 7)
                    HistogramCanvas.Children.Add(new Line { X1 = x, X2 = x, Y1 = dashY, Y2 = Math.Min(h, dashY + 3), Stroke = gridBrush, StrokeThickness = 0.7 });
            }
            HistogramCanvas.Children.Add(new Line { X1 = w / 2, X2 = w / 2, Y1 = 0, Y2 = h, Stroke = new SolidColorBrush(Color.FromArgb(130, 180, 188, 196)), StrokeThickness = 0.9 });
        }
    }
}
