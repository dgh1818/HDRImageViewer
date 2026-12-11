using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Security.Credentials;
using Windows.Storage;

namespace HDRImageViewerCS
{
    internal static class PhotoDetailsService
    {
        private const string VaultResource = "HDRImageViewer.PetalMap";
        private const string VaultUser = "reverse-geocoding";
        private static readonly HttpClient Client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };

        public static async Task<PhotoDetails> ReadAsync(StorageFile file)
        {
            var details = new PhotoDetails();
            var properties = await file.GetBasicPropertiesAsync();
            details.Fields.Add(new KeyValuePair<string, string>("文件", file.Name));
            details.Fields.Add(new KeyValuePair<string, string>("大小", string.Format(CultureInfo.CurrentCulture, "{0:N1} MB", properties.Size / 1048576.0)));
            try
            {
                using (var stream = await file.OpenStreamForReadAsync())
                {
                    await Task.Run(() => PhotoMetadataParser.Read(stream, file.Name, details));
                }
            }
            catch (Exception)
            {
                // Some image formats do not contain EXIF, but file information is still useful.
            }
            return details;
        }

        public static string GetApiKey()
        {
            try { var item = new PasswordVault().Retrieve(VaultResource, VaultUser); item.RetrievePassword(); return item.Password; }
            catch (Exception) { return null; }
        }

        public static void SaveApiKey(string key)
        {
            var vault = new PasswordVault();
            try { vault.Remove(vault.Retrieve(VaultResource, VaultUser)); } catch (Exception) { }
            if (!string.IsNullOrWhiteSpace(key)) vault.Add(new PasswordCredential(VaultResource, VaultUser, key.Trim()));
        }

        // Mirrors immich_ohos server/src/repositories/map.repository.ts.
        public static async Task<string> ReverseGeocodeAsync(double latitude, double longitude, string key)
        {
            var body = new JsonObject
            {
                ["location"] = new JsonObject { ["lng"] = JsonValue.CreateNumberValue(longitude), ["lat"] = JsonValue.CreateNumberValue(latitude) },
                ["language"] = JsonValue.CreateStringValue("zh-CN"),
                ["radius"] = JsonValue.CreateNumberValue(10)
            };
            using (var request = new HttpRequestMessage(HttpMethod.Post, "https://siteapi.cloud.huawei.com/mapApi/v1/siteService/reverseGeocode"))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                request.Content = new StringContent(body.Stringify(), Encoding.UTF8, "application/json");
                using (var response = await Client.SendAsync(request))
                {
                    if (!response.IsSuccessStatusCode) throw new InvalidOperationException("Petal Maps 请求失败 (HTTP " + (int)response.StatusCode + ")");
                    var result = JsonObject.Parse(await response.Content.ReadAsStringAsync());
                    var returnCode = result.GetNamedString("returnCode", "");
                    if (!string.IsNullOrEmpty(returnCode) && returnCode != "0")
                        throw new InvalidOperationException("Petal Maps: " + result.GetNamedString("returnDesc", returnCode));
                    var sites = result.GetNamedArray("sites", null);
                    if (sites == null || sites.Count == 0) return null;
                    var site = sites.GetObjectAt(0);
                    var address = site.GetNamedObject("address", new JsonObject());
                    string country = address.GetNamedString("country", "");
                    string state = address.GetNamedString("adminArea", "");
                    string city = address.GetNamedString("city", "");
                    string district = address.GetNamedString("tertiaryAdminArea", "");
                    if (string.IsNullOrWhiteSpace(city)) city = state;
                    if (country == "中国" && state == city) city = district;
                    string formatted = site.GetNamedString("formatAddress", "");
                    return !string.IsNullOrWhiteSpace(formatted) ? formatted :
                        string.Join(" · ", new[] { country, state, city }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct());
                }
            }
        }
    }
}
