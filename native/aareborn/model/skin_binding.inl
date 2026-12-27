namespace
{
    struct SkinBind
    {
        Transform3D bind, modifier, open, closed;
        int joint, modified, has_open, has_closed;
    };

    static_assert(sizeof(SkinBind) == 208);

    void bind_skin(uint64_t id, SkinBind* bindings, int count, const int* frame_bone)
    {
        auto* skin = id ? ObjectDB::get_instance<Skin>(ObjectID(id)) : nullptr;
        auto next = 0;
        if (skin)
        {
            next = skin->get_bind_count();
            int end = next + (frame_bone != nullptr);
            for (auto i = 0; i < count; ++i)
                end += bindings[i].joint >= 0;
            if (end != next)
                skin->set_bind_count(end);
        }

        for (auto i = 0; i < count; ++i)
        {
            auto& bone = bindings[i];
            const auto bind = bone.modified ? aa::compose(bone.bind, bone.modifier) : bone.bind;
            if (bone.has_open)
                bone.open = aa::compose(bone.open, bind);
            if (bone.has_closed)
                bone.closed = aa::compose(bone.closed, bind);
            if (skin && bone.joint >= 0)
            {
                skin->set_bind_bone(next, bone.joint);
                skin->set_bind_pose(next, bind);
                ++next;
            }
        }

        if (skin && frame_bone)
        {
            skin->set_bind_bone(next, *frame_bone);
            skin->set_bind_pose(next, Transform3D());
        }
    }

    struct RestBind
    {
        Transform3D pose;
        int joint;
    };

    static_assert(sizeof(RestBind) == 52);

    void bind_rest(uint64_t id, const RestBind* bindings, int count)
    {
        auto* skin = ObjectDB::get_instance<Skin>(ObjectID(id));
        if (!skin || !count)
            return;

        const int first = skin->get_bind_count();
        skin->set_bind_count(first + count);
        for (auto i = 0; i < count; ++i)
        {
            skin->set_bind_bone(first + i, bindings[i].joint);
            skin->set_bind_pose(first + i, bindings[i].pose);
        }
    }
}
