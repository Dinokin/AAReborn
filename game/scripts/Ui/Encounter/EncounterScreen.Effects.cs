using AAReborn.AssetLoading;
using AAReborn.Audio.Encounter;
using AAReborn.Characters;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Native;
using AAReborn.Rendering.Characters.Shared.Physics;
using Godot;
using CharacterLiquidEffect = AAReborn.Rendering.Characters.Shared.Physics.CharacterLiquidEffect;

namespace AAReborn.Ui.Encounter;

public partial class EncounterScreen
{
    private LiquidEmitter? _condomEmitter;
    private LiquidEmitter _liquidEmitter = null!;
    private RosterMember _liquidMember = null!;
    private int _liquidShotIndex;
    private EncounterSpeaker? _liquidSpeaker;
    private Node3D _liquidTarget = null!;
    private double _liquidTime;
    private int _outsideFinishAlternateSlot;
    private bool _outsideFinishCovered;

    private bool OutsideFinishEffectActive { get; set; }

    private bool OutsideShotsPending => OutsideFinishEffectActive && _liquidShotIndex < _liquidEmitter.Definition.Shots.Count;

    private void BeginOutsideFinishEffect(LiquidEmitter emitter, LiquidEmitter? condomEmitter)
    {
        _liquidEmitter = emitter;
        _condomEmitter = condomEmitter;
        _liquidSpeaker = _encounterSpeakers.FirstOrDefault(speaker => ReferenceEquals(speaker.Member, _liquidMember));
        _liquidShotIndex = 0;
        _liquidTime = 0;
        OutsideFinishEffectActive = true;

        // DEVIATION: the original follows the cursor. On mobile a draggable ring supplies the aim between touches.
        if (OS.HasFeature("mobile") && !UsesEncounterAi && emitter.Definition.Shots.Count > 0)
            ShowAimIndicator();

        RefreshPreferenceHearts();
        EncounterAudioOutsideFinish();
        RefreshEndingControls();
    }

    private static LiquidEmitter PrepareLiquidEmitter(bool condom)
    {
        Assets assets = Assets.Instance;
        OriginalEncounterCatalog.LiquidEmitterDefinition definition = OriginalEncounterCatalog.LoadLiquidEmitter(condom, assets.ReadMember);
        LiquidAsset[] models = Array.ConvertAll(definition.Assets, LoadAsset);

        return new LiquidEmitter(definition, models, condom);

        LiquidAsset LoadAsset(OriginalEncounterCatalog.LiquidAssetReference reference)
        {
            byte[] meshBytes = assets.ReadMember(OriginalEncounterCatalog.LiquidModelArchive, reference.ModelMember) ?? throw new FileNotFoundException($"The original liquid model '{reference.Name}' is missing.");
            byte[] physicsBytes = assets.ReadMember(OriginalEncounterCatalog.LiquidModelArchive, reference.PhysicsMember) ?? throw new FileNotFoundException($"The original liquid physics '{reference.Name}' is missing.");
            XxModel mesh = assets.ReadModel(meshBytes);

            return new LiquidAsset(mesh, BpsModel.Read(physicsBytes));
        }
    }

    private void TickOutsideFinishEffect(double delta)
    {
        if (!OutsideFinishEffectActive)
            return;

        if (!_outsideFinishCovered && _liquidMember.Liquid.Covered)
        {
            _outsideFinishCovered = true;
            _motion.StartOutsideFinish(_outsideFinishAlternateSlot, Session.PlaybackRoles);
            _clock.Elapsed = 0;
        }

        List<OriginalEncounterCatalog.LiquidShot> shots = _liquidEmitter.Definition.Shots;

        if (_liquidShotIndex == shots.Count)
            return;

        _liquidTime += delta;

        if (_condomEmitter is { } condom)
        {
            OriginalEncounterCatalog.LiquidShot shot = condom.Definition.Shots[0];

            if (_liquidTime >= shot.Time)
            {
                LaunchLiquidShot(condom, shot);
                _condomEmitter = null;
                _liquidTime = 0;
            }

            return;
        }

        while (_liquidShotIndex < shots.Count && shots[_liquidShotIndex].Time <= _liquidTime)
        {
            OriginalEncounterCatalog.LiquidShot shot = shots[_liquidShotIndex++];

            for (var launchIndex = 0; launchIndex < _liquidEmitter.Definition.LaunchesPerShot; launchIndex++)
                LaunchLiquidShot(_liquidEmitter, shot);
        }

        if (_liquidShotIndex == shots.Count)
            HideAimIndicator();
    }

    private void CancelOutsideFinishEffect()
    {
        OutsideFinishEffectActive = false;
        HideAimIndicator();
    }

    private void LaunchLiquidShot(LiquidEmitter emitter, OriginalEncounterCatalog.LiquidShot shot)
    {
        Node3D targetModel = _liquidTarget.GetNode<Node3D>("CharacterModel");
        var viewport = (SubViewport)_camera.GetViewport();
        Vector2 aim = (_touchAim ?? GetLocalMousePosition() / Size) * viewport.Size;
        OriginalEncounterCatalog.LiquidEmitterDefinition definition = emitter.Definition;

        var launch = new NativePlayback.Launch
        {
            Camera = _camera.GlobalTransform,
            Target = targetModel.GlobalTransform,
            Origin = definition.Origin,
            Direction = _camera.ProjectRayNormal(aim),
            Yaw = definition.Yaw,
            YawRange = definition.YawRandom,
            Elevation = definition.Elevation,
            Offset = shot.Elevation,
            ElevationRange = definition.ElevationRandom,
            RollRange = definition.RollRandom,
            Speed = shot.Speed
        };

        int assetIndex = launch.Prepare(emitter.Assets.Length);
        LiquidAsset asset = emitter.Assets[assetIndex];
        var effect = CharacterLiquidEffect.Launch(new CharacterLiquidEffect.State(asset.Mesh, asset.Physics, emitter.Condom), targetModel, _liquidMember.Liquid, new CharacterLiquidEffect.Shot(launch.Local, launch.Velocity, definition, OnLiquidHit));
        targetModel.GetNode<Node3D>(CharacterLiquidState.EffectsName).AddChild(effect);
    }

    private void OnLiquidHit()
    {
        Session.ObserveLiquidHit(_liquidMember.Liquid.Covered);

        if (_liquidSpeaker is { } speaker)
            PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Splash);
    }

    private sealed record LiquidAsset(XxModel Mesh, BpsModel Physics);

    private sealed record LiquidEmitter(OriginalEncounterCatalog.LiquidEmitterDefinition Definition, LiquidAsset[] Assets, bool Condom);
}