using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace HDRImageViewerCS
{
    internal sealed class PhotoDetails
    {
        public readonly List<KeyValuePair<string, string>> Fields = new List<KeyValuePair<string, string>>();
        public double? Latitude;
        public double? Longitude;
    }

    internal static class PhotoMetadataParser
    {
        private static void Add(PhotoDetails details, string label, string value)
        {
            if (!string.IsNullOrWhiteSpace(value)) details.Fields.Add(new KeyValuePair<string, string>(label, value.Trim()));
        }

        internal static void Read(Stream stream, string filename, PhotoDetails details)
        {
            var directories = ImageMetadataReader.ReadMetadata(stream, filename);
            var ifd = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
            var exif = directories.OfType<ExifSubIfdDirectory>().FirstOrDefault();
            Add(details, "拍摄时间", exif?.GetDescription(0x9003) ?? ifd?.GetDescription(0x0132));
            string make = ifd?.GetDescription(0x010f);
            string model = ifd?.GetDescription(0x0110);
            Add(details, "设备", string.Join(" ", new[] { make, model }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct()));
            Add(details, "镜头", exif?.GetDescription(0xa434));
            Add(details, "焦距", exif?.GetDescription(0x920a));
            Add(details, "光圈", exif?.GetDescription(0x829d));
            Add(details, "快门", exif?.GetDescription(0x829a));
            Add(details, "ISO", exif?.GetDescription(0x8827));
            var gps = directories.OfType<GpsDirectory>().FirstOrDefault();
            if (gps != null && gps.TryGetGeoLocation(out var geo) &&
                Math.Abs(geo.Latitude) <= 90 && Math.Abs(geo.Longitude) <= 180)
            {
                details.Latitude = geo.Latitude;
                details.Longitude = geo.Longitude;
                Add(details, "坐标", string.Format(CultureInfo.InvariantCulture, "{0:F6}, {1:F6}", geo.Latitude, geo.Longitude));
            }
        }
    }
}
