using System.Text;

internal static class CharacterBodyVisibility
{
    internal static HashSet<string> TransparentPreviewMaterials(bool male)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (male)
        {
            return names;
        }
        // 50EFD0 binds row2 to materialcache5/6; 511B70 calls516110(0),
        // setting both overlay material alphas to zero in an ordinary preview.
        if (Assets.Instance.ReadMember("jg2e00_00_00", "jg2p_00_01_00_01.lst") is { } bytes)
        {
            foreach (string line in Encoding.ASCII.GetString(bytes).Split('\n'))
            {
                var columns = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (columns.Length > 2 && columns[0] == "2")
                {
                    foreach (string name in columns.Skip(1).Take(2))
                    {
                        names.Add(name);
                    }
                }
            }
        }

        return names;
    }

    internal static HashSet<string> HiddenPreviewFrames(XxFrame root, bool male, bool hideAccessory = true)
    {
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        string table = male ? "jg2p_00_00_00_00.lst" : "jg2p_00_01_00_00.lst";
        if (Assets.Instance.ReadMember("jg2e00_00_00", table) is not { } bytes)
        {
            return hidden;
        }
        // Native initialization 509670 calls 50D2F0(1) for the accessory subtree
        // and 50D450(0) for the six body effect layers. 609C10 propagates hiding.
        foreach (string line in Encoding.ASCII.GetString(bytes).Split('\n'))
        {
            var columns = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (columns.Length < 2 || !int.TryParse(columns[0], out int row))
            {
                continue;
            }

            if (row == 2 && hideAccessory)
            {
                Hide(columns[1]);
            }
            // Female body initialization 511B70 disables cached frames12..16:
            // row4's overlay roots. Their uninitialized placeholder textures
            // otherwise cover skin with opaque patches in custom body banks.
            if (!male && row == 4)
            {
                foreach (string name in columns.Skip(1).Take(5))
                {
                    Hide(name);
                }
            }

            if (row == 10)
            {
                foreach (string name in columns.Skip(1).Take(6))
                {
                    Hide(name);
                }
            }
        }

        return hidden;

        void Hide(string name)
        {
            if (CharacterModel.Frames(root).FirstOrDefault(
                f => f.Name == name) is { } frame)
            {
                foreach (var child in CharacterModel.Frames(frame))
                {
                    hidden.Add(child.Name);
                }
            }
        }
    }
}
