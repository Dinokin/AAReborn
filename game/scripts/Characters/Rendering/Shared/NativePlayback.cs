using System.Runtime.InteropServices;
using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Models;
using Godot;
using PlaybackMode = AAReborn.Characters.Rendering.Shared.CharacterConversationAnimation.PlaybackMode;

namespace AAReborn.Characters.Rendering.Shared;

internal static unsafe class NativePlayback
{
    private static Api* Runtime => (Api*)NativeAnimation.PlaybackApi;

    internal static float MatchPhase(in CharacterPose.ClipFields clip, in CharacterPose.ClipFields source, float frame)
    {
        fixed (CharacterPose.ClipFields* targetClip = &clip, sourceClip = &source)
        {
            return Runtime->Match(targetClip, sourceClip, frame);
        }
    }

    internal static void PlaceItem(ulong model, Transform3D? pose)
    {
        Transform3D local = pose.GetValueOrDefault();
        Runtime->PlaceItem(model, pose.HasValue ? &local : null, null);
    }

    internal static void PlaceItem(ulong model, Key[] keys, Track track, float coordinate)
    {
        fixed (Key* first = keys)
        {
            var motion = new Appearance((nint)(&track), (nint)first, 0, 1, coordinate);
            Runtime->PlaceItem(model, null, &motion);
        }
    }

    internal static void Sample(ReadOnlySpan<Track> tracks, ReadOnlySpan<Key> keys, Span<Transform3D> output, float coordinate)
    {
        fixed (Track* bindings = tracks)
        {
            fixed (Key* source = keys)
            {
                fixed (Transform3D* poses = output)
                {
                    var request = new Appearance((nint)bindings, (nint)source, (nint)poses, tracks.Length, coordinate);
                    Runtime->Sample(&request);
                }
            }
        }
    }

    internal static float SampleVoice(Voice voice, byte[] samples)
    {
        fixed (byte* pcm = samples)
        {
            return Runtime->Voice(&voice, pcm);
        }
    }

    internal static void AdvanceConversation(ref Clock clock, CharacterPose.ClipFields[] clips, in ConversationTick tick)
    {
        fixed (Clock* body = &clock)
        {
            fixed (CharacterPose.ClipFields* source = clips)
            {
                Runtime->Step(body, source, tick);
            }
        }
    }

    internal static ulong BindMosaic(Node owner, ulong playback, ImageTexture texture, ReadOnlySpan<ulong> frames)
    {
        fixed (ulong* images = frames)
        {
            return Runtime->Texture(owner.GetInstanceId(), playback, texture.GetInstanceId(), images);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BreathClock
    {
        internal double Clock;
        internal int Period;
    }

    internal struct ConversationState
    {
        private enum Gesture
        {
            Show = 31,
            Alternate = 32,
            Gust = 36,
            Lift = 37,
            Fidget = 38
        }

        internal BreathClock Breath;
        internal int Clip;
        internal bool Breathe, HoldFront, ShowItem;

        internal void Initialize(PlaybackMode mode)
        {
            const int previewPeriod = 4000;

            switch (mode)
            {
                case PlaybackMode.Conversation:
                    Runtime->SeedBreath(ref Breath);

                    break;
                case PlaybackMode.FixedPreview:
                    Breath.Period = previewPeriod;
                    Breath.Clock = Time.GetTicksMsec() % previewPeriod;

                    break;
                case PlaybackMode.Editor:
                    Breath = default;

                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(mode));
            }
        }

        internal void Configure(PlaybackMode mode, int clip)
        {
            const int firstSuppressed = 1;
            const int lastSuppressed = 42;
            const int extraSuppressed = 44;
            Clip = clip;

            Breathe = mode switch
            {
                PlaybackMode.FixedPreview => true,
                PlaybackMode.Editor => false,
                PlaybackMode.Conversation => clip is not (>= firstSuppressed and <= lastSuppressed or extraSuppressed),
                _ => throw new ArgumentOutOfRangeException(nameof(mode))
            };

            ShowItem = (Gesture)clip is Gesture.Show or Gesture.Alternate;
            HoldFront = (Gesture)clip is Gesture.Gust or Gesture.Lift or Gesture.Fidget;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal record struct Turn(Quaternion From, Quaternion To, float Progress, float Rate)
    {
        internal Basis Orientation;

        internal void Advance(double elapsedMilliseconds)
        {
            Runtime->Turn(ref this, elapsedMilliseconds);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Wind
    {
        private double _elapsed;
        private float _previous, _target;
        private Vector3 _direction;
        private float _strength;

        internal void Initialize()
        {
            Runtime->SeedWind(ref this);
        }

        internal void Advance(double seconds)
        {
            Runtime->Wind(ref this, seconds);
        }
    }

    internal enum EncounterPhase
    {
        Plain,
        Loop,
        Completion,
        Recovery
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PositionClock
    {
        private EncounterClock _committed;
        private ulong _randomState;
        private long _step;
        internal float Weight;
        internal float Axis;
        private int _second;
        internal readonly bool Second => _second != 0;

        internal void Sample(double seconds, ulong seed, in VariationInput input)
        {
            Runtime->SamplePosition(ref this, seconds, seed, in input);
        }
    }

    internal readonly record struct VariationInput(Vector2 Durations, EncounterPhase Phase, float MinimumSpeed = EncounterClock.MinimumSpeed, float SpeedRange = EncounterClock.MaximumSpeed - EncounterClock.MinimumSpeed);

    [StructLayout(LayoutKind.Sequential)]
    internal struct LoopAxis
    {
        internal double Remaining;
        internal float CurrentCoordinate;
        private float _rate;
        private float _target;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct LoopClock
    {
        internal double Absolute;
        internal double Elapsed;
        internal int Boundary;
        internal float Overrun;
    }

    internal readonly record struct RoleTick(LoopClock Clock, float Duration, int Cycles);

    [StructLayout(LayoutKind.Sequential)]
    internal struct EncounterTick
    {
        internal Vector2 Durations;
        internal RoleTick First;
        internal RoleTick Second;
        internal int Count;
        internal float MinimumSpeed, SpeedRange;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct EncounterClock
    {
        internal const float MinimumSpeed = .5f;
        internal const float MaximumSpeed = 3.5f;

        internal double Elapsed;
        private double _cooldown;
        internal LoopAxis Amplitude;
        internal LoopAxis Direction;
        internal LoopAxis Ending;
        internal float Speed;
        private float _impulse;
        internal float Weight;
        private int _changed;
        private int _second;

        internal readonly bool Second => _second != 0;

        internal void ResetVariation()
        {
            Amplitude = default;
            Direction = default;
            _impulse = 0;
            _cooldown = 0;
            _changed = 0;
        }

        internal void ChangeSpeed(float difference)
        {
            float speed = Math.Clamp(Speed + difference, MinimumSpeed, MaximumSpeed);
            _impulse += Math.Max(0, speed - Speed);
            _changed = 1;
            Speed = speed;
        }

        internal void Advance(double seconds, EncounterPhase phase, ref EncounterTick tick)
        {
            tick.MinimumSpeed = MinimumSpeed;
            tick.SpeedRange = MaximumSpeed - MinimumSpeed;
            Runtime->Encounter(ref this, seconds, phase, ref tick);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Launch
    {
        internal Transform3D Camera, Target;
        internal Vector3 Origin, Direction;
        internal float Yaw, YawRange, Elevation, Offset, ElevationRange, RollRange, Speed;
        internal Transform3D Local;
        internal Vector3 Velocity;

        internal int Prepare(int assetCount)
        {
            // Keep the bounded draw after the three angle draws on the same native random stream.
            var bound = (uint)assetCount;
            uint threshold = unchecked(0u - bound) % bound;

            return (int)(Runtime->Projectile(ref this, threshold) % bound);
        }
    }

    internal enum Command
    {
        Select,
        Immediate,
        Campus,
        Seek
    }

    private readonly record struct Selection(Command Command, int Slot, float Frame);

    internal readonly record struct Cursor(int Slot, float Frame, int Loops = 0);

    internal struct Clock
    {
        internal Cursor Current;
        internal Cursor Pending;
        internal double Elapsed;
        internal float Phase;
        internal float Offset;
        internal float Weight;
        internal int Held;

        internal Clock(Cursor current)
        {
            Current = current;
            Pending = new Cursor(-1, 0);
        }

        internal bool Select(CharacterPose.ClipFields[] clips, Command command, int slot, float frame = 0)
        {
            var selection = new Selection(command, slot, frame);

            fixed (CharacterPose.ClipFields* source = clips)
            {
                fixed (Clock* clock = &this)
                {
                    return Runtime->Select(clock, source, &selection) != 0;
                }
            }
        }
    }

    internal readonly record struct ConversationTick(double Delta, int Count, nint SkirtClock, nint SkirtClips);


    internal readonly record struct Key(int Frame, XaAppearance.BoneKey Pose);
    internal readonly record struct Track(int First, int Count);
    internal readonly record struct Appearance(nint Tracks, nint Keys, nint Output, int Count, float Coordinate);

    internal readonly record struct Voice(ulong Player, int Length, int Rate, int Channels, int EightBit, float Previous);

    [StructLayout(LayoutKind.Sequential)]
    private struct Api
    {
        internal delegate* unmanaged[Cdecl]<Clock*, CharacterPose.ClipFields*, in ConversationTick, void> Step;
        internal delegate* unmanaged[Cdecl]<Appearance*, void> Sample;
        internal delegate* unmanaged[Cdecl]<Voice*, byte*, float> Voice;
        internal delegate* unmanaged[Cdecl]<ulong, ulong, ulong, ulong*, ulong> Texture;
        internal delegate* unmanaged[Cdecl]<Clock*, CharacterPose.ClipFields*, Selection*, int> Select;
        internal delegate* unmanaged[Cdecl]<CharacterPose.ClipFields*, CharacterPose.ClipFields*, float, float> Match;
        internal delegate* unmanaged[Cdecl]<ref Turn, double, void> Turn;
        internal delegate* unmanaged[Cdecl]<ref Wind, double, void> Wind;
        internal delegate* unmanaged[Cdecl]<ref Wind, void> SeedWind;
        internal delegate* unmanaged[Cdecl]<ref EncounterClock, double, EncounterPhase, ref EncounterTick, void> Encounter;
        internal delegate* unmanaged[Cdecl]<ref Launch, uint, uint> Projectile;
        internal delegate* unmanaged[Cdecl]<ref BreathClock, void> SeedBreath;
        internal delegate* unmanaged[Cdecl]<ulong, Transform3D*, Appearance*, void> PlaceItem;
        internal delegate* unmanaged[Cdecl]<ref PositionClock, double, ulong, in VariationInput, void> SamplePosition;
    }
}