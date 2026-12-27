using AAReborn.Poser;
using AAReborn.Rendering.Poser.Objects;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private bool _partsFolded = true;

    private void FrameSection(string title, bool folded, Action<bool> remember, Action<VBoxContainer> build)
    {
        var fold = new FoldableContainer
        {
            Title = title,
            Folded = folded
        };

        _properties.AddChild(fold);
        fold.FoldingChanged += Toggle;

        if (!folded)
            Toggle(false);

        void Toggle(bool closed)
        {
            remember(closed);

            if (closed || fold.GetChildCount() != 0)
                return;

            var panel = new VBoxContainer();
            fold.AddChild(panel);
            build(panel);
        }
    }

    private static LineEdit FrameSearch(VBoxContainer panel, string title)
    {
        var search = new LineEdit
        {
            AccessibilityName = title,
            PlaceholderText = title,
            ClearButtonEnabled = true
        };

        panel.AddChild(search);

        return search;
    }

    private static ItemList FrameList(VBoxContainer panel, string title)
    {
        var list = new ItemList
        {
            AccessibilityName = title,
            CustomMinimumSize = new Vector2(0, 140),
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };

        panel.AddChild(list);

        return list;
    }

    private static PoserPart CurrentPart(SceneEntry entry) => entry.Item.Parts.GetValueOrDefault(entry.Parts!.Selected, PoserPart.Identity);

    private void EditPart(SceneEntry entry, PoserPart part)
    {
        int index = entry.Parts!.Selected;

        EditItem(entry.Item with
        {
            Parts = part == PoserPart.Identity ? entry.Item.Parts.Remove(index) : entry.Item.Parts.SetItem(index, part)
        });
    }

    private void PartsInspector(SceneEntry entry)
    {
        FrameSection("Parts", _partsFolded, folded => _partsFolded = folded, panel => PartFields(panel, entry));
    }

    private void PartFields(VBoxContainer panel, SceneEntry entry)
    {
        PoserObjectParts parts = entry.Parts ??= PoserObjectParts.Index(entry.Visual!);
        LineEdit search = FrameSearch(panel, "Find part");
        ItemList list = FrameList(panel, "Model parts");
        var fields = new VBoxContainer();
        panel.AddChild(fields);
        var spins = new SpinBox[_transformFields.Length];
        VectorFields(fields, TransformField.Position, Vector3.Zero, spins);
        VectorFields(fields, TransformField.Rotation, Vector3.Zero, spins);
        VectorFields(fields, TransformField.Scale, Vector3.One, spins);
        var actions = new HBoxContainer();
        fields.AddChild(actions);

        var hidden = new CheckBox
        {
            Text = "Hidden"
        };

        actions.AddChild(hidden);
        Command(actions, "Reset part", ResetPart);
        hidden.Toggled += SetHidden;
        list.ItemSelected += Choose;
        search.TextChanged += Populate;
        Populate("");

        void Populate(string query)
        {
            list.Clear();
            int selected = -1;

            for (var index = 0; index < parts.Count; index++)
            {
                string name = parts.Name(index);

                if (!name.Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;

                int row = list.AddItem(name);
                list.SetItemMetadata(row, index);
                int parent = parts.Parent(index);
                list.SetItemTooltip(row, parent < 0 ? name : $"{parts.Name(parent)} / {name}");

                if (index == parts.Selected)
                    selected = row;
            }

            fields.Visible = list.ItemCount > 0;

            if (list.ItemCount == 0)
                return;

            selected = Math.Max(selected, 0);
            list.Select(selected);
            list.EnsureCurrentIsVisible();
            Choose(selected);
        }

        void Choose(long row)
        {
            parts.Selected = list.GetItemMetadata((int)row).AsInt32();
            Display(CurrentPart(entry));
        }

        void Display(PoserPart part)
        {
            hidden.SetPressedNoSignal(part.Hidden);

            for (var axis = 0; axis < 3; axis++)
            {
                spins[(int)TransformField.Position * 3 + axis].SetValueNoSignal(part.Position[axis]);
                spins[(int)TransformField.Rotation * 3 + axis].SetValueNoSignal(part.Rotation[axis]);
                spins[(int)TransformField.Scale * 3 + axis].SetValueNoSignal(part.Scale[axis]);
            }
        }

        void SetHidden(bool enabled)
        {
            EditPart(entry, CurrentPart(entry) with
            {
                Hidden = enabled
            });
        }

        void ResetPart()
        {
            EditPart(entry, PoserPart.Identity);
            Display(PoserPart.Identity);
        }
    }
}