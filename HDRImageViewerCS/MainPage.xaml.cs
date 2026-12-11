using DXRenderer;
using FFmpegInteropX;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation.Collections;
using Windows.Foundation.Metadata;
using Windows.Graphics.Display;
using Windows.Media.Playback;
using Windows.Storage;
using Windows.Storage.AccessCache;
using Windows.Storage.Pickers;
using Windows.Storage.Pickers.Provider;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Input;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Navigation;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Shapes;
using Windows.UI;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.Storage.FileProperties;
using Windows.UI.Xaml.Media.Imaging;

namespace HDRImageViewerCS
{
    /// <summary>
    /// Passed by the app to a new DXViewerPage. Note: the defaults need to be sensible.
    /// </summary>
    public struct DXViewerLaunchArgs
    {
        public bool useFullscreen;
        public bool hideUI;
        public bool forceBT2100;
        public bool hasCustomColorSpace;
        public DXRenderer.CustomSdrColorSpace customColorSpace;
        public bool hasForcedEffect;
        public DXRenderer.RenderEffectKind forcedEffect;
        public StorageFile initialFile;
        public ErrorDialogType errorType; // If this is not DefaultValue, triggers the error dialog.
        public string errorFilename; // Only use this if ErrorDialogType is InvalidFile.
        public string rawCommandLine;
    }

    /// <summary>
    /// An empty page that can be used on its own or navigated to within a Frame.
    /// </summary>
    public sealed partial class DXViewerPage : Page
    {
        private const float Hdr10MaxNits = 1024.0f;

        HDRImageViewerRenderer renderer;
        GestureRecognizer gestureRecognizer;

        ImageInfo imageInfo;
        ImageCLL imageCLL;
        AdvancedColorInfo dispInfo;
        string filename;

        bool isImageValid;
        bool isWindowVisible;
        bool enableExperimentalTools;
        bool enableGamutMap;
        bool profileColorimetryOverride;
        ImageLoaderOptions loaderOptions;
        string commandLine;
        DXRenderer.RenderEffectKind? forcedEffect;

        ToolTip tooltip;
        RenderOptionsViewModel viewModel;
        private StorageFile currentPhoto;
        private MotionPhoto currentMotion;
        private StorageFile motionTempFile;
        private IRandomAccessStream motionStream;
        private IRandomAccessStream currentImageStream;
        private FFmpegMediaSource motionSource;
        private int photoGeneration;
        private int motionGeneration;
        private float[] histogram;
        private bool updatingFilmstrip;
        private bool uiHidden;
        private List<FilmstripItem> filmstripItems = new List<FilmstripItem>();
        private StorageFile pendingActivatedFile;
        private bool processingActivation;

        private sealed class FilmstripItem
        {
            public StorageFile File { get; set; }
        }
        public RenderOptionsViewModel ViewModel { get { return viewModel; } }

        public DXViewerPage()
        {
#if VIEWER_SMOKE
            System.IO.File.AppendAllText(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "viewer-stages.txt"), "Page constructor before XAML\n");
#endif
            this.InitializeComponent();
#if VIEWER_SMOKE
            System.IO.File.AppendAllText(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "viewer-stages.txt"), "Page constructor after XAML\n");
#endif
            ExperimentalTools.Visibility = Visibility.Collapsed;
            MotionPlayer.SetMediaPlayer(new MediaPlayer());
#if VIEWER_SMOKE
            System.IO.File.AppendAllText(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "viewer-stages.txt"), "MediaPlayer created\n");
#endif
            MotionPlayer.MediaPlayer.MediaEnded += MotionPlayer_MediaEnded;
            MotionPlayer.MediaPlayer.MediaFailed += MotionPlayer_MediaFailed;
            MotionPlayer.MediaPlayer.MediaOpened += MotionPlayer_MediaOpened;
            Filmstrip.ItemsSource = filmstripItems;

            // Suppress the tooltip created by keyboard accelerators.
            tooltip = new ToolTip();
            tooltip.Visibility = Visibility.Collapsed;
            ToolTipService.SetToolTip(this, tooltip);

            isWindowVisible = true;
            isImageValid = false;
            imageCLL.maxNits = imageCLL.medianNits = imageCLL.maxNits255 = -1.0f;

            // Register event handlers for page lifecycle.
            var window = Window.Current.CoreWindow;

            window.VisibilityChanged += OnVisibilityChanged;
            window.ResizeCompleted += OnResizeCompleted;

            var currDispInfo = DisplayInformation.GetForCurrentView();

            currDispInfo.DpiChanged += OnDpiChanged;
            currDispInfo.OrientationChanged += OnOrientationChanged;
            DisplayInformation.DisplayContentsInvalidated += OnDisplayContentsInvalidated;

            currDispInfo.AdvancedColorInfoChanged += OnAdvancedColorInfoChanged;
            var acInfo = currDispInfo.GetAdvancedColorInfo();

            currDispInfo.ColorProfileChanged += OnColorProfileChanged;

            swapChainPanel.CompositionScaleChanged += OnCompositionScaleChanged;
            swapChainPanel.SizeChanged += OnSwapChainPanelSizeChanged;

            // Pointer and manipulation events handle image pan and zoom.
            swapChainPanel.PointerPressed += OnPointerPressed;
            swapChainPanel.PointerMoved += OnPointerMoved;
            swapChainPanel.PointerReleased += OnPointerReleased;
            swapChainPanel.PointerCanceled += OnPointerCanceled;
            swapChainPanel.PointerWheelChanged += OnPointerWheelChanged;

            gestureRecognizer = new GestureRecognizer();
            gestureRecognizer.ManipulationStarted += OnManipulationStarted;
            gestureRecognizer.ManipulationUpdated += OnManipulationUpdated;
            gestureRecognizer.ManipulationCompleted += OnManipulationCompleted;
            gestureRecognizer.GestureSettings =
                GestureSettings.ManipulationTranslateX |
                GestureSettings.ManipulationTranslateY |
                GestureSettings.ManipulationScale;

            viewModel = new RenderOptionsViewModel();

            // At this point we have access to the device and can create the device-dependent resources.
            renderer = new HDRImageViewerRenderer(swapChainPanel);
#if VIEWER_SMOKE
            System.IO.File.AppendAllText(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "viewer-stages.txt"), "Renderer created\n");
#endif

            UpdateDisplayACState(acInfo);
        }

        private void SetWindowTitle(string message)
        {
            if (ApplicationView.GetForCurrentView() == null) return;

            if (commandLine != null)
            {
                ApplicationView.GetForCurrentView().Title = message + " (" + commandLine + ")";
            }
            else
            {
                ApplicationView.GetForCurrentView().Title = message;
            }
        }

        protected async override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);

            if (e.Parameter is DXViewerLaunchArgs args)
                await HandleActivationAsync(args);
        }

        internal async Task HandleActivationAsync(DXViewerLaunchArgs args)
        {

#if VIEWER_SMOKE
                if (args.rawCommandLine == "--viewer-smoke")
                {
                    System.IO.File.AppendAllText(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "viewer-stages.txt"), "OnNavigatedTo\n");
                    commandLine = args.rawCommandLine;
                    await RunViewerSmokeAsync();
                    return;
                }
#endif

                commandLine = args.rawCommandLine;

                SetWindowTitle("");

                if (args.hasCustomColorSpace)
                {
                    loaderOptions.type = ImageLoaderOptionsType.CustomSdrColorSpace;
                    loaderOptions.customColorSpace = args.customColorSpace;
                }

                // Force BT.2100 overrides any custom profile.
                if (args.forceBT2100)
                {
                    loaderOptions.type = ImageLoaderOptionsType.ForceBT2100;
                }

                if (args.hideUI)
                {
                    SetUIHidden(true);
                }

                if (args.useFullscreen)
                {
                    SetUIFullscreen(true);
                }

                if (args.initialFile != null)
                {
                    pendingActivatedFile = args.initialFile;
                    if (processingActivation) return;
                    processingActivation = true;
                    try
                    {
                        while (pendingActivatedFile != null)
                        {
                            while (_isLoadingImage) await Task.Delay(30);
                            var file = pendingActivatedFile;
                            pendingActivatedFile = null;
                            await LoadImageAsync(file);
#if VIEWER_SMOKE
                            if (file.Name == "metadata-exif.jpg" && isImageValid && currentPhoto?.Path == file.Path)
                                System.IO.File.WriteAllText(System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, "viewer-activation.txt"), "PASS");
#endif
                        }
                    }
                    finally { processingActivation = false; }
                }

                // Startup effect needs to be set after the image is loaded in UpdateDefaultRenderOptions.
                if (args.hasForcedEffect)
                {
                    forcedEffect = args.forcedEffect;
                }

                if (args.errorType != ErrorDialogType.DefaultValue)
                {
                    var error = new ErrorContentDialog(args.errorType);

                    if (args.errorType.HasFlag(ErrorDialogType.InvalidFile))
                    {
                        error.Title = args.errorFilename;
                    }

                    await error.ShowAsync();
                }
        }

        private void UpdateDisplayACState(AdvancedColorInfo newAcInfo)
        {
            AdvancedColorKind oldDispKind = AdvancedColorKind.StandardDynamicRange;
            if (dispInfo != null)
            {
                // dispInfo won't be available until the first image has been loaded.
                oldDispKind = dispInfo.CurrentAdvancedColorKind;
            }

            // TODO: Confirm that newAcInfo is never null. I believe this was needed in past versions for RS4 compat.
            dispInfo = newAcInfo;
            AdvancedColorKind newDispKind = dispInfo.CurrentAdvancedColorKind;
            DisplayACState.Text = UIStrings.LABEL_ACKIND + UIStrings.ConvertACKindToString(newDispKind);

            int maxcll = (int)dispInfo.MaxLuminanceInNits;

            if (maxcll == 0)
            {
                // Luminance value of 0 means that no valid data was provided by the display.
                DisplayPeakLuminance.Text = UIStrings.LABEL_PEAKLUMINANCE + UIStrings.LABEL_UNKNOWN;
            }
            else
            {
                DisplayPeakLuminance.Text = UIStrings.LABEL_PEAKLUMINANCE + maxcll.ToString() + UIStrings.LABEL_LUMINANCE_NITS;
            }

            if (oldDispKind == newDispKind)
            {
                // Some changes, such as peak luminance or SDR white level, don't need to reset rendering options.
                UpdateRenderOptions();
            }
            else
            {
                // If display has changed kind between SDR/HDR/WCG, we must reset all rendering options.
                UpdateDefaultRenderOptions();
            }
        }

        // Based on image and display parameters, choose the best rendering options.
        private void UpdateDefaultRenderOptions()
        {
            if (!isImageValid)
            {
                // Render options are only meaningful if an image is already loaded.
                return;
            }

            switch (imageInfo.imageKind)
            {
                case AdvancedColorKind.StandardDynamicRange:
                case AdvancedColorKind.WideColorGamut:
                default:
                    // SDR and WCG images don't need to be tonemapped.
                    RenderEffectCombo.SelectedIndex = 0; // See RenderOptions.h for which value this indicates.

                    // Manual exposure adjustment is only useful for HDR content.
                    // SDR and WCG content is adjusted by the OS-provided AdvancedColorInfo.SdrWhiteLevel parameter.
                    ExposureAdjustSlider.Value = SdrExposureFormatter.ExposureToSlider(1.0);
                    ExposureAdjustPanel.Visibility = Visibility.Collapsed;
                    break;

                case AdvancedColorKind.HighDynamicRange:
                    // HDR images need to be tonemapped regardless of display kind.
                    RenderEffectCombo.SelectedIndex = 1; // Adapt highlights to the actual display.

                    ExposureAdjustPanel.Visibility = Visibility.Visible;
                    break;
            }

            // Defer applying the render effect command line arg until the image is loaded.
            if (forcedEffect.HasValue)
            {
                switch (forcedEffect.Value)
                {
                    case RenderEffectKind.None:
                        RenderEffectCombo.SelectedIndex = 0; // See RenderOptions.h for which value this indicates.
                        break;

                    case RenderEffectKind.HdrTonemap:
                        RenderEffectCombo.SelectedIndex = 1; // See RenderOptions.h for which value this indicates.
                        break;

                    case RenderEffectKind.SdrOverlay:
                        RenderEffectCombo.SelectedIndex = 2; // See RenderOptions.h for which value this indicates.
                        break;

                    case RenderEffectKind.MaxLuminance:
                        RenderEffectCombo.SelectedIndex = 3; // See RenderOptions.h for which value this indicates.
                        break;

                    case RenderEffectKind.LuminanceHeatmap:
                        RenderEffectCombo.SelectedIndex = 4; // See RenderOptions.h for which value this indicates.
                        break;
                }

                // Prevent manually changing the effect.
                RenderEffectCombo.IsEnabled = false;
            }

            UpdateRenderOptions();
        }

        // Common method for updating options on the renderer.
        private void UpdateRenderOptions()
        {
            if ((renderer != null) && (RenderEffectCombo.SelectedItem != null))
            {
                var tm = (EffectOption)RenderEffectCombo.SelectedItem;

                var dispcll = enableExperimentalTools ? (float)DispMaxCLLOverrideSlider.Value : 0.0f;

                    renderer.SetRenderOptions(
                        tm.Kind,
                        (float)SdrExposureFormatter.SliderToExposure(ExposureAdjustSlider.Value),
                        dispcll, // Display MaxCLL override
                        dispInfo,
                        enableGamutMap
                        );
            }
        }

        // Swap chain event handlers.

        private void OnSwapChainPanelSizeChanged(object sender, SizeChangedEventArgs e)
        {
            renderer.SetLogicalSize(e.NewSize);
            renderer.CreateWindowSizeDependentResources();
            if (stillZoomActive) renderer.SetMotionZoom(motionZoomFactor);
            else renderer.Draw();
        }

        private void OnCompositionScaleChanged(SwapChainPanel sender, object args)
        {
            renderer.SetCompositionScale(sender.CompositionScaleX, sender.CompositionScaleY);
            renderer.CreateWindowSizeDependentResources();
            renderer.Draw();
        }

        // Display state event handlers.
        private void OnColorProfileChanged(DisplayInformation sender, object args)
        {
            UpdateDisplayACState(sender.GetAdvancedColorInfo());
        }

        private void OnAdvancedColorInfoChanged(DisplayInformation sender, object args)
        {
            UpdateDisplayACState(sender.GetAdvancedColorInfo());
        }

        private void OnDisplayContentsInvalidated(DisplayInformation sender, object args)
        {
            renderer.ValidateDevice();
            renderer.CreateWindowSizeDependentResources();
            renderer.Draw();
        }

        private void OnOrientationChanged(DisplayInformation sender, object args)
        {
            renderer.SetCurrentOrientation(sender.CurrentOrientation);
            renderer.CreateWindowSizeDependentResources();
            renderer.Draw();
        }

        private void OnDpiChanged(DisplayInformation sender, object args)
        {
            renderer.SetDpi(sender.LogicalDpi);
            renderer.CreateWindowSizeDependentResources();
            renderer.Draw();
        }

        // Window event handlers.

        // ResizeCompleted is used to detect when the window has been moved between different displays.
        private void OnResizeCompleted(CoreWindow sender, object args)
        {
            UpdateRenderOptions();
        }

        private void OnVisibilityChanged(CoreWindow sender, VisibilityChangedEventArgs args)
        {
            isWindowVisible = args.Visible;
            if (isWindowVisible)
            {
                renderer.Draw();
            }
        }

        // Keyboard accelerators.

        private void ToggleUIInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            if (WorkaroundShouldIgnoreAccelerator()) return;

            SetUIHidden(!uiHidden);
        }

        private void ToggleFullscreenInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            if (WorkaroundShouldIgnoreAccelerator()) return;

            if (ApplicationView.GetForCurrentView().IsFullScreenMode)
            {
                SetUIFullscreen(false);
            }
            else
            {
                SetUIFullscreen(true);
            }
        }

        private void EscapeFullscreenInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            SetUIFullscreen(false);
        }

        private void ToggleExperimentalToolsInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            if (WorkaroundShouldIgnoreAccelerator()) return;

            SetExperimentalTools(!enableExperimentalTools);
        }

        private void ScrapeColorProfile()
        {

        }

        /// <summary>
        /// If the OS is not at least 19H1, then shows an error dialog to the user.
        /// </summary>
        /// <returns>True if the check succeeded, and execution should continue.</returns>

        private bool CheckHeifAvifOsVersion()
        {
            // TODO: This helper is part of DXRenderer, for simplicity just copy the OS check.
            if (!Windows.Foundation.Metadata.ApiInformation.IsApiContractPresent(
                "Windows.Foundation.UniversalApiContract", 8)) // 8 == Windows 1903/19H1
            {
                var dialog = new ErrorContentDialog(ErrorDialogType.Need19H1);
#pragma warning disable CS4014 // Because this call is not awaited, execution of the current method continues before the call is completed
                dialog.ShowAsync();
#pragma warning restore CS4014 // Because this call is not awaited, execution of the current method continues before the call is completed

                return false;
            }
            else
            {
                return true;
            }
        }

        private StorageFolder _currentFolder = null;
        private List<StorageFile> _fileList = new List<StorageFile>();
        private int _currentIndex = -1;
        private bool _isLoadingFileList = false;
        private bool _isLoadingImage = false;

        private void UpdateNavigationButtonsState()
        {
            // 确保在主线程更新UI
            if (!Dispatcher.HasThreadAccess)
            {
                Dispatcher.RunAsync(CoreDispatcherPriority.Normal, UpdateNavigationButtonsState);
                return;
            }

            try
            {
                // 根据加载状态决定按钮是否可用
                bool canNavigate = !_isLoadingFileList && !_isLoadingImage;

                // 检查是否有文件列表且不在加载中
                bool hasFiles = _fileList.Count > 1; // 至少需要2个文件才能导航

                // 检查索引合法性
                bool canGoPrev = canNavigate && hasFiles && _currentIndex > 0;
                bool canGoNext = canNavigate && hasFiles && _currentIndex < _fileList.Count - 1;

                // 更新按钮状态
                PrevImageButton.IsEnabled = canGoPrev;
                NextImageButton.IsEnabled = canGoNext;

                Debug.WriteLine($"更新导航按钮状态: 文件加载中={_isLoadingFileList}, 图片加载中={_isLoadingImage}, Prev={canGoPrev}, Next={canGoNext}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"更新导航按钮状态失败: {ex.Message}");
                // 安全处理：禁用所有导航按钮
                PrevImageButton.IsEnabled = false;
                NextImageButton.IsEnabled = false;
            }
        }

        // Allowed image extensions (lowercase)
        private static readonly HashSet<string> _allowedImageExtensions = new HashSet<string>
{
    ".jpg", ".jpeg", ".heic", ".heif", ".avif", ".png", ".bmp", ".gif", ".tif", ".tiff", ".jxr", ".hdr", ".exr", ".dds",
    ".mp4", ".mov", ".mkv", ".m4v"
};

        // Helper: search from startIndex in direction (+1 or -1) for the first allowed image index; return -1 if not found
        private int FindNextImageIndex(int startIndex, int direction)
        {
            int idx = startIndex;
            while (idx >= 0 && idx < _fileList.Count)
            {
                var file = _fileList[idx];
                string ext = file?.FileType?.ToLowerInvariant() ?? "";
                if (_allowedImageExtensions.Contains(ext))
                    return idx;
                idx += direction;
            }
            return -1;
        }

        private async void PrevImageButton_Click(object sender, RoutedEventArgs e)
        {
            if (_fileList.Count == 0 || _currentIndex <= 0)
            {
                Debug.WriteLine("Cannot navigate backward: already at the first image or the list is empty.");
                return;
            }

            int foundIndex = FindNextImageIndex(_currentIndex - 1, -1);
            if (foundIndex == -1)
            {
                Debug.WriteLine("No previous supported image found.");
                return;
            }

            Debug.WriteLine($"Navigating backward: {_currentIndex} -> {foundIndex} (supported image)");
            var file = _fileList[foundIndex];
            try
            {
                await LoadImageAsync(file);
                _currentIndex = foundIndex; // update only on successful load
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to load image: {ex}");
            }
        }

        private async void NextImageButton_Click(object sender, RoutedEventArgs e)
        {
            if (_fileList.Count == 0 || _currentIndex >= _fileList.Count - 1)
            {
                Debug.WriteLine("Cannot navigate forward: already at the last image or the list is empty.");
                return;
            }

            int foundIndex = FindNextImageIndex(_currentIndex + 1, +1);
            if (foundIndex == -1)
            {
                Debug.WriteLine("No next supported image found.");
                return;
            }

            Debug.WriteLine($"Navigating forward: {_currentIndex} -> {foundIndex} (supported image)");
            var file = _fileList[foundIndex];
            try
            {
                await LoadImageAsync(file);
                _currentIndex = foundIndex; // update only on successful load
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to load image: {ex}");
            }
        }

        private void PrevImageInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            if (WorkaroundShouldIgnoreAccelerator()) return;

            // 防止在加载中重复触发
            if (_isLoadingFileList || _isLoadingImage)
            {
                args.Handled = true;
                return;
            }

            // 模拟点击"上一张"按钮
            if (PrevImageButton.IsEnabled)
            {
                PrevImageButton_Click(null, null);
                args.Handled = true;
            }
        }

        private void NextImageInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            if (WorkaroundShouldIgnoreAccelerator()) return;

            // 防止在加载中重复触发
            if (_isLoadingFileList || _isLoadingImage)
            {
                args.Handled = true;
                return;
            }

            // 模拟点击"下一张"按钮
            if (NextImageButton.IsEnabled)
            {
                NextImageButton_Click(null, null);
                args.Handled = true;
            }
        }

        private void Page_DragOver(object sender, DragEventArgs e)
        {
            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                e.AcceptedOperation = DataPackageOperation.Copy;
                e.DragUIOverride.Caption = "Open image";
            }
            else
            {
                e.AcceptedOperation = DataPackageOperation.None;
                e.DragUIOverride.Caption = "Unsupported";
            }

            e.DragUIOverride.IsCaptionVisible = true;
            e.DragUIOverride.IsContentVisible = false;
            e.Handled = true;
        }

        private async void Page_Drop(object sender, DragEventArgs e)
        {
            if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;

            var items = await e.DataView.GetStorageItemsAsync();
            var file = items.OfType<StorageFile>().FirstOrDefault();
            if (file == null) return;

            try
            {
                await LoadImageAsync(file);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to load dropped image: {ex}");
            }
        }

        private async Task LoadImageListAsync(StorageFile imageFile, int generation)
        {
            _isLoadingFileList = true;
            UpdateNavigationButtonsState();

            try
            {
                // 获取当前图片所在的文件夹
                StorageFolder newFolder = await imageFile.GetParentAsync();
                if (generation != photoGeneration) return;
                if (newFolder == null)
                {
                    _currentFolder = null;
                    _fileList = new List<StorageFile> { imageFile };
                    _currentIndex = 0;
                    updatingFilmstrip = true;
                    filmstripItems = new List<FilmstripItem>();
                    Filmstrip.ItemsSource = filmstripItems;
                    updatingFilmstrip = false;
                    FilmstripPanel.Visibility = Visibility.Collapsed;
                    Debug.WriteLine("GetParentAsync returned null; using single-file list.");
                    return;
                }

                // 检查文件夹是否变化
                bool folderChanged = _currentFolder == null ||
                                   !_currentFolder.IsEqual(newFolder);

                if (folderChanged)
                {
                    // 获取文件夹中的所有文件
                    var files = await newFolder.GetFilesAsync();
                    if (generation != photoGeneration) return;

                    _fileList = files
                        .Where(f => _allowedImageExtensions.Contains(f.FileType.ToLowerInvariant()))
                        .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    _currentFolder = newFolder;
                    updatingFilmstrip = true;
                    filmstripItems = _fileList.Select(file => new FilmstripItem { File = file }).ToList();
                    Filmstrip.ItemsSource = filmstripItems;
                    updatingFilmstrip = false;
                    FilmstripPanel.Visibility = _fileList.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
                    Debug.WriteLine($"已加载新目录: {newFolder.Name}, 文件数量: {_fileList.Count}");
                }

                // 更新当前索引
                _currentIndex = _fileList.FindIndex(f => f.Path.Equals(imageFile.Path, StringComparison.OrdinalIgnoreCase));
                updatingFilmstrip = true;
                Filmstrip.SelectedIndex = _currentIndex;
                if (_currentIndex >= 0) Filmstrip.ScrollIntoView(filmstripItems[_currentIndex]);
                updatingFilmstrip = false;
                if (_currentIndex >= 0) _ = PrefetchThumbnailsAsync(_currentIndex, generation);

                if (_currentIndex < 0 && _fileList.Count > 0)
                {
                    _currentIndex = 0;
                    Debug.WriteLine($"文件不在列表中，使用第一个文件: {_fileList[0].Name}");
                }
                else
                {
                    Debug.WriteLine($"当前索引: {_currentIndex}, 文件: {imageFile.Name}");
                }
            }
            catch (Exception)
            {
                Debug.WriteLine($"LoadImageListAsync 错误: 没有权限");
                if (generation != photoGeneration) return;
                _currentFolder = null;
                _fileList = new List<StorageFile> { imageFile };
                _currentIndex = 0;
                updatingFilmstrip = true;
                filmstripItems = new List<FilmstripItem>();
                Filmstrip.ItemsSource = filmstripItems;
                updatingFilmstrip = false;
                FilmstripPanel.Visibility = Visibility.Collapsed;
            }
            finally
            {
                // 无论成功或失败，都更新加载状态
                if (generation == photoGeneration)
                {
                    _isLoadingFileList = false;
                    UpdateNavigationButtonsState();
                }
            }
        }

        public async Task LoadImageAsync(StorageFile imageFile)
        {
            // File format handler registration is static vs. OS version (in the appxmanifset), so a user may attempt to activate
            // the app for a HEIF or AVIF image on RS5, which won't work.
            if (!CheckHeifAvifOsVersion())
            {
                return;
            }
            if (_isLoadingImage) return;
            _isLoadingImage = true;
            Filmstrip.IsEnabled = false;
            int generation = ++photoGeneration;
            try
            {
            StopMotion();
            currentImageStream?.Dispose();
            currentImageStream = null;
            currentPhoto = imageFile;
            currentMotion = null;
            MotionButton.Visibility = Visibility.Collapsed;
            ExternalVideoButton.Visibility = Visibility.Collapsed;
            histogram = null;
            HistogramCanvas.Children.Clear();
            HistogramKind.Text = "";
            HistogramCaption.Text = "HDR +4 EV";
            ExifFields.Children.Clear();
            LocationText.Text = "";
            DetailsStatus.Text = "正在读取照片信息…";
            filename = imageFile.Name;
            ImageCaption.Text = imageFile.Name;

            isImageValid = false;
            ExposureAdjustSlider.IsEnabled = false;
            RenderEffectCombo.IsEnabled = false;
            PixelColorCheckbox.IsEnabled = false;
            DispMaxCLLOverrideSlider.IsEnabled = false;

            bool useDirectXTex = false;

            var type = imageFile.FileType.ToLowerInvariant();
            if (VideoExtensions.Contains(type))
            {
                await LoadVideoAsync(imageFile, generation);
                _isLoadingImage = false;
                _ = LoadImageListAsync(imageFile, generation);
                UpdateNavigationButtonsState();
                return;
            }
            if (type == ".hdr" ||
                type == ".exr" ||
                type == ".dds")
            {
                useDirectXTex = true;
            }

            ImageInfo info;

            if (useDirectXTex)
            {
                // For formats that are loaded by DirectXTex, we must use a file path from the temporary folder.
                var temporaryImage = await imageFile.CopyAsync(
                        ApplicationData.Current.TemporaryFolder,
                        imageFile.Name,
                        NameCollisionOption.ReplaceExisting);

                info = renderer.LoadImageFromDirectXTex(temporaryImage.Path, type, loaderOptions);
            }
            else
            {
                currentImageStream = await imageFile.OpenAsync(FileAccessMode.Read);
                info = type == ".heic" || type == ".heif" || type == ".avif"
                    ? renderer.LoadImageFromHeif(currentImageStream, loaderOptions)
                    : renderer.LoadImageFromWic(currentImageStream, loaderOptions);
            }

            if (info.isValid == false)
            {
                _isLoadingImage = false;
                DetailsStatus.Text = "无法解码此照片";
                _ = LoadImageListAsync(imageFile, generation);

                // Exit before any of the current image state is modified.
                var dialog = new ErrorContentDialog(ErrorDialogType.InvalidFile, imageFile.Name);

#if VIEWER_SMOKE
                if (commandLine != "--viewer-smoke")
#endif
                await dialog.ShowAsync();

                return;
            }

            imageInfo = info;
            ImageTransfer.Text = "传递函数: " + (info.sourceTransfer == 16 ? "PQ / ST 2084" : info.sourceTransfer == 18 ? "HLG / BT.2100" : "自动 / 颜色配置文件");

            renderer.CreateImageDependentResources();
            imageCLL.maxNits = imageCLL.medianNits = imageCLL.maxNits255 = -1;
            renderer.FitImageToWindow(false); // Show the image before doing optional analysis.

            SetWindowTitle(imageFile.Name);
            ImageACKind.Text = UIStrings.LABEL_ACKIND + UIStrings.ConvertACKindToString(imageInfo.imageKind);
            ImageHasProfile.Text = UIStrings.LABEL_COLORPROFILE + (imageInfo.countColorProfiles > 0 ? UIStrings.LABEL_YES : UIStrings.LABEL_NO);
            ImageBitDepth.Text = UIStrings.LABEL_BITDEPTH + imageInfo.bitsPerChannel;
            ImageIsFloat.Text = UIStrings.LABEL_FLOAT + (imageInfo.isFloat ? UIStrings.LABEL_YES : UIStrings.LABEL_NO);
            string gainmapLabel = "None";
            if (imageInfo.hasCuvaHdrGainMap)
            {
                gainmapLabel = "Huawei HDR";
            }
            else if (imageInfo.hasHuaweiIsoJpegHdrGainMap)
            {
                gainmapLabel = "Huawei ISO";
            }
            else if (imageInfo.hasIsoJpegHdrGainMap)
            {
                gainmapLabel = "ISO";
            }
            else if (imageInfo.hasIsoHeicHdrGainMap)
            {
                gainmapLabel = "ISO HEIC";
            }
            else if (imageInfo.hasAppleHeicHdrGainMap)
            {
                gainmapLabel = "Apple HEIC";
            }
            else if (imageInfo.hasAppleHdrGainMap)
            {
                gainmapLabel = "Apple HDR";
            }
            ImageGainmapType.Text = UIStrings.LABEL_GAINMAPTYPE + gainmapLabel;

            if (imageCLL.maxNits255 < 0.0f)
            {
                ImageMaxCLL.Text = UIStrings.LABEL_MAXCLL + UIStrings.LABEL_NA;
            }
            else
            {
                float maxNits = Math.Min(Math.Max(imageCLL.maxNits255, 0.0f), Hdr10MaxNits);
                ImageMaxCLL.Text = UIStrings.LABEL_MAXCLL + maxNits.ToString("N1") + UIStrings.LABEL_LUMINANCE_NITS;
            }

            if (imageCLL.medianNits < 0.0f || imageCLL.isSceneReferred == false)
            {
                ImageMedianCLL.Text = UIStrings.LABEL_MEDCLL + UIStrings.LABEL_NA;
            }
            else
            {
                ImageMedianCLL.Text = UIStrings.LABEL_MEDCLL + imageCLL.medianNits.ToString("N1") + UIStrings.LABEL_LUMINANCE_NITS;
            }

            // Image loading is done at this point.
            isImageValid = true;
            ExposureAdjustSlider.IsEnabled = true;
            RenderEffectCombo.IsEnabled = true;
            PixelColorCheckbox.IsEnabled = true;
            DispMaxCLLOverrideSlider.IsEnabled = true;

            if (imageInfo.imageKind == AdvancedColorKind.HighDynamicRange)
            {
                ExportImageButton.IsEnabled = true;
            }
            else
            {
                ExportImageButton.IsEnabled = false;
            }

            UpdateNavigationButtonsState();
            UpdateDefaultRenderOptions();
            _isLoadingImage = false;
            UpdateNavigationButtonsState();
            UpdateMotionFrame();
            _ = LoadImageListAsync(imageFile, generation);
            _ = LoadPhotoDetailsAsync(imageFile, generation);
            _ = DetectMotionAsync(imageFile, generation);
            _ = AnalyzeImageAsync(generation);
            }
            catch (Exception ex)
            {
                DetailsStatus.Text = "打开失败: " + ex.Message;
                _ = LoadImageListAsync(imageFile, generation);
            }
            finally
            {
                _isLoadingImage = false;
                Filmstrip.IsEnabled = true;
                UpdateNavigationButtonsState();
            }
        }

        private async Task ExportImageAsync(StorageFile file)
        {
            Guid wicFormat = DirectXCppConstants.GUID_ContainerFormatJpeg;
            switch (file.FileType)
            {
                case ".jpg": // TODO: Remove this hardcoded constant.
                    wicFormat = DirectXCppConstants.GUID_ContainerFormatJpeg;
                    break;

                case ".png":
                    wicFormat = DirectXCppConstants.GUID_ContainerFormatPng;
                    break;

                case ".jxr":
                    wicFormat = DirectXCppConstants.GUID_ContainerFormatJxr;
                    break;
            }

            var ras = await file.OpenAsync(FileAccessMode.ReadWrite);

            if (file.FileType == ".jxr")
            {
                renderer.ExportImageToJxr(ras);
            }
            else
            {
                if(imageInfo.hasCuvaHdrGainMap || imageInfo.hasHuaweiIsoJpegHdrGainMap || imageInfo.hasIsoJpegHdrGainMap)
                {
                    renderer.ExportImageToISOJpeg(ras);
                }
                else
                {
                    renderer.ExportImageToSdr(ras, wicFormat);
                }
            }
        }

        private void SetUIHidden(bool value)
        {
            uiHidden = value;
            TopToolbar.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            FilmstripPanel.Visibility = !value && _fileList.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            if (value == false)
            {
                ControlsPanel.Visibility = Visibility.Visible;
            }
            else
            {
                ControlsPanel.Visibility = Visibility.Collapsed;
            }
        }

        private void SetUIFullscreen(bool value)
        {
            if (value == false)
            {
                ApplicationView.GetForCurrentView().ExitFullScreenMode();
                ApplicationView.PreferredLaunchWindowingMode = ApplicationViewWindowingMode.Auto;
            }
            else
            {
                ApplicationView.GetForCurrentView().TryEnterFullScreenMode();
                ApplicationView.PreferredLaunchWindowingMode = ApplicationViewWindowingMode.FullScreen;
            }
        }

        private void SetExperimentalTools(bool value)
        {
            if (value == false)
            {
                enableExperimentalTools = false;
                ExperimentalTools.Visibility = Visibility.Collapsed;

            }
            else
            {
                enableExperimentalTools = true;
                ExperimentalTools.Visibility = Visibility.Visible;
            }

            // Right now this will both remove or apply the experimental tools.
            UpdateRenderOptions();
        }

        /// <summary>
        /// Works around an issue where keyboard accelerators sometimes trigger two back-to-back events.
        /// Checks if the previous accelerator event was within a timeout period, i.e. "debounce".
        /// </summary>
        /// <returns>Whether to ignore the last keyboard accelerator event.</returns>
        private bool WorkaroundShouldIgnoreAccelerator()
        {
            if (workaroundDebounceTimer.IsRunning == false)
            {
                workaroundDebounceTimer.Restart();
            }
            else
            {
                workaroundDebounceTimer.Stop();

                // Arbitrarily chosen threshold.
                if (workaroundDebounceTimer.ElapsedMilliseconds < 100)
                {
                    return true;
                }
            }

            return false;
        }
        private Stopwatch workaroundDebounceTimer = new Stopwatch();

        // Saves the current state of the app for suspend and terminate events.
        public void SaveInternalState(IPropertySet state)
        {
            renderer.Trim();
        }

        // Loads the current state of the app for resume events.
        public void LoadInternalState(IPropertySet state)
        {
        }

        // UI Element event handlers.

        private async void ExportImageButton_Click(object sender, RoutedEventArgs e)
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.PicturesLibrary,
                CommitButtonText = "Export image",
                SuggestedFileName = filename
            };

            foreach (var format in UIStrings.FILEFORMATS_SAVE)
            {
                picker.FileTypeChoices.Add(format);
            }


            var pickedFile = await picker.PickSaveFileAsync();
            if (pickedFile != null)
            {
                await ExportImageAsync(pickedFile);
            }
        }

        private async void OpenImageButton_Click(object sender, RoutedEventArgs e)
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.PicturesLibrary
            };

            foreach (var ext in UIStrings.FILEFORMATS_OPEN)
            {
                picker.FileTypeFilter.Add(ext);
            }

            // TODO: This helper is part of DXRenderer, for simplicity just copy the OS check.
            if (Windows.Foundation.Metadata.ApiInformation.IsApiContractPresent(
                "Windows.Foundation.UniversalApiContract", 8)) // 8 == Windows 1903/19H1
            {
                foreach (var ext in UIStrings.FILEFORMATS_OPEN_19H1)
                {
                    picker.FileTypeFilter.Add(ext);
                }
            }

            try
            {
                var file = await picker.PickSingleFileAsync();
                if (file != null)
                {
                    await LoadImageAsync(file);
                }
            }
            catch (Exception ex)
            {
                var dialog = new ErrorContentDialog(ErrorDialogType.InvalidFile, ex.Message);
                await dialog.ShowAsync();
            }
        }

        private void ExposureAdjustSlider_Changed(object sender, RangeBaseValueChangedEventArgs e)
        {
            UpdateRenderOptions();
        }

        private void RenderEffectCombo_Changed(object sender, SelectionChangedEventArgs e)
        {
            UpdateRenderOptions();
        }

        // Pointer input event handlers.

        private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            swapChainPanel.CapturePointer(e.Pointer);
            gestureRecognizer.ProcessDownEvent(e.GetCurrentPoint(swapChainPanel));
        }

        private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
        {
            gestureRecognizer.ProcessMoveEvents(e.GetIntermediatePoints(swapChainPanel));

            if (PixelColorCheckbox.IsChecked == true)
            {
                var color = renderer.GetPixelColorValue(e.GetCurrentPoint(swapChainPanel).Position);
                PixelColor.Text = "scRGB color: " + color.X.ToString("F2") + "," + color.Y.ToString("F2") + "," + color.Z.ToString("F2") + "," + color.W.ToString("F2");
            }
        }

        private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
        {
            gestureRecognizer.ProcessUpEvent(e.GetCurrentPoint(swapChainPanel));
            swapChainPanel.ReleasePointerCapture(e.Pointer);
        }

        private void OnPointerCanceled(object sender, PointerRoutedEventArgs e)
        {
            gestureRecognizer.CompleteGesture();
            swapChainPanel.ReleasePointerCapture(e.Pointer);
        }

        private void OnPointerWheelChanged(object sender, PointerRoutedEventArgs e)
        {
            // Passing isControlKeyDown = true causes the wheel delta to be treated as scrolling.
            gestureRecognizer.ProcessMouseWheelEvent(e.GetCurrentPoint(swapChainPanel), false, true);
        }

        private void OnManipulationStarted(GestureRecognizer sender, ManipulationStartedEventArgs args)
        {
        }
        private void OnManipulationUpdated(GestureRecognizer sender, ManipulationUpdatedEventArgs args)
        {
            renderer.UpdateManipulationState(args);
        }

        private void OnManipulationCompleted(GestureRecognizer sender, ManipulationCompletedEventArgs args)
        {
        }

        // Experimental options UI.

        private void DispMaxCLLOverrideSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            UpdateRenderOptions();
        }

        private void PixelColorCheckbox_Click(object sender, RoutedEventArgs e)
        {
            if (PixelColorCheckbox.IsChecked == true)
            {
                renderer.SetTargetCpuReadbackSupport(true);
                tooltip.Visibility = Visibility.Visible;
            }
            else
            {
                renderer.SetTargetCpuReadbackSupport(false);
                tooltip.Visibility = Visibility.Collapsed;
            }
        }

        private void GamutMapCheckbox_Click(object sender, RoutedEventArgs e)
        {
            if (!enableExperimentalTools) return;

            if (WorkaroundShouldIgnoreAccelerator()) return;

            enableGamutMap = GamutMapCheckbox.IsChecked == true ? true : false;

            UpdateRenderOptions();
        }

        private void DispProfileOverride_Click(object sender, RoutedEventArgs e)
        {
            if (!enableExperimentalTools) return;

            if (WorkaroundShouldIgnoreAccelerator()) return;

            profileColorimetryOverride = DispProfileOverride.IsChecked == true ? true : false;

            ScrapeColorProfile();

            UpdateRenderOptions();
        }
    }
}
