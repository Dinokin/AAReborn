namespace
{
    struct SliderTransform
    {
        Vector3 scale, rotation, translation;
    };

    enum class SliderOperation : int
    {
        add = 0,
        multiply = 1,
        divide = 2
    };

    struct SliderPreview
    {
        SliderTransform baseline, factors, delta;
        Basis offset;
        int frame;
    };

    struct SliderResult
    {
        Transform3D modifier;
        Vector3 translation;
    };

    static_assert(sizeof(SliderTransform) == 36 && sizeof(SliderPreview) == 148 && sizeof(SliderResult) == 60);

    Vector3 replace_zero(Vector3 axes, float fallback)
    {
        for (auto i = 0; i < 3; ++i)
        {
            if (axes[i] == 0)
                axes[i] = fallback;
        }

        return axes;
    }

    int adjust_slider(SliderTransform& target, const SliderTransform& change, SliderOperation operation)
    {
        switch (operation)
        {
            case SliderOperation::add:
                target.scale += change.scale;
                target.translation += change.translation;
                break;
            case SliderOperation::multiply:
                target.scale *= replace_zero(change.scale, 1);
                target.translation *= replace_zero(change.translation, 1);
                break;
            case SliderOperation::divide:
                target.scale /= replace_zero(change.scale, 1);
                target.translation /= replace_zero(change.translation, 1);
                break;
            default:
                return 0;
        }

        target.rotation += change.rotation;
        return 1;
    }

    void compose_slider(const SliderTransform& slider, int frame, Transform3D& transform)
    {
        constexpr auto minimum_frame_scale = .0001f;
        const auto scale = frame ? replace_zero(slider.scale, minimum_frame_scale) : slider.scale;
        transform = Transform3D(Basis::from_euler(slider.rotation).scaled_local(scale), slider.translation);
    }

    void preview_slider(const SliderPreview& input, SliderResult& result)
    {
        const auto translation = input.delta.translation * input.factors.translation;
        const SliderTransform slider {input.baseline.scale + input.delta.scale * input.factors.scale, input.baseline.rotation + input.delta.rotation, input.baseline.translation + translation};
        compose_slider(slider, input.frame, result.modifier);
        result.translation = input.frame ? Vector3() : input.offset.xform(translation);
    }

    struct SliderChange
    {
        SliderTransform adjustment;
        int target;
        SliderOperation operation;
    };

    struct SliderTarget
    {
        SliderTransform combined;
        Transform3D pose;
    };

    static_assert(sizeof(SliderChange) == 44 && sizeof(SliderTarget) == 84);

    struct SliderLayout
    {
        int count, frame;
    };

    int slider_modifiers(const SliderChange* changes, int count, SliderTarget* targets, SliderLayout layout)
    {
        for (auto i = 0; i < count; ++i)
        {
            const auto& change = changes[i];
            if (static_cast<unsigned>(change.target) >= static_cast<unsigned>(layout.count) || !adjust_slider(targets[change.target].combined, change.adjustment, change.operation))
                return 0;
        }

        for (auto i = 0; i < layout.count; ++i)
            compose_slider(targets[i].combined, layout.frame, targets[i].pose);

        return 1;
    }
}
