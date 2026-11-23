using AAReborn.Characters.Creator;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private void BuildAppearance()
    {
        NumberedChoice("tanType", CreatorDocument.NativeTanChoiceCount);
        FieldSlider("tanOpacity");
    }
}
