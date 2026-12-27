using Godot;

namespace AAReborn.Ui.Campus;

internal readonly record struct CampusPointerRay(Vector3 Origin, Vector3 Direction)
{
    private const float MinimumPickHeight = 1;
    private const float BodyPickBottom = 0.16f;
    private const float BodyPickTop = 0.63f;
    private const float BodyPickPadding = 0.10f;
    private const float HeadPickBottom = 0.62f;
    private const float HeadPickPadding = 0.14f;

    internal float PickDistance(Vector3 feet, Vector3 head)
    {
        float height = feet.DistanceTo(head);

        if (height < MinimumPickHeight)
            return float.PositiveInfinity;

        // Use the current rig pose so the hit area tracks walking, sitting and turning.
        Vector3 bodyPickBottomGlobal = feet.Lerp(head, BodyPickBottom);
        Vector3 bodyPickTopGlobal = feet.Lerp(head, BodyPickTop);
        float bodyPickMargin = height * BodyPickPadding;
        float bodyRayEntryDistance = Hit(bodyPickBottomGlobal, bodyPickTopGlobal, bodyPickMargin);
        Vector3 headPickBottomGlobal = feet.Lerp(head, HeadPickBottom);
        float headPickMargin = height * HeadPickPadding;
        float headRayEntryDistance = Hit(headPickBottomGlobal, head, headPickMargin);

        return Mathf.Min(bodyRayEntryDistance, headRayEntryDistance);
    }

    private float Hit(Vector3 bottom, Vector3 top, float padding)
    {
        Vector3 margin = Vector3.One * padding;
        Vector3 min = bottom.Min(top) - margin;
        Vector3 max = bottom.Max(top) + margin;
        float enter = 0;
        float exit = float.PositiveInfinity;

        for (var coordinateAxisIndex = 0; coordinateAxisIndex < 3; coordinateAxisIndex++)
        {
            if (Mathf.IsZeroApprox(Direction[coordinateAxisIndex]))
            {
                if (Origin[coordinateAxisIndex] < min[coordinateAxisIndex] || Origin[coordinateAxisIndex] > max[coordinateAxisIndex])
                    return float.PositiveInfinity;

                continue;
            }

            float near = (min[coordinateAxisIndex] - Origin[coordinateAxisIndex]) / Direction[coordinateAxisIndex];
            float far = (max[coordinateAxisIndex] - Origin[coordinateAxisIndex]) / Direction[coordinateAxisIndex];
            float previousRayEntry = enter;
            float slabEntry = Mathf.Min(near, far);
            enter = Mathf.Max(previousRayEntry, slabEntry);
            float previousRayExit = exit;
            float slabExit = Mathf.Max(near, far);
            exit = Mathf.Min(previousRayExit, slabExit);

            if (enter > exit)
                return float.PositiveInfinity;
        }

        return enter;
    }
}