using Godot;
using AAReborn.AssetLoading;
using AAReborn.Audio.Encounter;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Models;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Ui.Encounter;

public partial class EncounterScreen
{
    private sealed record LiquidAsset(XxModel Mesh, BpsModel Physics);
    private sealed record LiquidEmitter(
        OriginalEncounterCatalog.LiquidEmitterDefinition Definition,
        LiquidAsset[] Assets,
        CharacterLiquidEffect.LaunchParameters Parameters,
        bool Condom);
    private LiquidEmitter _liquidEmitter = null!;
    private LiquidEmitter? _condomEmitter;
    private Node3D _liquidTarget = null!;
    private RosterMember _liquidMember = null!;
    private EncounterSpeaker? _liquidSpeaker;
    private bool _outsideFinishEffectActive;
    private bool _outsideFinishCovered;
    private int _outsideFinishAlternateSlot;
    private int _liquidShotIndex;
    private double _liquidTime;

    private bool OutsideFinishEffectActive => _outsideFinishEffectActive;

    private void BeginOutsideFinishEffect(EncounterStyle style, bool initiatorWasPrimary, LiquidEmitter emitter, LiquidEmitter? condomEmitter)
    {
        _liquidEmitter = emitter;
        _condomEmitter = condomEmitter;
        _liquidSpeaker = _encounterSpeakers.FirstOrDefault(
            speaker => speaker.Member.Gender == 1);
        var participant = Session.Initiator.Gender == 1 ? _motion.Initiator : _motion.Recipient;
        _liquidTarget = participant.GetNode<Node3D>("CharacterModel");
        _liquidShotIndex = 0;
        _liquidTime = 0;
        Session.EnterRenderedFinish(style, EncounterClimaxMode.Outside);
        Session.CompleteClimax(style, initiatorWasPrimary);
        _outsideFinishEffectActive = true;
        RefreshPreferenceHearts();
        EncounterAudioOutsideFinish();
        ReleaseEndingControls();
    }

    private static LiquidEmitter PrepareLiquidEmitter(bool condom)
    {
        var assets = Assets.Instance;
        var definition = OriginalEncounterCatalog.LoadLiquidEmitter(condom, assets.ReadMember);
        var models = Array.ConvertAll(definition.Assets, LoadAsset);
        var parameters = new CharacterLiquidEffect.LaunchParameters(
            definition.MinimumSpeed, definition.MaximumSpeed, definition.YawSpread, definition.PitchSpread, definition.Tail, definition.AttractStart);

        return new(definition, models, parameters, condom);

        LiquidAsset LoadAsset(OriginalEncounterCatalog.LiquidAssetReference reference)
        {
            var meshBytes = assets.ReadMember(OriginalEncounterCatalog.LiquidModelArchive, reference.ModelMember) ??
                throw new FileNotFoundException($"The original liquid model '{reference.Name}' is missing.");
            var physicsBytes = assets.ReadMember(OriginalEncounterCatalog.LiquidModelArchive, reference.PhysicsMember) ??
                throw new FileNotFoundException($"The original liquid physics '{reference.Name}' is missing.");
            var mesh = assets.ReadModel(meshBytes);
            var physics = BpsModel.Read(physicsBytes);
            var bodies = Array.ConvertAll(physics.Bodies, ApplyGravity);

            return new(mesh, physics with
            {
                Bodies = bodies
            });
        }

        BpsBody ApplyGravity(BpsBody body)
        {
            return body with
            {
                Gravity = -definition.Gravity,
                LocalGravity = false
            };
        }
    }

    private void TickOutsideFinishEffect(double delta)
    {
        if (!_outsideFinishEffectActive)
        {
            return;
        }

        if (!_outsideFinishCovered && _liquidMember.Liquid.Covered)
        {
            _outsideFinishCovered = true;
            _motion.StartOutsideFinish(_outsideFinishAlternateSlot, Session.PlaybackRoles);
            _elapsed = 0;
        }
        var shots = _liquidEmitter.Definition.Shots;
        if (_liquidShotIndex == shots.Count)
        {
            return;
        }

        _liquidTime += delta;
        if (_condomEmitter is { } condom)
        {
            var shot = condom.Definition.Shots[0];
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
            var shot = shots[_liquidShotIndex++];
            for (int launchIndex = 0; launchIndex < _liquidEmitter.Definition.LaunchesPerShot; launchIndex++)
                LaunchLiquidShot(_liquidEmitter, shot);
        }
    }

    private void CancelOutsideFinishEffect()
    {
        _outsideFinishEffectActive = false;
    }

    private void LaunchLiquidShot(LiquidEmitter emitter, OriginalEncounterCatalog.LiquidShot shot)
    {
        var participant = Session.Initiator.Gender == 1 ? _motion.Initiator : _motion.Recipient;
        _liquidTarget = participant.GetNode<Node3D>("CharacterModel");
        var viewport = (SubViewport)_camera.GetViewport();
        var localMouse = GetLocalMousePosition() / Size * viewport.Size;
        var direction = _camera.ProjectRayNormal(localMouse);
        var forward = Basis.LookingAt(direction, Vector3.Up, useModelFront: true);
        var definition = emitter.Definition;
        float yaw = definition.Yaw + (Random.Shared.NextSingle() * 2 - 1) * definition.YawRandom;
        float elevation = definition.Elevation + shot.Elevation + (Random.Shared.NextSingle() * 2 - 1) * definition.ElevationRandom;
        float roll = (Random.Shared.NextSingle() * 2 - 1) * definition.RollRandom;
        float pitchRadians = Mathf.DegToRad(-elevation);
        float yawRadians = Mathf.DegToRad(yaw);
        float rollRadians = Mathf.DegToRad(roll);
        var angles = new Vector3(pitchRadians, yawRadians, rollRadians);
        var basis = forward * Basis.FromEuler(angles);
        var position = _camera.GlobalTransform * definition.Origin;
        var launch = new Transform3D(basis, position);
        var local = _liquidTarget.GlobalTransform.AffineInverse() * launch;
        var velocity = basis.Z * shot.Speed;
        var asset = emitter.Assets[Random.Shared.Next(emitter.Assets.Length)];
        var effect = CharacterLiquidEffect.Launch(
            asset.Mesh,
            asset.Physics,
            _liquidTarget,
            _liquidMember.Liquid,
            local,
            velocity,
            emitter.Parameters,
            emitter.Condom,
            OnLiquidHit);
        _liquidTarget.AddChild(effect);
    }

    private void OnLiquidHit()
    {
        Session.ObserveLiquidHit(_liquidMember.Liquid.Covered);
        if (_liquidSpeaker is { } speaker)
        {
            PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Splash);
        }
    }
}
