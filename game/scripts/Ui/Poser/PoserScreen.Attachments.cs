using AAReborn.Poser;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Poser.Actors;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private bool _attachmentFolded = true;

    private void AttachProp(SceneEntry entry, SceneEntry parent, string bone, bool snap)
    {
        EndInteraction();
        PoserItem? item = entry.AttachedTo(parent, bone, snap);

        if (item is null)
        {
            Notice("Cannot attach to a bone with zero scale.");

            return;
        }

        if (item != entry.Item)
            CommitMove(new HierarchyDrop(entry, parent, parent.Children.Length), item, snap);
    }

    private void DetachProp(SceneEntry entry)
    {
        MoveItem(new HierarchyDrop(entry, null, _scene.Hierarchy.Children.Length));
    }

    private void AttachmentInspector(SceneEntry entry)
    {
        bool attached = entry.Item.ParentBone.Length != 0;

        if (!attached && _scene.Characters.Count == 0)
            return;

        string title = attached ? $"Attached · {PoseBone.Describe(entry.Item.ParentBone).Label}" : "Attach to bone";
        FrameSection(title, _attachmentFolded, folded => _attachmentFolded = folded, panel => AttachmentFields(panel, entry));
    }

    private void AttachmentFields(VBoxContainer panel, SceneEntry entry)
    {
        bool attached = entry.Item.ParentBone.Length != 0;

        if (attached)
        {
            if (entry.Pivot.GetParent() is not CharacterMount)
                panel.AddChild(new Label
                {
                    Text = "Attachment bone unavailable"
                });

            Command(panel, "Detach", () => DetachProp(entry));
        }

        var actors = new OptionButton
        {
            AccessibilityName = "Attach to character",
            FitToLongestItem = false,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };

        panel.AddChild(actors);

        for (var index = 0; index < _scene.Characters.Count; index++)
        {
            SceneEntry candidate = _scene.Characters[index];

            if (candidate.Visual is not PoserCharacter || entry.Contains(candidate))
                continue;

            actors.AddItem(candidate.Item.Name, index);

            if (candidate.Item.Id == entry.Item.ParentId)
                actors.Select(actors.ItemCount - 1);
        }

        if (actors.ItemCount == 0)
        {
            actors.Hide();

            return;
        }

        SceneEntry parent = null!;
        PoseBone[] bones = [];
        int selectedBone = -1;
        LineEdit search = FrameSearch(panel, "Find bone");
        ItemList list = FrameList(panel, "Attachment bone");
        var actions = new HBoxContainer();
        panel.AddChild(actions);
        Button keep = Command(actions, "Keep Transform", () => Attach(false));
        Button snap = Command(actions, "Snap to Bone", () => Attach(true));
        actors.ItemSelected += ChooseActor;
        search.TextChanged += Populate;
        list.ItemSelected += Enable;
        list.ItemActivated += _ => Attach(false);
        ChooseActor(actors.Selected);

        void ChooseActor(long index)
        {
            parent = _scene.Characters[actors.GetItemId((int)index)];
            bones = ((PoserCharacter)parent.Visual!).Bones;
            Populate(search.Text);
        }

        void Populate(string query)
        {
            list.Clear();
            Enable(-1);
            var actor = (PoserCharacter)parent.Visual!;
            string selected = attached && entry.Item.ParentId == parent.Item.Id ? entry.Item.ParentBone : actor.SelectedJoint;

            for (var index = 0; index < bones.Length; index++)
            {
                ref readonly PoseBone bone = ref bones[index];

                if (query.Length != 0 && !bone.Label.Contains(query, StringComparison.OrdinalIgnoreCase) && !bone.Id.Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;

                int row = list.AddItem(bone.Label);
                list.SetItemMetadata(row, index);
                list.SetItemTooltip(row, bone.Id);

                if (bone.Id == selected)
                {
                    list.Select(row);
                    Enable(row);
                }
            }

            list.EnsureCurrentIsVisible();
        }

        void Enable(long row)
        {
            selectedBone = row < 0 ? -1 : list.GetItemMetadata((int)row).AsInt32();
            keep.Disabled = row < 0;
            snap.Disabled = row < 0;
        }

        void Attach(bool align)
        {
            AttachProp(entry, parent, bones[selectedBone].Id, align);
        }
    }
}