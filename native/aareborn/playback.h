#pragma once
#include <cstdint>
#include "core/math/transform_3d.h"

namespace aa
{
    struct AppearanceMotion
    {
        struct Key
        {
            int32_t frame;
            Quaternion rotation;
            Vector3 position, scale;
        };

        struct Track
        {
            int32_t first, count;
        };

        const Track* tracks;
        const Key* keys;
        Transform3D* output;
        int32_t count;
        float coordinate;
    };

    void sample_appearance(const AppearanceMotion& request);

    struct BreathClock
    {
        double clock;
        int period;
    };

    struct Breath
    {
        double seconds;
        Vector3 camera, reference;
        Transform3D world;
    };

    void breathe(BreathClock& state, const Breath& breath, Transform3D& spine);

    struct Wind
    {
        double elapsed;
        float previous, target;
        Vector3 direction;
        float strength;
    };

    struct loop_clock
    {
        double absolute, elapsed;
        int32_t boundary, finished;
    };

    void advance_loop(loop_clock& clock, float duration, int32_t cycles, double elapsed);

    struct campus_request
    {
        uint64_t id;
        void* clock;
        const void* clips;
        int32_t count;
        float rate;
        uint64_t head;
        int32_t bone, hair_count;
        const void* hair;
    };

    struct campus_frame
    {
        float frame, incoming, weight, offset;
        int32_t blend, held;
    };

    static_assert(sizeof(campus_request) == 56);
    campus_frame advance_campus(const campus_request& input, uint32_t milliseconds);
    void register_mosaic();
    const void* playback_api();
}
