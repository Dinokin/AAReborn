using System.Runtime.InteropServices;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Rendering.Characters.Shared.Native;

internal static unsafe class NativePlayback
{
    private static readonly Api* Runtime = (Api*)NativeApi.Playback;

    internal static float MatchPhase(in XaAnimation.ClipFields clip, in XaAnimation.ClipFields source, float frame)
    {
        fixed (XaAnimation.ClipFields* targetClip = &clip, sourceClip = &source)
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

    internal static void AdvanceConversation(ref Clock clock, XaAnimation.ClipFields[] clips, in ConversationTick tick)
    {
        fixed (Clock* body = &clock)
        {
            fixed (XaAnimation.ClipFields* source = clips)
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

        internal void Initialize()
        {
            Runtime->SeedBreath(ref this);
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

    [StructLayout(LayoutKind.Sequential)]
    internal struct LoopClock
    {
        internal double Absolute;
        internal double Elapsed;
        internal int Boundary;
        internal float Overrun;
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

        internal bool Select(XaAnimation.ClipFields[] clips, Command command, int slot, float frame = 0)
        {
            var selection = new Selection(command, slot, frame);

            fixed (XaAnimation.ClipFields* source = clips)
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
        internal delegate* unmanaged[Cdecl]<Clock*, XaAnimation.ClipFields*, in ConversationTick, void> Step;
        internal delegate* unmanaged[Cdecl]<Appearance*, void> Sample;
        internal delegate* unmanaged[Cdecl]<Voice*, byte*, float> Voice;
        internal delegate* unmanaged[Cdecl]<ulong, ulong, ulong, ulong*, ulong> Texture;
        internal delegate* unmanaged[Cdecl]<Clock*, XaAnimation.ClipFields*, Selection*, int> Select;
        internal delegate* unmanaged[Cdecl]<XaAnimation.ClipFields*, XaAnimation.ClipFields*, float, float> Match;
        internal delegate* unmanaged[Cdecl]<ref Turn, double, void> Turn;
        internal delegate* unmanaged[Cdecl]<ref Wind, double, void> Wind;
        internal delegate* unmanaged[Cdecl]<ref Wind, void> SeedWind;
        internal delegate* unmanaged[Cdecl]<ref Launch, uint, uint> Projectile;
        internal delegate* unmanaged[Cdecl]<ref BreathClock, void> SeedBreath;
        internal delegate* unmanaged[Cdecl]<ulong, Transform3D*, Appearance*, void> PlaceItem;
    }
}