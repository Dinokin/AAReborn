using System.Runtime.InteropServices;
using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal static unsafe class NativePlayback
{
    private static Api* Runtime => (Api*)NativeAnimation.PlaybackApi;

    internal static float MatchPhase(in CharacterPose.ClipFields clip, in CharacterPose.ClipFields source, float frame) => Runtime->Match(clip, source, frame);

    internal static double Breathe(Breath breath, ref Transform3D spine)
    {
        fixed (Transform3D* local = &spine)
        {
            Runtime->Breathe(&breath, local);
        }

        return breath.Clock;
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
        internal double Elapsed;
        internal float Previous;
        internal float Target;

        internal float Advance(double seconds)
        {
            return Runtime->Wind(ref this, seconds, &NativeFace.Draw);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct LoopAxis
    {
        internal double Remaining;
        internal float CurrentCoordinate;
        internal float Rate;
        internal float Target;

        internal float Recover(double seconds, float duration)
        {
            return Runtime->Recover(ref this, seconds, duration);
        }

        internal void Advance(double seconds)
        {
            Runtime->Vary(ref this, 1, (float)seconds);
        }
    }

    internal static void Vary(LoopAxis[] axes, double seconds)
    {
        Runtime->Vary(ref axes[0], axes.Length, (float)seconds);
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

    internal readonly record struct Breath(double Clock, double Seconds, Vector3 Camera, Vector3 Reference, int Period);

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
        internal delegate* unmanaged[Cdecl]<Breath*, Transform3D*, void> Breathe;
        internal delegate* unmanaged[Cdecl]<Appearance*, void> Sample;
        internal delegate* unmanaged[Cdecl]<Voice*, byte*, float> Voice;
        internal delegate* unmanaged[Cdecl]<Mosaic*, double, int, int> Texture;
        internal delegate* unmanaged[Cdecl]<Clock*, CharacterPose.ClipFields*, Selection*, int> Select;
        internal delegate* unmanaged[Cdecl]<in CharacterPose.ClipFields, in CharacterPose.ClipFields, float, float> Match;
        internal delegate* unmanaged[Cdecl]<ref Turn, double, void> Turn;
        internal delegate* unmanaged[Cdecl]<ref Wind, double, delegate* unmanaged[Cdecl]<int>, float> Wind;
        internal delegate* unmanaged[Cdecl]<ref LoopAxis, int, float, void> Vary;
        internal delegate* unmanaged[Cdecl]<ref LoopAxis, double, float, float> Recover;
    }
}