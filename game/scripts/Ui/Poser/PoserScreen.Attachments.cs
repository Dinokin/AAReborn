using AAReborn.Characters.Rendering.Shared;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private bool _attachmentFolded = true;

    private Node PivotParent(SceneEntry? parent, PoserItem item)
    {
        if (item.ParentBone.Length == 0 || parent?.Visual is not PoserCharacter actor || actor.Rig.FindBone(item.ParentBone) < 0)
            return (Node?)parent?.Pivot ?? _stage;

        var mount = new CharacterMount
        {
            BoneName = item.ParentBone
        };

        actor.Rig.AddChild(mount);

        return mount;
    }

    private static void ReleaseMount(Node parent)
    {
        if (parent is CharacterMount)
            parent.QueueFree();
    }

    private void ReparentPivot(SceneEntry entry, SceneEntry? parent)
    {
        Node previous = entry.Pivot.GetParent();
        Node next = PivotParent(parent, entry.Item);

        if (previous == next)
            return;

        entry.Pivot.Reparent(next, false);
        ReleaseMount(previous);
    }

    private void RebindAttachments(SceneEntry actor)
    {
        // Replacing the card or outfit also replaces the rig that owns these mounts.
        for (TreeItem? row = actor.Row.GetFirstChild(); row is not null; row = row.GetNext())
        {
            SceneEntry child = _byId[RowId(row)];

            if (child.Item.ParentBone.Length != 0)
                ReparentPivot(child, actor);
        }
    }

    private void AttachProp(SceneEntry entry, SceneEntry parent, string bone, bool snap)
    {
        EndInteraction();
        var actor = (PoserCharacter)parent.Visual!;
        Transform3D grip = actor.Rig.GlobalTransform * actor.Rig.GetBoneGlobalPose(actor.Rig.FindBone(bone));

        if (grip.Basis.Determinant() == 0)
        {
            Notice("Cannot attach to a bone with zero scale.");

            return;
        }

        Transform3D world = entry.Pivot.GlobalTransform;
        Transform3D local = snap
            ? new Transform3D(Basis.FromScale(world.Basis.Scale / grip.Basis.Scale.Abs()), Vector3.Zero)
            : grip.AffineInverse() * world;

        PoserItem item = entry.Item.RelativeTo(parent.Item.Id, local) with
        {
            ParentBone = bone
        };

        if (item != entry.Item)
            CommitMove(new HierarchyDrop(entry, parent, parent.Row.GetChildCount()), item, snap);
    }

    private static Transform3D GripPlacement(Node3D grip, Node3D pivot)
    {
        Transform3D placement = grip.Transform;

        for (Node3D ancestor = grip.GetParentNode3D(); ancestor != pivot; ancestor = ancestor.GetParentNode3D())
            placement = ancestor.Transform * placement;

        return placement;
    }

    private void DetachProp(SceneEntry entry)
    {
        MoveItem(new HierarchyDrop(entry, null, _treeRoot.GetChildCount()));
    }

    private void AttachmentInspector(SceneEntry entry)
    {
        bool attached = entry.Item.ParentBone.Length != 0;

        if (!attached && _sceneCharacters.Count == 0)
            return;

        string title = attached ? $"Attached · {PoseBone.Describe(entry.Item.ParentBone).Label}" : "Attach to bone";
        FrameSection(title, _attachmentFolded,
            folded => _attachmentFolded = folded,
            panel => AttachmentFields(panel, entry));
    }

    private void AttachmentFields(VBoxContainer panel, SceneEntry entry)
    {
        bool attached = entry.Item.ParentBone.Length != 0;

        if (attached)
        {
            if (entry.Pivot.GetParent() is not CharacterMount)
                panel.AddChild(new Label { Text = "Attachment bone unavailable" });

            Command(panel, "Detach", () => DetachProp(entry));
        }

        var actors = new OptionButton
        {
            AccessibilityName = "Attach to character",
            FitToLongestItem = false,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };

        panel.AddChild(actors);

        for (var index = 0; index < _sceneCharacters.Count; index++)
        {
            SceneEntry candidate = _sceneCharacters[index];

            if (candidate.Visual is not PoserCharacter || entry.Pivot.IsAncestorOf(candidate.Pivot))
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
        var search = FrameSearch(panel, "Find bone");
        var list = FrameList(panel, "Attachment bone");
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
            parent = _sceneCharacters[actors.GetItemId((int)index)];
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