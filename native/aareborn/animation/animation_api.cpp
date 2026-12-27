#include "animation_api.h"
#include "pose_mapping.h"
#include "xa_keys.h"
#include "../face/face.h"
#include "../playback/playback.h"
#include "../rig/rig.h"
#include "../simd/pose_simd.h"
#include <algorithm>
#include <cstring>

#include "pose_mapping.inl"
#include "xa_sampling.inl"
#include "view_pose.inl"

namespace
{
    struct AnimationApi
    {
        decltype(&bind_motion) bind = bind_motion;
        decltype(&sample) sample_tracks = sample;
        decltype(&update_view) view = update_view;
        decltype(&scatter) scatter_samples = scatter;
        decltype(&initial_pose) initial = initial_pose;
        decltype(&aa::decode_keys) decode = aa::decode_keys;
    };
}

const void* aa::animation_api()
{
    static constexpr AnimationApi api;
    return &api;
}
