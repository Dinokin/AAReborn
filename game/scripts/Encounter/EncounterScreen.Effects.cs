using System.Globalization;
using System.Text;
using Godot;

public partial class EncounterScreen
{
    private const string LiquidArchive = "jg2p01_00_00";
    private const double MillisecondsPerSecond = 1000;
    private sealed record LiquidShot(double Time, float Elevation, float Speed);
    private sealed record LiquidAsset(XxModel Mesh, BpsModel Physics);
    private sealed class LiquidEmitter
    {
        internal readonly List<LiquidShot> Shots = [];
        internal LiquidAsset[] Assets = [];
        internal Vector3 Origin;
        internal float Yaw;
        internal float Elevation;
        internal float YawRandom;
        internal float ElevationRandom;
        internal float MinimumSpeed;
        internal float MaximumSpeed;
        internal float Gravity;
        internal float RollRandom;
        internal CharacterLiquidEffect.LaunchParameters Parameters;
        internal int Count;
        internal bool Condom;
    }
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

    private void BeginOutsideFinishEffect()
    {
        _liquidEmitter = ReadLiquidEmitter("H_EjaParam.lst");
        _condomEmitter = Session.Condom && _style?.Category == (int)EncounterStyleCategory.VaginalClimax
            ? ReadLiquidEmitter("H_GomShotParam.lst") : null;
        if (_condomEmitter is { } condom)
        {
            condom.Condom = true;
        }
        _liquidSpeaker = _encounterSpeakers.FirstOrDefault(
            speaker => speaker.Member.Gender == 1);
        var participant = Session.Initiator.Gender == 1 ? _motion.Initiator : _motion.Recipient;
        _liquidTarget = participant.GetNode<Node3D>("CharacterModel");
        _liquidShotIndex = 0;
        _liquidTime = 0;
        _outsideFinishEffectActive = true;
        EncounterAudioOutsideFinish();
        ReleaseEndingControls();
    }

    private static LiquidEmitter ReadLiquidEmitter(string member)
    {
        var bytes = Assets.Instance.ReadMember("jg2p09_00_00", member) ??
            throw new FileNotFoundException("The original outside-finish parameters are missing.");
        var emitter = new LiquidEmitter();
        string[] names = [];
        foreach (string line in Encoding.ASCII.GetString(bytes).Split('\n'))
        {
            var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2)
            {
                continue;
            }

            switch (fields[0])
            {
                case "Name":
                    names = fields[1].Split(',');
                    break;
                case "Pos":
                    float x = Number(1);
                    float y = Number(2);
                    float z = Number(3);
                    emitter.Origin = new Vector3(x, y, z);
                    break;
                case "DefDir":
                    emitter.Yaw = Number(1);
                    break;
                case "DefEle":
                    emitter.Elevation = Number(1);
                    break;
                case "YawRand":
                    emitter.YawRandom = Number(1);
                    break;
                case "PitchRand":
                    emitter.ElevationRandom = Number(1);
                    break;
                case "SpeedMin":
                    emitter.MinimumSpeed = Number(1);
                    break;
                case "SpeedMax":
                    emitter.MaximumSpeed = Number(1);
                    break;
                case "Gravity":
                    emitter.Gravity = Number(1);
                    break;
                case "Type":
                    if (fields[1] != "Cam")
                    {
                        throw new NotSupportedException("The outside-finish effect requires the original camera emitter.");
                    }
                    break;
                case "Num":
                    emitter.Count = int.Parse(fields[1], CultureInfo.InvariantCulture);
                    break;
                case "RollRand":
                    emitter.RollRandom = Number(1);
                    break;
                case "DirRand":
                    emitter.Parameters = emitter.Parameters with
                    {
                        YawSpread = Number(1)
                    };
                    break;
                case "EleRand":
                    emitter.Parameters = emitter.Parameters with
                    {
                        PitchSpread = Number(1)
                    };
                    break;
                case "Spread":
                case "ShotScale":
                case "HitScale":
                    break;
                case "AttractStart":
                    emitter.Parameters = emitter.Parameters with
                    {
                        AttractStart = Number(1) != 0
                    };
                    break;
                case "SlowTail":
                    var tail = (CharacterLiquidEffect.TailMode)int.Parse(fields[1], CultureInfo.InvariantCulture);
                    emitter.Parameters = emitter.Parameters with
                    {
                        Tail = tail
                    };
                    break;
                case "TEP":
                    int start = int.Parse(fields[1], CultureInfo.InvariantCulture);
                    int count = int.Parse(fields[2], CultureInfo.InvariantCulture);
                    int interval = int.Parse(fields[3], CultureInfo.InvariantCulture);
                    float elevation = -Number(4);
                    float speed = Number(5);
                    for (int index = 0; index < count; index++)
                    {
                        double time = (start + index * interval) / MillisecondsPerSecond;
                        emitter.Shots.Add(new LiquidShot(time, elevation, speed));
                    }
                    break;
                default:
                    throw new NotSupportedException($"Unknown original liquid parameter '{fields[0]}'.");
            }

            float Number(int index)
            {
                return float.Parse(fields[index], CultureInfo.InvariantCulture);
            }
        }
        emitter.Assets = names.Select(
            name =>
            {
                var meshBytes = Assets.Instance.ReadMember(LiquidArchive, name + ".xx") ??
                    throw new FileNotFoundException($"The original liquid model '{name}' is missing.");
                var physicsBytes = Assets.Instance.ReadMember(LiquidArchive, name + ".bps") ??
                    throw new FileNotFoundException($"The original liquid physics '{name}' is missing.");
                var mesh = Assets.Instance.ReadModel(meshBytes);
                var physics = BpsModel.Read(physicsBytes);
                var bodies = physics.Bodies.Select(
                    body => body with
                    {
                        Gravity = -emitter.Gravity,
                        LocalGravity = false,
                    }).ToArray();

                var data = physics with
                {
                    Bodies = bodies
                };

                return new LiquidAsset(mesh, data);
            }).ToArray();
        emitter.Parameters = emitter.Parameters with
        {
            MinimumSpeed = emitter.MinimumSpeed,
            MaximumSpeed = emitter.MaximumSpeed,
        };

        return emitter;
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
            _motion.StartOutsideFinish(_outsideFinishAlternateSlot);
            _elapsed = 0;
        }
        if (_liquidShotIndex == _liquidEmitter.Shots.Count)
        {
            return;
        }

        _liquidTime += delta;
        if (_condomEmitter is { } condom)
        {
            if (_liquidTime >= condom.Shots[0].Time)
            {
                LaunchLiquidShot(condom, condom.Shots[0]);
                _condomEmitter = null;
                _liquidTime = 0;
            }

            return;
        }
        while (_liquidShotIndex < _liquidEmitter.Shots.Count && _liquidEmitter.Shots[_liquidShotIndex].Time <= _liquidTime)
        {
            var shot = _liquidEmitter.Shots[_liquidShotIndex++];
            for (int index = 0; index < _liquidEmitter.Count; index++)
            {
                LaunchLiquidShot(_liquidEmitter, shot);
            }
        }
    }

    private void CancelOutsideFinishEffect()
    {
        _outsideFinishEffectActive = false;
    }

    private void LaunchLiquidShot(LiquidEmitter emitter, LiquidShot shot)
    {
        var participant = Session.Initiator.Gender == 1 ? _motion.Initiator : _motion.Recipient;
        _liquidTarget = participant.GetNode<Node3D>("CharacterModel");
        var viewport = (SubViewport)_camera.GetViewport();
        var localMouse = GetLocalMousePosition() / Size * viewport.Size;
        var direction = _camera.ProjectRayNormal(localMouse);
        var forward = Basis.LookingAt(direction, Vector3.Up, useModelFront: true);
        float yaw = emitter.Yaw + (Random.Shared.NextSingle() * 2 - 1) * emitter.YawRandom;
        float elevation = emitter.Elevation + shot.Elevation + (Random.Shared.NextSingle() * 2 - 1) * emitter.ElevationRandom;
        float roll = (Random.Shared.NextSingle() * 2 - 1) * emitter.RollRandom;
        float pitchRadians = Mathf.DegToRad(-elevation);
        float yawRadians = Mathf.DegToRad(yaw);
        float rollRadians = Mathf.DegToRad(roll);
        var angles = new Vector3(pitchRadians, yawRadians, rollRadians);
        var basis = forward * Basis.FromEuler(angles);
        var position = _camera.GlobalTransform * emitter.Origin;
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
        var participant = Session.Initiator.Gender == 1 ? Session.Initiator : Session.Recipient;
        participant.LiquidCovered |= _liquidMember.Liquid.Covered;
        if (_liquidSpeaker is { } speaker)
        {
            PlayEncounterVoice(speaker, (int)EncounterVoiceKind.Splash);
        }
    }
}
