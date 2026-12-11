#include "../DXRenderer/HdrTransfer.h"
#include <cmath>
#include <iostream>

static void Near(float value, float expected, float tolerance, const char* name)
{
    if (!std::isfinite(value) || std::fabs(value - expected) > tolerance)
    {
        std::cerr << name << ": got " << value << ", expected " << expected << "\n";
        std::exit(1);
    }
    std::cout << "PASS: " << name << "\n";
}

int main()
{
    Near(HdrTransfer::Pq(0.0f), 0.0f, 1e-6f, "PQ black");
    Near(HdrTransfer::Pq(0.508078f), 100.0f / 80.0f, 0.002f, "PQ 100 nit");
    Near(HdrTransfer::Pq(1.0f), 10000.0f / 80.0f, 0.02f, "PQ 10000 nit");
    float r = 0.75f, g = 0.75f, b = 0.75f;
    HdrTransfer::ToScRgb(18, 9, r, g, b);
    Near(r, 203.15f / 80.0f, 0.02f, "HLG reference white");
    Near(g, r, 0.001f, "HLG neutral green");
    Near(b, r, 0.001f, "HLG neutral blue");
    r = g = b = 1.0f;
    HdrTransfer::ToScRgb(18, 9, r, g, b);
    Near(r, 1000.0f / 80.0f, 0.002f, "HLG 1000 nit peak");
}
