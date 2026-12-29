using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Materials;
using AAReborn.Settings;
using Godot;
using CharacterPhysics = AAReborn.Rendering.Characters.Shared.Physics.CharacterPhysics;
using CharacterShadows = AAReborn.Rendering.Characters.Shared.Materials.CharacterShadows;
using JoltGarment = AAReborn.Rendering.Characters.Shared.Physics.JoltGarment;
using OrderedCharacterMesh = AAReborn.Rendering.Characters.Shared.Materials.OrderedCharacterMesh;

namespace AAReborn.Rendering.Characters.HighDetail;

public partial class CharacterPreview
{
    private const int RestingConversationClip = -1;
    private OpeningModel? _opening;
    private CampusAssetWorker? _openingWorker;

    internal bool PendingOpeningFit => _conversationPhysics?.Cloth is { AwaitingPose: true };

    internal bool SettlingOpeningFit => _conversationPhysics?.Cloth?.Runtime?.WarmingGarment == true;

    internal void SetOpeningSimulation(bool enabled)
    {
        _conversationPhysics!.Hair.Body.SetProcess(enabled);
        _model!.GetNodeOrNull<CharacterConversationAnimation>("ConversationAnimation")?.SetProcess(enabled);
    }

    internal void SettleOpeningFit()
    {
        CharacterPhysics physics = _conversationPhysics!;
        JoltGarment cloth = physics.Cloth!;
        cloth.Prepare();
        cloth.Runtime?.Simulate(physics.Hair.Body, 0, true);
    }

    internal void RenderConversationOpening()
    {
        // Shared previews normally hide both models when their dialogue layer is hidden.
        if (_secondParticipant is { } second)
        {
            _model?.Show();
            second._model?.Show();
        }

        RenderOnce();
    }

    internal void AcceptOpening(OpeningModel? opening)
    {
        if (opening is null)
            return;

        if (opening.Profile == LightingProfile)
            _opening = opening;
        else
            opening.Dispose();
    }

    internal bool PreparingOpening(RosterMember member, CharacterAppearanceState appearance, CampusFootwearMode footwear, CharacterModel.PreparedEncounterModels sources)
    {
        if (_opening is not null)
            return false;

        if (_openingWorker is null)
        {
            if (!sources.Matches(member, appearance.ResolveStyle(member)))
                return false;

            var request = new OpeningModel(member, appearance, footwear, LightingProfile!.Value);

            // Only campus residents share their source buffers with a live actor.
            CharacterModel.PreparedEncounterModels snapshot = sources.Rendered is null ? sources : sources.SnapshotCampus();
            _openingWorker = new CampusAssetWorker(Assets.Instance);
            _openingWorker.TryPrepare(() => request.Build(snapshot), AcceptOpening);
        }

        _openingWorker.InstallPrepared();

        if (_openingWorker.Busy)
            return true;

        _openingWorker.Dispose();
        _openingWorker = null;

        return false;
    }

    internal void SampleConversationOpeningPose()
    {
        if (PreviewAvailable)
            _model!.GetNodeOrNull<CharacterConversationAnimation>("ConversationAnimation")?.RefreshPose();
    }

    internal sealed class OpeningModel(RosterMember member, CharacterAppearanceState appearance, CampusFootwearMode footwear, int profile) : IDisposable
    {
        private readonly CharacterModel.ConversationClothing _clothing = new(appearance.Clothing, footwear, null, appearance.Skirt);
        internal Action<float, float, double>? Face;
        internal Action<Func<int, Vector3?>?>? Gaze;
        internal Action<byte[], AauTanEdits>? Palette;
        internal int Profile { get; } = profile;
        internal CharacterLightingState Lighting { get; private set; } = null!;
        internal Transform3D? ShadowTransform { get; private set; }
        private bool Shadows { get; } = GameSettings.ShadowsEnabled;
        internal CharacterModel.BuildResult Built { get; private set; }

        public void Dispose()
        {
            Built.Model.Free();
        }

        internal OpeningModel Build(CharacterModel.PreparedEncounterModels snapshot)
        {
            var presentation = new CharacterModel.ConversationPresentation(_clothing, null)
            {
                Appearance = appearance with
                {
                    Skirt = null
                },
                Detached = true
            };

            Lighting = CharacterLightingState.Load(Profile);
            ShadowTransform = CharacterShadows.DirectionalTransform(Lighting.ShadowDirection);
            var lighting = new CharacterLightingBinding(Lighting, Lighting);
            Built = CharacterModel.Build(member, (int)appearance.Outfit, footwear == CampusFootwearMode.Outdoor, CharacterModel.WardrobePreviewMode.ReadOnly, RestingConversationClip, bindFaceAnimation: animate => Face = animate, bindGazeTarget: setter => Gaze = setter, bindPalette: update => Palette = update, lighting: lighting, conversation: presentation, preparedModels: snapshot);

            try
            {
                JoltGarment? cloth = Built.Model.GetNode<CharacterPhysics>("CharacterPhysics").Cloth;
                cloth?.PrepareBinding(false);
                OrderedCharacterMesh.PrepareDraws(Built.Model, cloth, Shadows && ShadowTransform is not null);

                return this;
            }
            catch
            {
                Dispose();

                throw;
            }
        }

        internal bool Matches(RosterMember selected, int outfit, CharacterModel.ConversationClothing? clothing) => ReferenceEquals(member, selected) && (int)appearance.Outfit == outfit && clothing == _clothing && Built.Partner!.Matches(member, selected.ActiveAauAppearance);
    }
}