using AAReborn.Poser;
using AAReborn.Rendering.Poser.Actors;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private void GazeControls(SceneEntry entry)
    {
        SectionTitle("Gaze");
        PoserFaceOptions options = entry.Item.FaceOptions;
        OptionButton modes = TargetPicker(_properties, "Gaze mode");

        foreach (PoserGazeMode mode in Enum.GetValues<PoserGazeMode>())
            modes.AddItem(mode.ToString(), (int)mode);

        modes.Select((int)options.Gaze);
        modes.ItemSelected += ChangeMode;

        if (PoserFaceOptions.TargetKind(options.Gaze) is not { } kind)
            return;

        OptionButton targets = TargetPicker(_properties, "Gaze target");
        targets.AddItem("Choose target…");
        List<SceneEntry> choices = [];

        foreach (SceneEntry candidate in _scene.Items.Values)
        {
            if (candidate.Item.Kind != kind || candidate.Visual is null || (candidate == entry && options.Gaze == PoserGazeMode.Character))
                continue;

            choices.Add(candidate);
            targets.AddItem(candidate.Item.Name);

            if (candidate.Item.Id == options.Target)
                targets.Select(choices.Count);
        }

        targets.ItemSelected += ChangeTarget;

        if (targets.Selected == 0)
        {
            Wrapped("Using manual gaze until a target is available.");

            return;
        }

        if (options.Gaze != PoserGazeMode.Bone)
            return;

        PoseBone[] bones = ((PoserCharacter)choices[targets.Selected - 1].Visual!).Bones;
        LineEdit search = FrameSearch(_properties, "Find gaze bone");
        ItemList list = FrameList(_properties, "Gaze bone");
        search.TextChanged += Populate;
        list.ItemSelected += ChooseBone;
        Populate("");

        void ChangeMode(long index)
        {
            EditFaceOptions(entry, entry.Item.FaceOptions with
            {
                Gaze = (PoserGazeMode)index,
                Target = Guid.Empty,
                Bone = ""
            });

            RefreshInspector();
        }

        void ChangeTarget(long index)
        {
            SceneEntry? selected = index == 0 ? null : choices[(int)index - 1];
            string bone = options.Gaze == PoserGazeMode.Bone && selected?.Visual is PoserCharacter actor ? actor.SelectedJoint : "";

            EditFaceOptions(entry, entry.Item.FaceOptions with
            {
                Target = selected?.Item.Id ?? Guid.Empty,
                Bone = bone
            });

            RefreshInspector();
        }

        void Populate(string query)
        {
            PopulateBoneList(list, bones, query, entry.Item.FaceOptions.Bone);
        }

        void ChooseBone(long row)
        {
            EditFaceOptions(entry, entry.Item.FaceOptions with
            {
                Bone = bones[list.GetItemMetadata((int)row).AsInt32()].Id
            });
        }
    }
}