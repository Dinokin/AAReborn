namespace
{
    bool matches(const Transform3D& previous, const Transform3D& current)
    {
        const float* a = &previous.basis[0].x;
        const float* b = &current.basis[0].x;
        #if defined(__aarch64__) || defined(_M_ARM64)
        const auto head = vceqq_f32(vld1q_f32(a), vld1q_f32(b)); const auto middle = vceqq_f32(vld1q_f32(a + 4), vld1q_f32(b + 4)); const auto tail = vceqq_f32(vld1q_f32(a + 8), vld1q_f32(b + 8)); return vminvq_u32(vandq_u32(head, vandq_u32(middle, tail))) != 0;
        #else
        const auto head = _mm256_cmp_ps(_mm256_loadu_ps(a), _mm256_loadu_ps(b), _CMP_EQ_OQ);
        const auto tail = _mm_cmpeq_ps(_mm_loadu_ps(a + 8), _mm_loadu_ps(b + 8));

        return _mm256_movemask_ps(head) == 0xff && _mm_movemask_ps(tail) == 0xf;
        #endif
    }

    void map_frames(const Mapping& input, Transform3D& authored)
    {
        auto* frames = input.frames;
        const auto* locals = input.locals;
        for (auto i = 0; i < input.count; i++)
        {
            Frame& frame = frames[i];
            const auto& local = frame.slot >= 0 && locals[frame.slot].active ? locals[frame.slot].pose : frame.rest;
            frame.changed = input.first || !matches(frame.local, local);

            if (frame.changed)
                frame.local = local;
            else if (frame.parent >= 0)
                frame.changed = frames[frame.parent].changed;

            if (frame.changed)
                frame.global = frame.parent < 0 ? frame.local : aa::compose(frames[frame.parent].global, frame.local);
        }

        // Children inherit the authored waist, before the draw-space correction.
        if (input.waist >= 0)
        {
            auto& waist = frames[input.waist].global;
            authored = waist;
            waist.basis = waist.basis.scaled_local(input.scale);
        }
    }

    struct Bone
    {
        int32_t index;
        int32_t frame;
        int32_t parent_frame;
        int32_t parent_bone;
    };

    struct IndexedBone
    {
        int32_t bone, track;
    };

    struct Submission
    {
        uint64_t skeleton;
        const Bone* bones;
        const IndexedBone* skirt;
        const Transform3D* samples;
        PhotoJoint* photo;
        const aa::HeadPiece* pieces;
        Transform3D neck_inverse, head_adjustment;
        int32_t count, skirt_count, photo_count, piece_count;
        int32_t first, neck, neck_bone, reset;
    };

    static_assert(sizeof(Bone) == 16 && sizeof(Submission) == 176);

    void submit_indexed(uint64_t skeleton, const IndexedBone* bindings, const Transform3D* samples, int count)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(skeleton));
        ERR_FAIL_NULL(rig);

        for (auto i = 0; i < count; ++i)
            rig->set_bone_pose(bindings[i].bone, samples[bindings[i].track]);
    }

    void submit_body(AACharacterRig& rig, const Submission& request, const Frame* frames)
    {
        int previous = -1;
        Transform3D inverse;
        for (auto i = 0; i < request.count; i++)
        {
            const Bone& bone = request.bones[i];
            Transform3D pose = frames[bone.frame].global;

            if (bone.parent_frame >= 0)
            {
                if (previous != bone.parent_frame)
                {
                    previous = bone.parent_frame;
                    inverse = frames[previous].global.affine_inverse();
                }

                pose = aa::compose(inverse, pose);
            }
            else if (bone.parent_bone >= 0)
            {
                pose = aa::compose(rig.get_bone_global_pose(bone.parent_bone).affine_inverse(), pose);
            }

            rig.set_bone_pose(bone.index, pose);
        }
    }

    int submit(const Submission& request, const Mapping& mapping, Transform3D& authored)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(request.skeleton));
        ERR_FAIL_NULL_V(rig, 0);
        map_frames(mapping, authored);
        submit_body(*rig, request, mapping.frames);

        if (request.skirt_count)
            submit_indexed(request.skeleton, request.skirt, request.samples, request.skirt_count);

        auto extra = 0;
        if (request.photo_count)
        {
            const PhotoUpdate update {request.skeleton, request.photo, nullptr, request.photo_count, PhotoPhase::Apply};
            extra = adjust_photo(&update);
        }

        if (request.neck >= 0 && request.piece_count)
        {
            const auto& neck = extra && request.neck_bone >= 0 ? rig->get_bone_global_pose(request.neck_bone) : mapping.frames[request.neck].global;
            const auto delta = aa::compose(aa::compose(neck, request.neck_inverse), request.head_adjustment);
            rig->head_transform = delta;
            rig->head_frame = Engine::get_singleton()->get_process_frames();
            rig->head_is_offset = false;
            aa::place_head(delta, request.pieces, request.piece_count, request.reset);
        }

        return extra;
    }
}
