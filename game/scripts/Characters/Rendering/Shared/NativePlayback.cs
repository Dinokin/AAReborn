using System.Runtime.InteropServices;
using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Models;
using Godot;
using PlaybackMode = AAReborn.Characters.Rendering.Shared.CharacterConversationAnimation.PlaybackMode;

namespace AAReborn.Characters.Rendering.Shared;

internal static unsafe class NativePlayback
{
    private static Api* Runtime => (Api*)NativeAnimation.PlaybackApi;

    internal static uint CampusMilliseconds(ref double remainder, double seconds) => Runtime->Milliseconds(ref remainder, seconds);

    internal static float MatchPhase(in CharacterPose.ClipFields clip, in CharacterPose.ClipFields source, float frame) => Runtime->Match(clip, source, frame);

    internal static void PlaceItem(Node3D model, Transform3D? pose)
    {
        Transform3D local = pose.GetValueOrDefault();
        Runtime->PlaceItem(model.GetInstanceId(), pose.HasValue ? &local : null);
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

    [StructLayout(LayoutKind.Sequential)]
    internal struct ConversationState
    {
        internal double Clock;
        internal int Period, Clip;
        internal bool Breathe, HoldFront, ShowItem;

        internal void Initialize(PlaybackMode mode)
        {
            fixed (ConversationState* state = &this)
            {
                Runtime->SeedBreath(state, mode);
            }
        }

        internal void Configure(PlaybackMode mode, int clip)
        {
            fixed (ConversationState* state = &this)
            {
                Runtime->ConfigureClip(state, mode, clip);
            }
        }

        internal Transform3D Advance(in Breath breath, Transform3D spine)
        {
            fixed (ConversationState* state = &this)
            {
                Runtime->Breathe(state, breath, &spine);
            }

            return spine;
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

        internal readonly WindSample Sample(bool gust)
        {
            WindSample sample;
            Runtime->SampleWind(this, gust ? 1 : 0, &sample);

            return sample;
        }
    }

    internal readonly record struct WindSample(Vector3 Direction, float Strength);

    internal enum EncounterPhase
    {
        Plain,
        Loop,
        Completion,
        Recovery
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct LoopAxis
    {
        internal double Remaining;
        internal float CurrentCoordinate;
        private float _rate;
        private float _target;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct EncounterClock
    {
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
            Runtime->ChangeSpeed(ref this, difference);
        }

        internal void Advance(double seconds, EncounterPhase phase, Vector2 durations = default)
        {
            Runtime->Encounter(ref this, seconds, phase, durations);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Launch
    {
        internal Transform3D Camera, Target;
        internal Vector3 Origin, Direction;
        internal float Yaw, YawRange, Elevation, Offset, ElevationRange, RollRange, Speed;
        internal int Count;
        internal Transform3D Local;
        internal Vector3 Velocity;
        internal int Asset;

        internal void Prepare()
        {
            Runtime->Projectile(ref this);
        }
    }

    internal enum Mode
    {
        Conversation,
        Campus,
        Restore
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

        internal void Advance(CharacterPose.ClipFields[] clips, double delta, Mode mode, float rate = 1)
        {
            var tick = new Tick(delta, rate, mode, clips.Length);

            fixed (CharacterPose.ClipFields* source = clips)
            {
                fixed (Clock* clock = &this)
                {
                    Runtime->Step(clock, source, &tick);
                }
            }
        }
    }

    internal readonly record struct Breath(double Seconds, Vector3 Camera, Vector3 Reference, Transform3D World);

    private readonly record struct Tick(double Delta, float Rate, Mode Mode, int Count);

    internal readonly record struct Key(int Frame, XaAppearance.BoneKey Pose);
    internal readonly record struct Track(int First, int Count);
    private readonly record struct Appearance(nint Tracks, nint Keys, nint Output, int Count, float Coordinate);

    internal readonly record struct Voice(double Seconds, int Length, int Rate, int Channels, int EightBit, float Previous);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Mosaic
    {
        private double _fraction;
        private uint _elapsed;
        internal int Phase;

        internal bool Advance(double seconds, int count)
        {
            fixed (Mosaic* state = &this)
            {
                return Runtime->Texture(state, seconds, count) != 0;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Api
    {
        internal delegate* unmanaged[Cdecl]<Clock*, CharacterPose.ClipFields*, Tick*, void> Step;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<ConversationState*, in Breath, Transform3D*, void> Breathe;
        internal delegate* unmanaged[Cdecl]<Appearance*, void> Sample;
        internal delegate* unmanaged[Cdecl]<Voice*, byte*, float> Voice;
        internal delegate* unmanaged[Cdecl]<Mosaic*, double, int, int> Texture;
        internal delegate* unmanaged[Cdecl]<Clock*, CharacterPose.ClipFields*, Selection*, int> Select;
        internal delegate* unmanaged[Cdecl]<in CharacterPose.ClipFields, in CharacterPose.ClipFields, float, float> Match;
        internal delegate* unmanaged[Cdecl]<ref Turn, double, void> Turn;
        internal delegate* unmanaged[Cdecl]<ref Wind, double, void> Wind;
        internal delegate* unmanaged[Cdecl]<ref Wind, void> SeedWind;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<in Wind, int, WindSample*, void> SampleWind;
        internal delegate* unmanaged[Cdecl]<ref EncounterClock, double, EncounterPhase, in Vector2, void> Encounter;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<ref EncounterClock, float, void> ChangeSpeed;
        internal delegate* unmanaged[Cdecl]<ref Launch, void> Projectile;
        internal delegate* unmanaged[Cdecl]<ConversationState*, PlaybackMode, void> SeedBreath;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<ConversationState*, PlaybackMode, int, void> ConfigureClip;
        internal delegate* unmanaged[Cdecl]<ulong, Transform3D*, void> PlaceItem;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<ref double, double, uint> Milliseconds;
    }
}