#pragma once
#include <algorithm>
#include <cmath>

namespace aa
{
    // DEVIATION: render deltas changed damping and contact frequency. Sample the
    // animated inputs on a fixed timeline and present one tick behind in local space.
    struct fixed_step
    {
        static constexpr double rate = 60;
        static constexpr double seconds = 1 / rate;
        static constexpr double maximum_delta = .1;
        static constexpr int maximum_ticks = static_cast<int>(rate * maximum_delta);
        double phase = 0;
        double span = 0;
        int count = 0;

        void advance(double elapsed)
        {
            constexpr double rounding = 1e-7;
            span = std::clamp(elapsed, 0., maximum_delta) * rate;
            phase += span;
            count = static_cast<int>(phase + rounding);
            phase = std::max(0., phase - count);
        }

        float sample(int tick) const
        {
            return static_cast<float>(std::max(0., 1 - (count - 1 - tick + phase) / span));
        }

        float blend() const
        {
            return static_cast<float>(phase);
        }
    };
}
