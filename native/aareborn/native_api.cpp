#include "native_api.h"
#include "animation/animation_api.h"
#include "animation/encounter.h"
#include "audio.h"
#include "campus/campus_motion.h"
#include "compression.h"
#include "face/face.h"
#include "mmd/mmd.h"
#include "model/model.h"
#include "physics/character.h"
#include "playback/playback.h"
#include "rendering/rendering.h"
#include "rig/rig_api.h"
#include "sequence/sequence.h"

namespace
{
    struct Api
    {
        const void* animation = aa::animation_api();
        const void* rig = aa::rig_api();
        const void* face = aa::face_api();
        const void* model = aa::model_api();
        const void* rendering = aa::rendering_api();
        const void* playback = aa::playback_api();
        const void* physics = aa::physics_api();
        const void* campus = aa::campus_api();
        const void* mmd = aa::mmd_api();
        const void* sequence = aa::sequence_api();
        const void* encounter = aa::encounter_api();
        const void* audio = aa::audio_api();
        const void* compression = aa::compression_api();
    };

    static_assert(sizeof(Api) == 13 * sizeof(void*));
    const Api api;
}

int64_t aa::native_api(int64_t version)
{
    constexpr int64_t api_version = 61;
    return version == api_version ? reinterpret_cast<int64_t>(&api) : 0;
}
