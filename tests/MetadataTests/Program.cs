using System;
using System.IO;
using System.Linq;
using HDRImageViewerCS;

var details = new PhotoDetails();
string filename = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "metadata-exif.jpg");
using (var stream = File.OpenRead(filename))
    PhotoMetadataParser.Read(stream, filename, details);
string time = details.Fields.FirstOrDefault(f => f.Key == "拍摄时间").Value;
string camera = details.Fields.FirstOrDefault(f => f.Key == "设备").Value;
if (time != "2024:05:06 07:08:09") throw new Exception("EXIF capture time was not preserved: " + time);
if (camera != "HUAWEI TEST CAMERA") throw new Exception("EXIF camera was not read: " + camera);
if (!details.Latitude.HasValue || !details.Longitude.HasValue ||
    Math.Abs(details.Latitude.Value - 31.2304) > 0.00001 || Math.Abs(details.Longitude.Value - 121.4737) > 0.00001)
    throw new Exception("GPS coordinates were not read correctly.");
Console.WriteLine("PASS: EXIF capture time, camera, latitude and longitude");
