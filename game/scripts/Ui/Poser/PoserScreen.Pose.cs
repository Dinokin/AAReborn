using System.Collections.Frozen;
using AAReborn.Poser;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Poser.Actors;
using AAReborn.Rendering.Poser.Playback;
using AAReborn.Ui.Editors;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const string PausedEditHint = "Editing holds this frame for this character. Turn on “Enable animation” in Item animation to resume.";

    private static readonly PoseCategory[] PoseCategories =
    [
        new(PoseParts.Torso, "Torso"),
        new(PoseParts.Breasts, "Breasts"),
        new(PoseParts.LeftArm, "Left Arm"),
        new(PoseParts.RightArm, "Right Arm"),
        new(PoseParts.LeftHand, "Left Hand"),
        new(PoseParts.RightHand, "Right Hand"),
        new(PoseParts.LeftLeg, "Left Leg"),
        new(PoseParts.RightLeg, "Right Leg"),
        new(PoseParts.Skirt, "Skirt"),
        new(PoseParts.Wings, "Wings"),
        new(PoseParts.Tail, "Tail"),
        new(PoseParts.Other, "Other"),
        new(PoseParts.Custom, "Custom"),
        new(PoseParts.World, "World bone"),
        new(PoseParts.Face, "Face"),
        new(PoseParts.BasePose, "Base pose"),
        new(PoseParts.Frame, "Frame")
    ];

    private void PoseInspector(PoserCharacter actor)
    {
        PoserPose pose = CurrentItem.Pose;
        Performer? paused = PausedPlayer(Inspected!);
        paused?.CaptureJoints();
        BuildSkeleton(actor, paused);
        SnapControls(actor);

        HBoxContainer actions = EditorToolbar.ToolbarRow(_properties);
        EditorToolbar.ToolbarAction(actions, "Load pose…", "load", ChoosePose);
        EditorToolbar.ToolbarAction(actions, "Save pose…", "save", ChoosePoseDestination);
        Command(actions, "Reset pose", () => ResetPose(actor, false));
        Command(actions, "T-pose", () => ResetPose(actor, true));

        if (paused is not null)
        {
            Wrapped(PausedEditHint);

            return;
        }

        _properties.AddChild(new HSeparator());
        SectionTitle("Animation");
        Number("Base pose", pose.Clip, new NumberRange(0, actor.LastClip, 1), ChangeClip);
        Vector2 range = actor.FrameRange(pose.Clip);
        SliderField("Still frame", pose.Frame, new NumberRange(range.X, range.Y, .1), ChangeFrame);

        Button physics = null!;
        physics = EditorToolbar.PhotoAction(_properties, pose.PhysicsPaused ? "Resume physics" : "Pause physics", TogglePhysics);

        void ChangeFrame(double frame)
        {
            SetCharacterPose(CurrentItem.Pose with
            {
                Frame = (float)frame
            });
        }

        void ChangeClip(double clip)
        {
            SetCharacterPose(CurrentItem.Pose with
            {
                Clip = (int)clip,
                Frame = actor.FrameRange((int)clip).X
            });

            RefreshInspector();
        }

        void TogglePhysics()
        {
            PoserPose pose = CurrentItem.Pose;

            SetCharacterPose(pose.PhysicsPaused
                ? pose with
                {
                    PhysicsPaused = false
                }
                : actor.PausePhysics(pose));

            physics.Text = CurrentItem.Pose.PhysicsPaused ? "Resume physics" : "Pause physics";
        }
    }

    private Performer? PausedPlayer(SceneEntry entry) => _previewing && !_playing && !_scrubbing ? entry.Player : null;

    private void SetCharacterPose(PoserPose pose)
    {
        EditItem(CurrentItem with
        {
            Pose = pose
        });
    }

    private void KeepPausedPose(SceneEntry entry, PhotoFaceSettings face, PoserFaceSample? sample, PoserFaceAdjustments adjustments = default)
    {
        KeepPausedPose(entry, entry.Item.Pose with
        {
            Face = face,
            FaceSample = sample,
            Adjustments = adjustments,
            PhysicsPaused = true,
            Joints = new Dictionary<string, Transform3D>(((PoserCharacter)entry.Visual!).Adjustments, StringComparer.Ordinal)
        });
    }

    private void KeepPausedPose(SceneEntry entry, PoserPose pose)
    {
        PoserPerformance before = _performance!;
        Guid id = entry.Item.Id;

        PoserPerformerTracks disabled = before.Performers[id] with
        {
            Enabled = false
        };

        PoserPerformance after = before with
        {
            Performers = before.Performers.SetItem(id, disabled)
        };

        PoserItem still = entry.VisibleTransform() with
        {
            Pose = pose
        };

        var edit = new StillEdit(entry.Index, entry.Item, still)
        {
            Previous = before,
            Next = after,
            Frame = _frame
        };

        Record(edit);
        ApplyPerformance(after, stills: [still]);
    }

    private void ChoosePose()
    {
        BrowsePose(Inspected!);
    }

    private void ChoosePoseDestination()
    {
        SavePoseAs(Inspected!);
    }

    private void ResetPose(PoserCharacter actor, bool reference)
    {
        PoserPose pose = CurrentItem.Pose;
        int clip = reference ? 0 : pose.Clip;
        float frame = reference ? actor.FrameRange(clip).X : pose.Frame;

        if (pose.Clip == clip && pose.Frame == frame && SameJoints(actor.Adjustments, FrozenDictionary<string, Transform3D>.Empty))
            return;

        actor.Adjustments.Clear();

        if (PausedPlayer(Inspected!) is { } paused)
        {
            KeepPausedPose(Inspected!, Inspected!.CapturePose(paused) with
            {
                Clip = clip,
                Frame = frame
            });
        }
        else
        {
            SetCharacterPose(pose with
            {
                Clip = clip,
                Frame = frame,
                Joints = FrozenDictionary<string, Transform3D>.Empty
            });

            RefreshInspector();
        }
    }

    private sealed record StillEdit(int Index, PoserItem? Before, PoserItem? After) : SceneEdit(Index, Before, After)
    {
        internal required PoserPerformance Previous { get; init; }
        internal required PoserPerformance Next { get; init; }
        internal required double Frame { get; init; }
    }

    private readonly record struct PoseCategory(PoseParts Part, string Title);
}