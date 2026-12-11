using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using Windows.Graphics.Display;

namespace HDRImageViewerCS
{
    static class UIStrings
    {
        public const string LABEL_PEAKLUMINANCE        = "峰值亮度: ";
        public const string LABEL_UNKNOWN              = "未知";
        public const string LABEL_LUMINANCE_NITS       = " nits";
        public const string LABEL_ACKIND               = "色彩类型: ";
        public const string LABEL_COLORPROFILE         = "内嵌颜色配置: ";
        public const string LABEL_YES                  = "是";
        public const string LABEL_NO                   = "否";
        public const string LABEL_BITDEPTH             = "每通道位深: ";
        public const string LABEL_FLOAT                = "内部浮点处理: ";
        public const string LABEL_GAINMAPTYPE          = "增益图: ";
        public const string LABEL_MAXCLL               = "估计峰值亮度: ";
        public const string LABEL_NA                   = "不可用";
        public const string LABEL_MEDCLL               = "估计中位亮度: ";
        public const string LABEL_GAMUTMAP             = "Constrain image gamut: ";
        public const string LABEL_PROFILEOVERRIDE      = "Override display colorimetry: ";

        public const string ERROR_DEFAULTTITLE         = "Unable to load image";
        public const string ERROR_INVALIDCMDARGS       = "Command line usage";

        public const string DIALOG_SAVECOMMIT          = "Export image to SDR";

        public static string[] FILEFORMATS_OPEN =
        {
            ".jxr",
            ".jpg",
            ".jpeg",
            ".png",
            ".bmp",
            ".gif",
            ".tif",
            ".tiff",
            ".hdr",
            ".exr",
            ".dds"
        };

        public static string[] FILEFORMATS_OPEN_19H1 =
        {
            ".heic",
            ".heif",
            ".avif",
            ".mp4",
            ".mov",
            ".mkv",
            ".m4v"
        };

        public static Dictionary<string, IList<string>> FILEFORMATS_SAVE = new Dictionary<string, IList<string>>()
        {
            { "JPEG ISO image (HDR)", new List<string> { ".jpg" } },
            { "PNG image (SDR)" , new List<string> { ".png" } },
            { "JPEG-XR image (HDR)" , new List<string> { ".jxr" } }
        };


        public static string ConvertACKindToString(AdvancedColorKind kind)
        {
            switch (kind)
            {
                case AdvancedColorKind.HighDynamicRange:
                    return "High Dynamic Range";

                case AdvancedColorKind.StandardDynamicRange:
                    return "Standard Dynamic Range";

                case AdvancedColorKind.WideColorGamut:
                    return "Wide Color Gamut";

                default:
                    return "Unknown";
            }
        }
    }
}
