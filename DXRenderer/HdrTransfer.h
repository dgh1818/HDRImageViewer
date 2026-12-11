#pragma once
#include <algorithm>
#include <cmath>

namespace HdrTransfer
{
    // scRGB is linear BT.709 with 1.0 = 80 cd/m².
    inline float Pq(float value)
    {
        const float m1 = 2610.0f / 16384.0f, m2 = 2523.0f / 32.0f;
        const float c1 = 3424.0f / 4096.0f, c2 = 2413.0f / 128.0f, c3 = 2392.0f / 128.0f;
        float p = std::pow((std::max)(0.0f, value), 1.0f / m2);
        return 125.0f * std::pow((std::max)(p - c1, 0.0f) / (std::max)(c2 - c3 * p, 1e-6f), 1.0f / m1);
    }

    inline float Hlg(float value)
    {
        const float a = 0.17883277f, b = 0.28466892f, c = 0.55991073f;
        value = (std::max)(0.0f, value);
        return value <= 0.5f ? value * value / 3.0f : (std::exp((value - c) / a) + b) / 12.0f;
    }

    inline void ToScRgb(int transfer, int primaries, float& r, float& g, float& b)
    {
        if (transfer == 16) { r = Pq(r); g = Pq(g); b = Pq(b); }
        else
        {
            r = Hlg(r); g = Hlg(g); b = Hlg(b);
            float kr = 0.2627f, kg = 0.6780f, kb = 0.0593f;
            if (primaries == 1) { kr = 0.2126f; kg = 0.7152f; kb = 0.0722f; }
            else if (primaries == 12) { kr = 0.228975f; kg = 0.691739f; kb = 0.079287f; }
            // BT.2100 reference display: 1000-nit peak and system gamma 1.2.
            const float yScene = (std::max)(0.0f, kr*r + kg*g + kb*b);
            const float scale = 12.5f * std::pow(yScene, 0.2f);
            r *= scale; g *= scale; b *= scale;
        }
        const float oldR = r, oldG = g, oldB = b;
        if (primaries == 9)
        {
            r = 1.660491f*oldR - 0.587641f*oldG - 0.072850f*oldB;
            g = -0.124550f*oldR + 1.132900f*oldG - 0.008349f*oldB;
            b = -0.018151f*oldR - 0.100579f*oldG + 1.118730f*oldB;
        }
        else if (primaries == 12)
        {
            r = 1.224745f*oldR - 0.224904f*oldG;
            g = -0.042058f*oldR + 1.042081f*oldG;
            b = -0.019642f*oldR - 0.078655f*oldG + 1.098537f*oldB;
        }
    }
}
