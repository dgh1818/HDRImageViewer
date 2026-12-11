<a name="readme-top"></a>

<br />

<h1 align="center">HDR + WCG Image Viewer</h3>

<div align="center">
  <a href="https://github.com/13thsymphony/HDRImageViewer">
    <img src="siteassets/project_logo.png" alt="Logo" />
  </a>

  <p>
    Windows 10/11 app for viewing high dynamic range (HDR) and wide color gamut (WCG) images at full quality on a capable HDR10 or WCG display.
    <br />
    <br />
    <a href="#running-the-app">Build and run locally</a>
    ·
    <a href="https://13thsymphony.github.io/hdrimageviewer/">App support page</a>
    <br />
    <strong>NOTE:</strong> The locally built version includes the features described below.
  </p>
</div>

<br />

## About the Project
支持内容：
- 支持 ISO HDR gainmap JPEG & HEIC
- 支持 Apple MPF HDR 照片（iPhone 15 及之前）
- 支持华为旧 CUVA 标准 HDR 照片（麒麟 9000s 及之前）
- 支持 gainmap 文件导出为 JXR
- 支持旧格式转换为 ISO HDR（保存为 JPG 即可）
- 需要在 Windows 安全中心授予"文件系统"权限才能切换照片

Support list:
- Supports ISO HDR gainmap JPEG & HEIC
- Supports legacy Apple MPF HDR JPEG & HEIC (iPhone 15 and earlier)
- Supports legacy Huawei CUVA HDR JPEG & HEIC (Kirin 9000s and earlier)
- Export gainmap files to JXR
- Convert legacy formats to ISO HDR (Save As JPG)
- Requires Windows Security Center file system permission to switch photos
  <img width="2885" height="1592" alt="屏幕截图 2025-10-03 165604" src="https://github.com/user-attachments/assets/f930787d-c6b7-442d-8448-66a7d8732437" />


Any device before(include) Kirin9000s use the old CUVA standard HDR photo.(Which is not compatible with ISO standard)

## Todo
* 批量实现CUVA到ISO HDR的转换
* ~~支持其他设备拍摄的ISO HDR gainmap jpeg~~
* ~~支持heic文件~~

* convert CUVA/MPF to ISO in batch
* ~~support HDR gainmap Jpeg shot by other brand device~~
* ~~support HDR gainmap heic file~~

Original:
## About the Project
This is a Universal Windows Platform (UWP) app that uses [DirectX Advanced Color](https://aka.ms/directxhdr) to decode and render HDR image formats at the best available quality on a supported HDR10 display.

Supported formats include:
* OpenEXR
* Radiance RGBE (.hdr)
* JPEG XR (including Xbox and Windows variants)
* HEIC with HDR10/BT.2100 data 
* AVIF with HDR10/BT.2100 data
* **EXPERIMENTAL:** Apple HDR GainMap images using HEIC and JPEG
* JPEG, PNG and other SDR formats with wide gamut and/or color profile information

The app performs luminance display mapping/tone mapping to adapt an HDR image to the capability of the display. It also includes some useful tools for HDR developers such as rendering the image luminance as a colorized heatmap, or forcing an image to be interpreted with a specific colorspace (for example, PNG images encoded as HDR10).

## Running the app

### 本地构建和运行（无需 Microsoft Store）

在安装了 Visual Studio 2022、UWP 和 C++ 工作负载的 Windows 电脑上，运行
`powershell -ExecutionPolicy Bypass -File tools\Register-Local.ps1`。脚本构建 x64 Release，
并将开发版注册为单独的 **HDR Viewer (Local)**；这需要 Windows 开发人员模式。
在 Windows 的“打开方式”中选择该应用，可以用它双击打开受支持的图片和视频。
构建包没有使用公开发布证书签名；分发到其他电脑仍需要适当签名和安装运行时依赖。

HEIC/HEIF 和 AVIF 使用随应用提供的 libheif、libde265 和 AOM 解码；
视频使用 FFmpegInteropX，支持可用时的硬件解码及软件回退。
带 PQ 或 HLG CICP 标记的 HEIF/AVIF 和 PNG 会转换到线性 scRGB 后显示。
HLG 采用 1000 nit、系统 gamma 1.2 的参考显示器；实际 HDR 效果取决于显示器和 Windows HDR 设置。

支持华为旧版单 JPEG 内嵌动态照片，以及带 MovingPhotoMeta / XtStyle 标记、
同目录同名 MP4 的分离格式。点击“动态照片”播放，或使用“选择外部应用播放”。
胶片条读取当前目录，无法访问目录时可通过“打开文件夹”授权。EXIF 面板在用户
配置 Petal Maps API key 后可查询 GPS 地点；密钥保存在 Windows 凭据管理器，
查询时会向华为服务发送照片坐标。

直方图参考 ArkUgreen：从原图采样，分别以 SDR 和参考白以上四档 EV 表示，
RGB 与亮度使用统一高度刻度。HDR 基于 scRGB / gain-map 重建结果，属于采样近似。

仓库自带的 x64 codec 包使用 libheif 1.20.2、libde265 1.0.16 和 AOM 3.13.1；
AOM 和 libde265 的许可分别见 `3rdparty/aom.txt` 和 `3rdparty/libde265.txt`。
当前 libheif 构建只启用 libde265 和 AOM 解码器，不启用 x265 编码器。
重新打包时要替换 Debug 和 Release 运行时，并保留相关的 LGPL 许可及其可替换动态库形式。

可运行 `powershell -ExecutionPolicy Bypass -File tools\Run-ViewerSmoke.ps1 -Configuration Release`
使用仓库中的合成样例检查 PQ/HLG、HEIC、EXIF、视频和两种动态照片。几何与解析测试可用
`dotnet run --project tests\HistogramTests`、`tests\MetadataTests` 和
`tests\MotionPhotoLayoutTests` 分别运行。

### 制作 x64 测试安装包

安装 Visual Studio 2022 的 UWP/C++ 工作负载、Windows SDK 和 Inno Setup 6 后，运行
`powershell -ExecutionPolicy Bypass -File tools\Build-Installer.ps1 -Version 1.1.0.0`。
脚本在 `x64\installer-build` 下使用独立源码副本构建，生成的安装程序和校验文件位于
`dist` 的新子目录。安装包使用独立的 `HDRImageViewer.Community` 身份，不覆盖原有应用。

默认构建使用当前用户证书存储中名为 **HDR Image Viewer local test signing** 的自签名
代码签名证书；如果不存在则创建，并在后续构建时复用。私钥留在证书存储中，安装包只含
公钥证书。安装向导会先说明并要求用户确认，随后请求管理员授权将公钥加入本机的
“受信任的人员”。证书信任影响本机所有用户；卸载应用时不会自动删除该证书。
此安装包适合测试，正式公开发布应使用受信任的代码签名证书。备份私钥时应使用有密码的
PFX 并保存在仓库以外，绝不能提交或上传私钥。后续更新须复用同一签名身份并提高版本号。

The minimum requirements to run the app are a recent version of Windows 10 or 11 (19H1 or greater) and a GPU that supports DirectX 11. You should also update your graphics (WDDM) driver.

### Display hardware

If you use an SDR display the app will use tone mapping to render any HDR images to the best of its ability. You will obviously need a Windows-compatible HDR display to experience a benefit from HDR images.

HDR displays vary greatly in quality - low quality models offer no real benefit over SDR and in fact often screw up color and graphics rendering as to make it look *worse* than SDR. For best results a certified display is ***strongly*** recommended, including:

* [VESA DisplayHDR 500 or above](https://displayhdr.org/certified-products/)
* [AMD FreeSync Premium Pro](https://www.amd.com/en/technologies/freesync-hdr-games)
* [NVIDIA G-SYNC and G-SYNC Ultimate](https://www.nvidia.com/en-us/geforce/products/g-sync-monitors)

### Command line usage
If you are loading an image using the `-input` argument you must invoke HDRImageViewer from the directory containing the image you wish to load - UWP apps launched from a command line only have access to files within the working directory.

#### Parameters
`-f` Start in fullscreen mode

`-h` Start with UI hidden

`-forcebt2100` Force images to use BT.2100 PQ color space (BT.2020 primaries, ST.2084/PQ transfer function)

`-input:filename` Load `filename`

**Note: Filename must be relative to the current working directory as HDRImageViewer only has access to that directory.**

`-colorprofile:r_x,r_y,g_x,g_y,b_x,b_y,w_X,w_Z,gamma` Use a custom color space defined by RGBW primaries and gamma
* `r_x,r_y,g_x,g_y,b_x,b_y`: CIExyY x and y coordinates of the red/green/blue primaries.
* `w_X,w_Z`: CIEXYZ X and Z coordinates of the whitepoint, normalized to Y = 1.0
* `gamma`: Enumeration, use 0 for 2.2/sRGB, 1 for 1.0/linear. BT.2100 PQ transfer function is not yet supported, use `-forcebt2100` instead.

`-rendereffect:[effect]` Force a render effect. Valid values are:
* `none`
* `hdrtonemap`
* `sdroverlay`
* `maxluminance`
* `luminanceheatmap`

#### Example
`HDRImageViewer.exe -f -h -input:myimage.jxr`

## Compiling the app

You'll need [Visual Studio 2022](www.visualstudio.com) with the following workloads installed:
* `Desktop Development with C++`
* `Universal Windows Platform Development`
  * In *Optional Components*, make sure `C++ (v143) Universal Windows Platform tools` is checked.

(VS2019 probably works, too, but this is untested)

### Manually including the libheif package

The repo contains a copy of [libheif](https://github.com/strukturag/libheif) built using [vcpkg](https://github.com/Microsoft/vcpkg/) and exported into a local NuGet package at `\libheif-vcpkg\vcpkg-export-20210528-221932.1.0.1.nupkg`. Libheif is consumed by HDRImageViewer as a dynamic link library to comply with requirements of the LGPL license.

The repository's `NuGet.Config` includes this local package source. The local
registration script extracts it when needed and restores the remaining NuGet
dependencies. The x64 runtime includes both HEVC and AV1 decoders.



## Acknowledgments

This app includes source, object code, and/or techniques from many excellent sources, including but not limited the following:

* [D2DAdvancedColorImages SDK sample](https://docs.microsoft.com/en-us/samples/microsoft/windows-universal-samples/d2dadvancedcolorimages/).
* Rick Manning's [HDR Image Viewer](https://www.microsoft.com/store/productId/9NPSWXVL7W40).
* [DirectXTex](https://github.com/Microsoft/DirectXTex).
* [OpenEXR](https://www.openexr.com/).
* [zlib](https://www.zlib.net/).
* [libheif](https://github.com/strukturag/libheif).

3rd party licenses can be found in the `3rdparty` directory.
