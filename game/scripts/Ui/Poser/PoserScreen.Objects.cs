using AAReborn.Poser;
using AAReborn.Rendering.Poser.Objects;
using AAReborn.Storage.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private static readonly string[] ObjectFilters = ["*.glb,*.xx,*.xxo ; 3D models"];

    private void ChooseObject(Guid parent)
    {
        PickFile("Import object", ObjectFilters, source => ImportObject(source, parent));
    }

    private void ImportObject(string source, Guid parent)
    {
        Node3D visual = LoadPickedObject(source, "", source);

        AddItem(new PoserItem
        {
            ParentId = parent,
            Kind = PoserItemKind.Object,
            Name = Path.GetFileNameWithoutExtension(PoserObjectLoader.DisplayFileName(visual, source)),
            Source = source
        }, visual);
    }

    private void ChooseHost()
    {
        PickFile("Choose material source", ["*.xx ; AA2 model"], ApplyHost);

        void ApplyHost(string path)
        {
            ReplaceAsset(CurrentItem with
            {
                HostSource = path
            }, path);
        }
    }

    private static Node3D LoadPickedObject(string source, string host, string picked)
    {
        Node3D visual = PoserObjectLoader.Load(source, host);

        try
        {
            PoserAssetSource.RememberPick(picked);

            return visual;
        }
        catch
        {
            visual.Free();

            throw;
        }
    }

    private void ReplaceAsset(PoserItem item, string picked)
    {
        SceneEntry entry = _scene.Items[item.Id];
        Node3D replacement = LoadPickedObject(item.Source, item.HostSource, picked);

        if (item.HostSource.Length != 0 && !PoserObjectLoader.IsReplacement(replacement, item.Source))
            item = item with
            {
                HostSource = ""
            };

        if (entry.Item != item)
            Record(new SceneEdit(entry.Index, entry.Item, item));

        UpdateEntry(entry, item, replacement);
        Select(entry);
    }

    private void ObjectInspector(SceneEntry entry)
    {
        PoserItem item = entry.Item;
        AttachmentInspector(entry);

        if (entry.Visual is not null)
            PartsInspector(entry);

        var collision = new CheckButton
        {
            Text = "Animated collision",
            ButtonPressed = item.AnimatedCollision,
            TooltipText = "Follow moving meshes and bones during playback. Detailed meshes can slow down physics."
        };

        collision.Toggled += SetAnimatedCollision;
        _properties.AddChild(collision);

        if (entry.Visual is not null && PoserObjectLoader.MaterialNotice(entry.Visual) is { Length: > 0 } notice)
            Wrapped(notice);

        if (item.HostSource.Length != 0 || PoserObjectLoader.IsReplacement(entry.Visual, item.Source))
            ActionButton("Choose material source XX…", ChooseHost);

        MotionInspector(entry);

        void SetAnimatedCollision(bool enabled)
        {
            EditItem(entry.Item with
            {
                AnimatedCollision = enabled
            });
        }
    }
}