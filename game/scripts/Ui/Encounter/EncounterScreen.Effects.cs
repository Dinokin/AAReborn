using AAReborn.AssetLoading;
using AAReborn.Audio.Encounter;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Models;
using AAReborn.Gameplay.Encounters;
using Godot;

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

    private void BeginOutsideFinishEffect(EncounterStyle style, bool initiatorWasPrimary, LiquidEmitter emitter, LiquidEmitter? condomEmitter)
    {
        _liquidEmitter = emitter;
        _condomEmitter = condomEmitter;
        _liquidSpeaker = _encounterSpeakers.FirstOrDefault(speaker => ReferenceEquals(speaker.Member, _liquidMember));
        _liquidShotIndex = 0;
        _liquidTime = 0;
        Session.EnterRenderedFinish(style, EncounterClimaxMode.Outside);
        Session.CompleteClimax(style, initiatorWasPrimary);
        OutsideFinishEffectActive = true;
        RefreshPreferenceHearts();
        EncounterAudioOutsideFinish();
        ReleaseEndingControls();
    }

    private static LiquidEmitter PrepareLiquidEmitter(bool condom)
    {
        Assets assets = Assets.Instance;
        OriginalEncounterCatalog.LiquidEmitterDefinition definition = OriginalEncounterCatalog.LoadLiquidEmitter(condom, assets.ReadMember);
        LiquidAsset[] models = Array.ConvertAll(definition.Assets, LoadAsset);
        var parameters = new CharacterLiquidEffect.LaunchParameters(definition.MinimumSpeed, definition.MaximumSpeed, definition.YawSpread, definition.PitchSpread, definition.Tail, definition.AttractStart);

        return new LiquidEmitter(definition, models, parameters, condom);

        LiquidAsset LoadAsset(OriginalEncounterCatalog.LiquidAssetReference reference)
        {
            byte[] meshBytes = assets.ReadMember(OriginalEncounterCatalog.LiquidModelArchive, reference.ModelMember) ?? throw new FileNotFoundException($"The original liquid model '{reference.Name}' is missing.");
            byte[] physicsBytes = assets.ReadMember(OriginalEncounterCatalog.LiquidModelArchive, reference.PhysicsMember) ?? throw new FileNotFoundException($"The original liquid physics '{reference.Name}' is missing.");
            XxModel mesh = assets.ReadModel(meshBytes);
            var physics = BpsModel.Read(physicsBytes);
            BpsBody[] bodies = Array.ConvertAll(physics.Bodies, ApplyGravity);

            return new LiquidAsset(mesh, physics with { Bodies = bodies });
        }

        BpsBody ApplyGravity(BpsBody body) => body with { Gravity = -definition.Gravity, LocalGravity = false };
    }

    private void TickOutsideFinishEffect(double delta)
    {
        if (!OutsideFinishEffectActive)
            return;

        if (!_outsideFinishCovered && _liquidMember.Liquid.Covered)
        {
            _outsideFinishCovered = true;
            _motion.StartOutsideFinish(_outsideFinishAlternateSlot, Session.PlaybackRoles);
            _elapsed = 0;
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
    }

    private void CancelOutsideFinishEffect()
    {
        OutsideFinishEffectActive = false;
    }

    private void LaunchLiquidShot(LiquidEmitter emitter, OriginalEncounterCatalog.LiquidShot shot)
    {
        Node3D targetModel = _liquidTarget.GetNode<Node3D>("CharacterModel");
        var viewport = (SubViewport)_camera.GetViewport();
        Vector2 localMouse = GetLocalMousePosition() / Size * viewport.Size;
        Vector3 direction = _camera.ProjectRayNormal(localMouse);
        var forward = Basis.LookingAt(direction, Vector3.Up, true);
        OriginalEncounterCatalog.LiquidEmitterDefinition definition = emitter.Definition;
        float yaw = definition.Yaw + (Random.Shared.NextSingle() * 2 - 1) * definition.YawRandom;
        float elevation = definition.Elevation + shot.Elevation + (Random.Shared.NextSingle() * 2 - 1) * definition.ElevationRandom;
        float roll = (Random.Shared.NextSingle() * 2 - 1) * definition.RollRandom;
        float pitchRadians = Mathf.DegToRad(-elevation);
        float yawRadians = Mathf.DegToRad(yaw);
        float rollRadians = Mathf.DegToRad(roll);
        var angles = new Vector3(pitchRadians, yawRadians, rollRadians);
        Basis basis = forward * Basis.FromEuler(angles);
        Vector3 position = _camera.GlobalTransform * definition.Origin;
        var launch = new Transform3D(basis, position);
        Transform3D local = targetModel.GlobalTransform.AffineInverse() * launch;
        Vector3 velocity = basis.Z * shot.Speed;
        LiquidAsset asset = emitter.Assets[Random.Shared.Next(emitter.Assets.Length)];
        var effect = CharacterLiquidEffect.Launch(asset.Mesh, asset.Physics, targetModel, _liquidMember.Liquid, local, velocity, emitter.Parameters, emitter.Condom, OnLiquidHit);
        targetModel.AddChild(effect);
    }

    private void OnLiquidHit()
    {
        Session.ObserveLiquidHit(_liquidMember.Liquid.Covered);

        if (_liquidSpeaker is { } speaker)
            PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Splash);
    }

    private sealed record LiquidAsset(XxModel Mesh, BpsModel Physics);

    private sealed record LiquidEmitter(OriginalEncounterCatalog.LiquidEmitterDefinition Definition, LiquidAsset[] Assets, CharacterLiquidEffect.LaunchParameters Parameters, bool Condom);
}