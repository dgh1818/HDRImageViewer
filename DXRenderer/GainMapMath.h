#pragma once
#include <cmath>

namespace GainMapMath
{
    inline void BuildFactorTable(float minimum, float delta, float gamma, float (&values)[256])
    {
        for (int code = 0; code < 256; ++code)
            values[code] = powf(2.0f, minimum + delta * powf(code / 255.0f, gamma));
    }
}
