namespace
{
    void inverse_frame(Transform3D& frame)
    {
        frame = frame.affine_inverse();
    }

    struct ModelFrame
    {
        Transform3D pose;
        int parent;
    };

    static_assert(sizeof(ModelFrame) == 52);

    void compose_hierarchy(ModelFrame* frames, int count)
    {
        for (auto index = 1; index < count; ++index)
        {
            auto& frame = frames[index];
            if (frame.parent >= 0)
                frame.pose = aa::compose(frames[frame.parent].pose, frame.pose);
        }
    }
}
