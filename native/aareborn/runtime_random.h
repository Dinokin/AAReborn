#pragma once

#include "core/math/random_pcg.h"
#include "core/os/os.h"
#include "core/os/thread.h"

namespace aa::runtime_random
{
    constexpr int maximum = 0x7fff;

    inline RandomPCG& generator()
    {
        thread_local RandomPCG random(OS::get_singleton()->get_ticks_usec(), Thread::get_caller_id());
        return random;
    }

    inline uint32_t next()
    {
        return generator().rand();
    }

    inline int range(int minimum, int exclusive, RandomPCG& random = generator())
    {
        return minimum + int(random.rand(exclusive - minimum));
    }

    inline int draw(RandomPCG& random = generator())
    {
        return int(random.rand() & maximum);
    }

    inline float unit()
    {
        return draw() * (1.f / maximum);
    }

    inline float fraction(RandomPCG& random = generator())
    {
        // NextSingle excludes 1, unlike the 15-bit unit draws.
        return float(random.rand() >> 8) * 0x1p-24f;
    }
}
