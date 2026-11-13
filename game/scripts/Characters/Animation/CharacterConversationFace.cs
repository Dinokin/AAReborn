using Godot;

// The face remains on its original joint hierarchy. Effects therefore share the
// same authored/card-adjusted frame transforms as the face, rather than floating
// over a baked portrait when the eyes or head move.
internal sealed class CharacterConversationFace
{
    private readonly Node3D _model;
    private readonly Skeleton3D _rig;
    private readonly Skeleton3D _body;
    private readonly CharacterConversationGaze? _gaze;
    private readonly CharacterConversationGaze.RoutingTable? _routing;
    private readonly CharacterConversationGaze.LookTargets _eyeTargets;
    private readonly CharacterConversationGaze.LookTargets _neckTargets;
    private CharacterConversationGaze.Routing _route;
    private readonly CharacterFaceEffects _effects;
    private readonly MeshInstance3D[] _meshes;
    private readonly NativeEyeHighlight _highlight = new();
    private readonly CharacterMouthVariation _mouth = new();
    private readonly CharacterConversationGaze.MillisecondDelta _mouthMilliseconds = new();
    private CharacterFaceExpression _state = new(
        0,
        9,
        0,
        0,
        false);
    internal Func<int, Vector3?>? OtherCharacterFrame
    {
        get; set;
    }

    internal CharacterConversationFace(
        Node3D model,
        Skeleton3D rig,
        Skeleton3D body,
        IEnumerable<MeshInstance3D> meshes,
        CharacterConversationGaze? gaze,
        CharacterConversationGaze.RoutingTable? routing,
        CharacterConversationGaze.LookTargets eyeTargets,
        CharacterConversationGaze.LookTargets neckTargets)
    {
        _model = model;
        _rig = rig;
        _body = body;
        _meshes = meshes.ToArray();
        _effects = new(_meshes);
        _gaze = gaze;
        _routing = routing;
        _eyeTargets = eyeTargets;
        _neckTargets = neckTargets;
    }

    internal void Select(CharacterFaceExpression state)
    {
        // 472290 skips both setters for out-of-range values (one installed
        // line uses 5); it does not clear an effect left by the previous line.
        if ((uint)state.TearMode >= 4)
        {
            state = state with
            {
                TearMode = _state.TearMode
            };
        }
        else
        {
            _highlight.Restart(); // 50C0E0 restarts at25ms, retaining the alternating phase.
        }

        _state = state;
        if (_gaze is not null && _routing is not null)
        {
            _route = _gaze.SelectSelection(
                _routing,
                state.Gaze,
                true,
                state.EyeOpenness);
        }

        _effects.Retarget(_meshes);
        _effects.Apply(state.Blush, state.BlushLines, state.TearMode == 0 && state.Tears ? 1 : state.TearMode);
        foreach (var mesh in _meshes)
        {
            if (mesh.Name.ToString().Contains("_O_mehi", StringComparison.Ordinal))
            {
                mesh.Visible = state.EyeHighlights;
            }
        }
    }

    internal bool ConstrainNeck(Dictionary<string, Transform3D> locals,
        Dictionary<string, Transform3D> frames, double delta)
    {
        if (_gaze is null || !TryTarget(out var target))
        {
            return false;
        }

        int bone = _body.FindBone(_gaze.NeckName);
        if (bone < 0 || !frames.TryGetValue(_gaze.NeckName, out var global))
        {
            return false;
        }

        int parent = _body.GetBoneParent(bone);
        var parentGlobal = parent < 0 ? Transform3D.Identity
            : frames.GetValueOrDefault(_body.GetBoneName(parent), _body.GetBoneGlobalPose(parent));
        var authored = parentGlobal.AffineInverse() * global;
        var anchor = frames.GetValueOrDefault("a01_J_Spin_020", Transform3D.Identity);
        target = CharacterConversationGaze.ResolveTarget(
            _route.NeckTarget,
            target,
            _neckTargets,
            anchor,
            OtherFrame);
        locals[_gaze.NeckName] = _gaze.UpdateNeck(
            authored,
            parentGlobal,
            target,
            delta);

        return true;
    }

    internal void Apply(
        float eyes,
        float mouth,
        double delta,
        CharacterFaceAnimation? animation,
        float eyeBlend = 1,
        float mouthBlend = 1,
        float browBlend = 1)
    {
        animation?.Apply(
            eyes,
            mouth,
            eyeBlend,
            mouthBlend,
            browBlend);
        int brow = _rig.FindBone(CharacterAppearanceMotion.BrowBone);
        if (brow >= 0 && animation is not null)
        {
            _rig.SetBonePose(brow, animation.GetBrowPose(eyes, _rig.GetBoneRest(brow)));
        }

        if (_gaze is not null && TryTarget(out var target))
        {
            int right = _rig.FindBone(_gaze.RightEyeName), left = _rig.FindBone(_gaze.LeftEyeName);
            if (right >= 0 && left >= 0)
            {
                int center = Enumerable.Range(0, _rig.GetBoneCount()).FirstOrDefault(
                    bone => _rig.GetBoneName(bone)
                        .ToString()
                        .EndsWith("_J_meC", StringComparison.Ordinal),
                    -1);
                var anchor = center < 0 ? Transform3D.Identity : Parent(center) *
                    new Transform3D(Basis.Identity, _rig.GetBoneRest(center).Origin);
                target = CharacterConversationGaze.ResolveTarget(
                    _route.EyeTarget,
                    target,
                    _eyeTargets,
                    anchor,
                    OtherFrame);
                var poses = _gaze.UpdateEyes(
                    _rig.GetBoneRest(right),
                    Parent(right),
                    _rig.GetBoneRest(left),
                    Parent(left),
                    target,
                    delta,
                    _state.EyeOpenness);
                _rig.SetBonePose(right, poses.Right);
                _rig.SetBonePose(left, poses.Left);
                CopyEyeOrientation(_gaze.RightEyeName, poses.Right.Basis);
                CopyEyeOrientation(_gaze.LeftEyeName, poses.Left.Basis);
            }
        }

        float width = _mouth.Sample((int)Math.Min(_mouthMilliseconds.Advance(delta), int.MaxValue),
            _state.MouthWidthMaximum, _state.MouthWidthMinimum);
        float shimmer = CharacterFaceEffects.HighlightShimmer(_state.TearMode) ? _highlight.Update(delta) : 0;
        for (int bone = 0; bone < _rig.GetBoneCount(); bone++)
        {
            string name = _rig.GetBoneName(bone);
            if (name.EndsWith("_J_sita00", StringComparison.Ordinal) || name.EndsWith("_J_kuti", StringComparison.Ordinal))
            {
                var pose = _rig.GetBoneRest(bone);
                pose.Basis *= Basis.FromScale(new Vector3(width, 1, 1));
                _rig.SetBonePose(bone, pose);
            }
            else if (IsNumbered(name, "_O_meL") || IsNumbered(name, "_O_meR"))
            {
                var pose = _rig.GetBoneRest(bone);
                _rig.SetBonePose(bone, CharacterConversationGaze.EyeExpressionScale(pose, _state.NarrowEyes ? 1 : 0));
            }
            else if (IsNumbered(name, "_O_mehiL") || IsNumbered(name, "_O_mehiR"))
            {
                var pose = _rig.GetBoneRest(bone);
                if (CharacterFaceEffects.HighlightShimmer(_state.TearMode))
                {
                    pose.Origin.X += shimmer;
                }

                _rig.SetBonePose(bone, pose);
            }
        }
    }

    private Transform3D Parent(int bone)
    {
        return _rig.GetBoneParent(bone) is var parent && parent >= 0
        ? _rig.GetBoneGlobalPose(parent) : Transform3D.Identity;
    }

    private void CopyEyeOrientation(string observationFrame, Basis orientation)
    {
        // 5CB732..5CB7B9 copies the observation frame's 3x3 matrix into
        // its sibling sisen frame, which actually owns the iris hierarchy.
        int bone = _rig.FindBone(observationFrame.Replace("_N_kansoku", "_N_sisen", StringComparison.Ordinal));
        if (bone < 0)
        {
            return;
        }

        var pose = _rig.GetBoneRest(bone);
        pose.Basis = orientation;
        _rig.SetBonePose(bone, pose);
    }

    private Vector3? OtherFrame(int index)
    {
        return OtherCharacterFrame?.Invoke(index) is { } world
        ? _model.ToLocal(world) : null;
    }

    private bool TryTarget(out Vector3 target)
    {
        if (_model.IsInsideTree() && _model.GetViewport().GetCamera3D() is { } camera)
        {
            target = _model.ToLocal(camera.GlobalPosition);

            return true;
        }
        target = default;

        return false;
    }

    private static bool IsNumbered(string name, string part)
    {
        return name.Length > part.Length && name.EndsWith(part + name[^1], StringComparison.Ordinal) && name[^1] is >= '0' and <= '3';
    }
}
