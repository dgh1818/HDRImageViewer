#include "pch.h"
#include "HeifThumbnailProvider.h"
#include "LibHeifHelpers.h"
#include "HdrTransfer.h"
#include <wrl.h>
#include <vector>
#include <cmath>

using namespace DXRenderer;
using namespace Microsoft::WRL;
using namespace Windows::Storage::Streams;

Platform::Array<unsigned char>^ HeifThumbnailProvider::Decode(IRandomAccessStream^ input, unsigned int maxEdge)
{
    auto empty = ref new Platform::Array<unsigned char>(0);
    if (!input || maxEdge == 0 || maxEdge > 1024) return empty;
    ComPtr<IStream> stream;
    if (FAILED(CreateStreamOverRandomAccessStream(input, IID_PPV_ARGS(&stream)))) return empty;
    STATSTG stat = {};
    if (FAILED(stream->Stat(&stat, STATFLAG_NONAME)) || stat.cbSize.QuadPart == 0 ||
        stat.cbSize.QuadPart > 512ull * 1024 * 1024) return empty;
    std::vector<BYTE> bytes(static_cast<size_t>(stat.cbSize.QuadPart));
    LARGE_INTEGER zero = {}; ULONG read = 0;
    if (FAILED(stream->Seek(zero, STREAM_SEEK_SET, nullptr)) ||
        FAILED(stream->Read(bytes.data(), static_cast<ULONG>(bytes.size()), &read)) || read != bytes.size()) return empty;
    CHeifContext ctx;
    if (heif_context_read_from_memory_without_copy(ctx.ptr, bytes.data(), bytes.size(), nullptr).code != heif_error_Ok) return empty;
    CHeifHandle mainHandle;
    if (heif_context_get_primary_image_handle(ctx.ptr, &mainHandle.ptr).code != heif_error_Ok) return empty;
    int transfer = 0, primaries = 0;
    heif_color_profile_nclx* profile = nullptr;
    if (heif_image_handle_get_nclx_color_profile(mainHandle.ptr, &profile).code == heif_error_Ok && profile)
    {
        transfer = static_cast<int>(profile->transfer_characteristics);
        primaries = static_cast<int>(profile->color_primaries);
        heif_nclx_color_profile_free(profile);
    }
    CHeifHandle embedded;
    heif_item_id id = 0;
    heif_image_handle* handle = mainHandle.ptr;
    if (heif_image_handle_get_list_of_thumbnail_IDs(mainHandle.ptr, &id, 1) == 1 &&
        heif_image_handle_get_thumbnail(mainHandle.ptr, id, &embedded.ptr).code == heif_error_Ok)
    {
        handle = embedded.ptr;
        // Embedded thumbnails can be SDR even when the main image is HDR.
        transfer = primaries = 0;
        profile = nullptr;
        if (heif_image_handle_get_nclx_color_profile(handle, &profile).code == heif_error_Ok && profile)
        {
            transfer = static_cast<int>(profile->transfer_characteristics);
            primaries = static_cast<int>(profile->color_primaries);
            heif_nclx_color_profile_free(profile);
        }
    }
    const int sourceWidth = heif_image_handle_get_width(handle), sourceHeight = heif_image_handle_get_height(handle);
    if (sourceWidth <= 0 || sourceHeight <= 0 || static_cast<uint64_t>(sourceWidth) * sourceHeight > 150000000ull) return empty;
    CHeifImage decoded;
    if (heif_decode_image(handle, &decoded.ptr, heif_colorspace_RGB, heif_chroma_interleaved_RGBA, nullptr).code != heif_error_Ok) return empty;
    const double scale = (std::min)(1.0, double(maxEdge) / (std::max)(sourceWidth, sourceHeight));
    const int width = (std::max)(1, int(sourceWidth * scale + 0.5));
    const int height = (std::max)(1, int(sourceHeight * scale + 0.5));
    CHeifImage scaled;
    heif_image* image = decoded.ptr;
    if ((width != sourceWidth || height != sourceHeight) &&
        heif_image_scale_image(decoded.ptr, &scaled.ptr, width, height, nullptr).code == heif_error_Ok)
        image = scaled.ptr;
    else if (width != sourceWidth || height != sourceHeight) return empty;
    int stride = 0;
    const uint8_t* pixels = heif_image_get_plane_readonly(image, heif_channel_interleaved, &stride);
    if (!pixels || stride < width * 4) return empty;
    auto result = ref new Platform::Array<unsigned char>(8 + width * height * 4);
    memcpy(result->Data, &width, 4); memcpy(result->Data + 4, &height, 4);
    for (int y = 0; y < height; ++y)
    {
        const uint8_t* src = pixels + static_cast<size_t>(y) * stride;
        uint8_t* dst = result->Data + 8 + static_cast<size_t>(y) * width * 4;
        for (int x = 0; x < width; ++x)
        {
            float r = src[4*x] / 255.0f, g = src[4*x+1] / 255.0f, b = src[4*x+2] / 255.0f;
            if (transfer == 16 || transfer == 18)
            {
                HdrTransfer::ToScRgb(transfer, primaries, r, g, b);
                auto sdr = [](float v) {
                    v = (std::max)(0.0f, v);
                    v = v / (v + 0.5f); // Compact SDR preview, not the full HDR render.
                    return v <= 0.0031308f ? 12.92f*v : 1.055f*powf(v, 1.0f/2.4f) - 0.055f;
                };
                r = sdr(r); g = sdr(g); b = sdr(b);
            }
            const unsigned alpha = src[4*x+3];
            dst[4*x] = static_cast<uint8_t>((std::max)(0.0f, (std::min)(1.0f, b)) * alpha + 0.5f);
            dst[4*x+1] = static_cast<uint8_t>((std::max)(0.0f, (std::min)(1.0f, g)) * alpha + 0.5f);
            dst[4*x+2] = static_cast<uint8_t>((std::max)(0.0f, (std::min)(1.0f, r)) * alpha + 0.5f);
            dst[4*x+3] = static_cast<uint8_t>(alpha);
        }
    }
    return result;
}
