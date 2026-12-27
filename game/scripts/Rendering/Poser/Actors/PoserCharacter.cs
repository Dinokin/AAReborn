using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Poser;
using AAReborn.Rendering.Characters;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Materials;
using Godot;

namespace AAReborn.Rendering.Poser.Actors;

internal sealed partial class PoserCharacter : Node3D
{
    // XA's reference pose supplies the joint spacing for motion retargeting. Apply the saved still after binding.
    private const int ReferenceClip = 0;

    internal CharacterModel.MotionRig SequenceRig { get; private set; } = null!;
    internal CharacterSkeleton Rig => SequenceRig.Body;
    internal CreatorDocument Document { get; private init; } = null!;

    internal static PoserCharacter Create(CreatorDocument document, PoserItem item, CharacterLightingBinding lighting, PoserOutfit? custom)
    {
        int previousStyle = document.StyleIndex;
        document.SelectStyle((uint)item.StyleIndex < document.StyleCount ? item.StyleIndex : 0);

        var actor = new PoserCharacter
        {
            Document = document
        };

        try
        {
            if (custom is not null && custom.Gender != document.Gender)
                throw new InvalidDataException("Incompatible outfit.");

            RosterMember member = document.ToMember(Path.GetFileName(item.Source));
            WardrobeOutfit outfit = custom?.Outfit ?? document.Wardrobe[(int)item.Outfit];
            OutfitEdits edits = item.CurrentOutfit;

            actor.Outfit = edits.Garments is { } garments
                ? outfit with
                {
                    Garments = garments
                }
                : outfit;

            member.Wardrobe![(int)item.Outfit] = actor.Outfit;
            actor.Clothing = ResolveClothing(document, actor.Outfit, item.Clothing);
            PoserPose pose = item.Pose;

            actor._skinLiquid = member.Liquid.Skin;

            var controls = new CharacterModel.PreviewBinding(null, ReferenceClip, null)
            {
                BindPhotoFace = setter => actor._setFace = setter,
                EmoteFrames = new Dictionary<string, string>(StringComparer.Ordinal),
                SequencePlayback = true
            };

            CharacterModel.BuildResult built = CharacterModel.Build(member, (int)item.Outfit, edits.Outdoor, CharacterModel.WardrobePreviewMode.Poser, null, bindFaceAnimation: animate => actor._animateFace = animate, lighting: lighting, previewOutfit: CharacterModel.EncounterOutfit.ForPreview(actor.Clothing), previewBinding: controls);
            actor.AddChild(built.Model);

            if (item.BodyEffects != default)
                actor.ApplyEffects(default, item.BodyEffects);

            actor.SequenceRig = built.MotionRig!;

            actor._animation = built.EditorAnimation ?? throw new InvalidDataException("The character's base pose animation is missing.");

            if (actor._setFace is null || actor._animateFace is null)
                throw new InvalidDataException("The character's face animation is missing.");

            actor.LastClip = built.LastEditorPoseNumber;

            if ((uint)pose.Clip > (uint)actor.LastClip)
                throw new InvalidDataException($"The card does not contain base pose {pose.Clip}.");

            actor._animation.PhotoJoints = actor.Adjustments;
            actor._animation.ProcessMode = ProcessModeEnum.Disabled;

            actor.BindMeshes(built.Model, edits, controls.EmoteFrames);
            actor.ApplyFaceVisibility(item.FaceOptions);

            if (item.Lighting is not null)
                actor.ApplyLighting(item.Lighting);

            return actor;
        }
        catch
        {
            document.SelectStyle(previousStyle);
            actor.Free();

            throw;
        }
    }
}