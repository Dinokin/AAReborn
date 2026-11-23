namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private const int PngChunkOverheadBytes = 12;
    internal const int TanComponentCount = 5;
    internal sealed record Redirect(string Archive, string Member, string TargetArchive, string TargetMember);
    private readonly List<Redirect> _redirects = [];
    private string _tan = "";
    private bool _hasTanColor;
    private uint _tanColor;
}
