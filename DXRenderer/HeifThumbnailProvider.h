#pragma once

namespace DXRenderer
{
    [Windows::Foundation::Metadata::WebHostHidden]
    public ref class HeifThumbnailProvider sealed
    {
    public:
        // Returns little-endian width, height, then premultiplied BGRA8 pixels.
        static Platform::Array<unsigned char>^ Decode(
            Windows::Storage::Streams::IRandomAccessStream^ input, unsigned int maxEdge);
    private:
        HeifThumbnailProvider() {}
    };
}
