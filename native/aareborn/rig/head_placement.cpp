#include "head_placement.h"
#include "rig.h"
#include "scene/3d/node_3d.h"

namespace
{
    void attach(uint64_t skeleton, const Transform3D* delta, int reset)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(skeleton));
        ERR_FAIL_NULL(rig);
        if (reset)
            for (auto bone = 0; bone < rig->get_bone_count(); ++bone)
            {
                if (rig->get_bone_parent(bone) >= 0)
                    rig->set_bone_pose(bone, rig->rest(bone));
            }

        for (int bone = rig->get_first_root(); bone >= 0; bone = rig->get_bone_sibling(bone))
            rig->set_bone_pose(bone, aa::compose(*delta, rig->rest(bone)));
    }
}

namespace aa
{
    static_assert(sizeof(HeadPiece) == 64 && sizeof(HeadBinding) == 64);

    void place_head(const Transform3D& delta, const HeadPiece* pieces, int count, int reset)
    {
        for (auto i = 0; i < count; ++i)
        {
            const auto& piece = pieces[i];
            if (piece.kind == HeadPieceKind::Rig)
            {
                attach(piece.instance, &delta, reset);
            }
            else
            {
                auto* node = ObjectDB::get_instance<Node3D>(ObjectID(piece.instance));
                ERR_FAIL_NULL(node);
                const Transform3D pose = piece.kind == HeadPieceKind::Glasses ? compose(delta, piece.rest) : delta;
                if (node->get_transform() != pose)
                    node->set_transform(pose);
            }
        }
    }

    void move_head(const HeadBinding& binding, const HeadPiece* pieces, int count, int reset)
    {
        auto* body = ObjectDB::get_instance<AACharacterRig>(ObjectID(binding.body));
        ERR_FAIL_NULL(body);
        ERR_FAIL_INDEX(binding.neck, body->get_bone_count());
        const auto delta = compose(body->get_bone_global_pose(binding.neck), binding.inverse_neck);
        place_head(delta, pieces, count, reset);
    }

    struct HeadOrigin
    {
        Transform3D reference;
        uint64_t rig;
        int bone, inverted;
    };

    struct HeadPlacement
    {
        const HeadPiece* pieces;
        int count, reset;
    };

    void submit_head(const HeadPlacement& placement, const Transform3D& pose, const HeadOrigin* origin)
    {
        Transform3D delta = pose;
        if (origin)
        {
            auto inverse = origin->inverted ? origin->reference : origin->reference.affine_inverse();
            if (origin->rig)
            {
                auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(origin->rig));
                ERR_FAIL_NULL(rig);
                ERR_FAIL_INDEX(origin->bone, rig->get_bone_count());
                delta = compose(compose(rig->get_bone_global_pose(origin->bone), inverse), pose);
            }
            else
            {
                delta = compose(pose, inverse);
            }
        }

        place_head(delta, placement.pieces, placement.count, placement.reset);
    }
}
