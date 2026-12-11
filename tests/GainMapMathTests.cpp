#include "../DXRenderer/GainMapMath.h"
#include <cmath>
#include <iostream>

int main()
{
    for (float gamma : {0.5f, 1.0f, 1.8f})
    {
        float table[256];
        GainMapMath::BuildFactorTable(-0.25f, 3.75f, gamma, table);
        for (int i = 0; i < 256; ++i)
        {
            float reference = powf(2.0f, -0.25f + 3.75f * powf(i / 255.0f, gamma));
            if (std::fabs(table[i] - reference) > 1e-6f)
            {
                std::cerr << "gain map lookup mismatch at " << i << "\n";
                return 1;
            }
        }
    }
    std::cout << "PASS: gain map lookup matches the transfer formula for all 8-bit values\n";
}
