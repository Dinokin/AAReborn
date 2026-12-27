using AAReborn.Poser;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared.Face;
using AAReborn.Rendering.Poser.Actors;
using AAReborn.Rendering.Poser.Playback;
using AAReborn.Ui.Editors;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private Action? _cancelFaceDrag;

    private void EditFaceOptions(SceneEntry entry, PoserFaceOptions options)
    {
        EditItem(entry.Item with
        {
            FaceOptions = options
        });
    }

    private void EmoteControls(SceneEntry entry, PoserCharacter actor)
    {
        ToggleField("Hide Irises", entry.Item.FaceOptions.HideIrises, HideIrises);
        ToggleField("Hide Eyelids and Lashes", entry.Item.FaceOptions.HideEyelids, HideEyelids);

        if (actor.Emotes.Count != 0 || !entry.Item.FaceOptions.Emotes.IsEmpty)
            VisibilityPicker("Emotes", actor.Emotes.Keys, new VisibilityActions(entry.Item.FaceOptions.Emotes.Contains, ShowEmote, HideAll));

        void HideIrises(bool hidden)
        {
            EditFaceOptions(entry, entry.Item.FaceOptions with
            {
                HideIrises = hidden
            });
        }

        void HideEyelids(bool hidden)
        {
            EditFaceOptions(entry, entry.Item.FaceOptions with
            {
                HideEyelids = hidden
            });
        }

        void ShowEmote(string name, bool visible)
        {
            PoserFaceOptions options = entry.Item.FaceOptions;

            EditFaceOptions(entry, options with
            {
                Emotes = visible ? options.Emotes.Add(name) : options.Emotes.Remove(name)
            });
        }

        void HideAll()
        {
            PoserFaceOptions options = entry.Item.FaceOptions;

            EditFaceOptions(entry, options with
            {
                Emotes = options.Emotes.Clear()
            });

            RefreshInspector();
        }
    }

    private void FaceInspector(SceneEntry entry)
    {
        var actor = (PoserCharacter)entry.Visual!;
        Performer? paused = PausedPlayer(entry);
        PhotoFaceSettings initial = paused?.PausedFace() ?? entry.Item.Pose.Face;
        var dragging = false;
        PhotoFaceSettings? pendingFace = null;
        EmoteControls(entry, actor);
        PhotoCharacterControls.BuildFace(_properties, initial, ChangeFace, new PhotoFaceBindings(entry.Player is not null || entry.Item.Pose.FaceSample?.Blend is not null ? BindFaceSlider : null, CharacterFaceAnimation.MaximumOpenness, AddAdjustments));

        if (paused is not null)
            Wrapped(PausedEditHint);

        if (paused?.Face?.UsesPalette == true || (entry.Player is null && entry.Item.Pose.FaceSample?.Blend is not null))
            Wrapped("The controls show the strongest shapes. Editing a region replaces only its blend.");

        void ChangeFace(PhotoFaceSettings face)
        {
            if (dragging)
            {
                actor.PreviewGaze((paused is null ? entry.Item.Pose.Face : initial).Expression.PhotoGaze, face.Expression.PhotoGaze);
                pendingFace = face;

                return;
            }

            if (paused is not null)
            {
                if (face == initial)
                    return;

                paused.CaptureJoints();
                KeepPausedPose(entry, face, paused.CaptureFace()?.Edit(initial, face));

                return;
            }

            PoserPose previous = entry.Item.Pose;

            EditItem(entry.Item with
            {
                Pose = previous with
                {
                    Face = face,
                    FaceSample = previous.FaceSample?.Edit(previous.Face, face),
                    Adjustments = previous.Adjustments.ResetPresets(previous.Face, face)
                }
            });

            if (previous.Adjustments != entry.Item.Pose.Adjustments || previous.Face.Expression.Mouth != face.Expression.Mouth)
                RefreshInspector();
        }

        void AddAdjustments(PhotoFaceSection section)
        {
            switch (section)
            {
                case PhotoFaceSection.Effects:
                    AddAdjustment(FaceAdjustment.Tears, "Tear opacity");
                    AddAdjustment(FaceAdjustment.HighlightLeft, "Left highlight");
                    AddAdjustment(FaceAdjustment.HighlightRight, "Right highlight");

                    break;
                case PhotoFaceSection.Eyes:
                    AddAdjustment(FaceAdjustment.SquintLeft, "Left squint");
                    AddAdjustment(FaceAdjustment.SquintRight, "Right squint");
                    AddAdjustment(FaceAdjustment.IrisLeft, "Left iris size");
                    AddAdjustment(FaceAdjustment.IrisRight, "Right iris size");
                    GazeControls(entry);

                    break;
                case PhotoFaceSection.Brows:
                    AddAdjustment(FaceAdjustment.BrowHeightLeft, "Left brow height");
                    AddAdjustment(FaceAdjustment.BrowHeightRight, "Right brow height");
                    AddAdjustment(FaceAdjustment.BrowTiltLeft, "Left brow tilt");
                    AddAdjustment(FaceAdjustment.BrowTiltRight, "Right brow tilt");

                    break;
                case PhotoFaceSection.Mouth:
                    AddAdjustment(FaceAdjustment.MouthOpening, "Mouth opening");
                    AddAdjustment(FaceAdjustment.MouthWidth, "Mouth width");
                    AddAdjustment(FaceAdjustment.CornerLeft, "Left lip corner");
                    AddAdjustment(FaceAdjustment.CornerRight, "Right lip corner");
                    AddAdjustment(FaceAdjustment.Tongue, "Tongue extension");

                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(section));
            }
        }

        void AddAdjustment(FaceAdjustment field, string caption)
        {
            const int percent = 100;
            HBoxContainer row = EditorToolbar.PhotoRow(_properties, caption);
            Vector2 limits = actor.FaceRange(field);

            if (field == FaceAdjustment.MouthOpening && limits != default && paused?.Current?.EncounterFace?.Capture().Timed != true && entry.Item.Pose.FaceSample?.Position?.Timed != true)
            {
                float opening = Mathf.Clamp(initial.Mouth / CharacterFaceAnimation.MaximumOpenness, 0, 1);
                limits = new Vector2(-opening, 1 - opening);
            }

            var range = new Vector2I(limits.X < 0 ? Math.Min(-1, Mathf.RoundToInt(limits.X * percent)) : 0, limits.Y > 0 ? Math.Max(1, Mathf.RoundToInt(limits.Y * percent)) : 0);
            float initialOffset = BaseAdjustments()[field];
            int initialPercent = initialOffset == limits.X ? range.X : initialOffset == limits.Y ? range.Y : Mathf.RoundToInt(initialOffset * percent);
            HSlider slider = PhotoCharacterControls.PhotoSlider(caption, range, 1, initialPercent);
            slider.Editable = range.X < range.Y && (entry.Player is null || paused is not null);
            row.AddChild(slider);
            Label readout = PhotoCharacterControls.AdjustmentReadout(row, Readout(slider.Value));

            BindDrag(slider, ApplyAmount);
            slider.ValueChanged += Change;

            static string Readout(double amount) => $"{amount:+0;-0;0}%";

            PoserFaceAdjustments BaseAdjustments() => entry.Player is null ? entry.Item.Pose.Adjustments : default;

            void Change(double amount)
            {
                if (!slider.Editable || !slider.IsInsideTree() || Inspected != entry)
                    return;

                readout.Text = Readout(amount);
                ApplyAmount(amount);
            }

            void ApplyAmount(double amount)
            {
                float offset = amount == range.X ? limits.X : amount == range.Y ? limits.Y : (float)amount / percent;
                PoserFaceAdjustments adjusted = BaseAdjustments().With(field, offset);

                if (dragging)
                {
                    actor.PreviewFace(adjusted);
                }
                else if (paused is not null)
                {
                    paused.CaptureJoints();
                    KeepPausedPose(entry, initial, paused.CaptureFace(), adjusted);
                }
                else
                {
                    EditItem(entry.Item with
                    {
                        Pose = entry.Item.Pose with
                        {
                            Adjustments = adjusted
                        }
                    });
                }
            }
        }

        void BindFaceSlider(Slider slider)
        {
            slider.Editable = entry.Player is null || paused is not null;
            BindDrag(slider, null);
        }

        void BindDrag(Slider slider, Action<double>? commitAdjustment)
        {
            double? start = null;
            slider.DragStarted += Begin;
            slider.DragEnded += End;
            slider.VisibilityChanged += Cancel;

            void Begin()
            {
                _cancelFaceDrag?.Invoke();
                start = slider.Value;
                dragging = true;
                _cancelFaceDrag = Cancel;
            }

            void End(bool changed)
            {
                if (start is not { } original)
                    return;

                start = null;
                _cancelFaceDrag = null;
                bool commit = changed && slider.Value != original && Inspected == entry;

                if (!commit)
                    slider.Value = original;

                dragging = false;

                if (commitAdjustment is not null)
                {
                    actor.EndFacePreview();

                    if (commit)
                        commitAdjustment(slider.Value);
                }
                else
                {
                    actor.EndGazePreview();

                    if (commit && pendingFace is { } face)
                        ChangeFace(face);

                    pendingFace = null;
                }
            }

            void Cancel()
            {
                if (!start.HasValue)
                    return;

                // Release the pointer grab before restoring the pre-drag slider value.
                slider.Editable = false;
                slider.Editable = true;
                End(false);
            }
        }
    }
}