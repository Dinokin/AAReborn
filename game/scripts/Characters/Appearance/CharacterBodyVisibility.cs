using System.Text;

internal static class CharacterBodyVisibility
{
    internal static HashSet<string> HiddenPreviewFrames(XxFrame root, bool male)
    {
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        if (male || Assets.Instance.ReadMember("jg2e00_00_00", "jg2p_00_01_00_00.lst") is not { } bytes) return hidden;
        // Native initialization 509670 calls 50D2F0(1) for the accessory subtree
        // and 50D450(0) for the six body effect layers. 609C10 propagates hiding.
        foreach (string line in Encoding.ASCII.GetString(bytes).Split('\n'))
        {
            var columns = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (columns.Length < 2 || !int.TryParse(columns[0], out int row)) continue;
            if (row == 2) Hide(columns[1]);
            if (row == 10) foreach (string name in columns.Skip(1).Take(6)) Hide(name);
        }
        return hidden;
        void Hide(string name)
        {
            if (CharacterModel.Frames(root).FirstOrDefault(f => f.Name == name) is { } frame)
                foreach (var child in CharacterModel.Frames(frame)) hidden.Add(child.Name);
        }
    }
}
