namespace aa
{
    struct joint_expression
    {
        float scale_x, offset_x, scale_xz;
        int32_t offset_only;
    };

    static_assert(sizeof(joint_expression) == 16);

    static void apply_expression(AACharacterRig& rig, const joint_expression& input)
    {
        Basis scale_x = Basis::from_scale(Vector3(input.scale_x, 1, 1));
        Basis scale_xz = Basis::from_scale(Vector3(input.scale_xz, 1, input.scale_xz));

        for (const auto& joint : rig.expression)
        {
            if (input.offset_only && joint.operation != expression_op::offset_x)
                continue;

            auto pose = rig.rest(joint.index);
            switch (joint.operation)
            {
                case expression_op::scale_x:
                    pose.basis *= scale_x;
                    break;
                case expression_op::scale_xz:
                    // 0x50DA30 transposes S * rest into Godot rest * S, preserving translation.
                    pose.basis *= scale_xz;
                    break;
                case expression_op::offset_x:
                    pose.origin.x += input.offset_x;
                    break;
                default:
                    continue;
            }
            rig.set_bone_pose(joint.index, pose);
        }
    }
}
