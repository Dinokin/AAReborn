using Godot;

namespace AAReborn.Characters.Appearance.Overrides;

internal sealed partial class CardModelOverrides
{
    // Card slider IDs are the positions in AA2Unlimited’s model tables.
    // AAUnlimited/Functions/Shared/Slider.cpp, commit 312c658b256f41771a5488fbf79a677d7b4551a8.
    private static readonly SliderDefinition[][] SliderTable =
    [
        // Face
        [
            new SliderDefinition("A00_J_kuti", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_O_mimi", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1, 0))),
            new SliderDefinition("A00_J_kuti", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1, 0.9f))),
            new SliderDefinition("A00_J_mayuLrot", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1, 0))),
            new SliderDefinition("A00_J_mayuRrot", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1, 0))),
            new SliderDefinition("A00_J_meC", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0, 1))),
            new SliderDefinition("A00_O_mimiR", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, new Vector3(0.64346f, 0, 0))),
            new SliderDefinition("A00_O_mimiL", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, new Vector3(-0.64346f, 0, 0))),
            new SliderDefinition("A00_O_mimiR", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 1, 0), Vector3.Zero, new Vector3(0, -0.64346f, 0))),
            new SliderDefinition("A00_O_mimiL", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 1, 0), Vector3.Zero, new Vector3(0, -0.64346f, 0))),
            new SliderDefinition("AS00_N_megane", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1, 0))),
            new SliderDefinition("AS00_N_megane", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0, 1))),
            new SliderDefinition("AS00_N_megane", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, new Vector3(1, 0, 0), Vector3.Zero)),
            new SliderDefinition("A00_O_mimiL", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 0, 1), Vector3.Zero, new Vector3(0, 0, 0.23f))),
            new SliderDefinition("A00_O_mimiR", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 0, 1), Vector3.Zero, new Vector3(0, 0, 0.23f))),
            new SliderDefinition("A00_O_mimiL", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(1, 0, 0))),
            new SliderDefinition("A00_O_mimiR", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(-1, 0, 0))),
            new SliderDefinition("A00_O_mimiL", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0, 1))),
            new SliderDefinition("A00_O_mimiR", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0, 1))),
            new SliderDefinition("A00_J_nose", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, new Vector3(1, 0, 0), Vector3.Zero)),
            new SliderDefinition("A00_J_nose", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_J_nose", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1, 0))),
            new SliderDefinition("A00_J_nose", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 0, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_J_nosebridge", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 0, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_J_chin", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 1, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_J_chin", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 0, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_J_jaw", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_J_jaw", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 1, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_J_jaw", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1, 0))),
            new SliderDefinition("A00_J_cheek", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1, 0))),
            new SliderDefinition("A00_J_cheek", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 0, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_J_cheek", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_J_jaw_back", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0, 1))),
            new SliderDefinition("A00_J_sharkU0", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1, 0.4f))),
            new SliderDefinition("A00_J_sharkU1", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, -1, -0.4f))),
            new SliderDefinition("A00_J_sharkB0", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1, 0.4f))),
            new SliderDefinition("A00_J_sharkB1", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, -1, -0.4f))),
            new SliderDefinition("A00_J_incisorUR", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, -1, -0.2f))),
            new SliderDefinition("A00_J_incisorUL", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, -1, -0.2f))),
            new SliderDefinition("A00_J_incisorBR", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1, 0.5f))),
            new SliderDefinition("A00_J_incisorBL", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1, 0.5f))),
            new SliderDefinition("A00_J_canineUR", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, -1, -0.2f))),
            new SliderDefinition("A00_J_canineUL", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, -1, -0.2f))),
            new SliderDefinition("A00_J_canineBR", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1, 0.5f))),
            new SliderDefinition("A00_J_canineBL", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1, 0.5f))),
            new SliderDefinition("A00_J_premolarUR", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, -1, -0.2f))),
            new SliderDefinition("A00_J_premolarUL", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, -1, -0.2f))),
            new SliderDefinition("A00_J_premolarBR", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1, 0.5f))),
            new SliderDefinition("A00_J_premolarBL", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1, 0.5f))),
            new SliderDefinition("A00_J_chin", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 1, 0.4f), Vector3.Zero, new Vector3(0, 0.4f, -0.16f))),
            new SliderDefinition("S00_O_mimiR", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, new Vector3(0.64346f, 0, 0))),
            new SliderDefinition("S00_O_mimiL", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, new Vector3(-0.64346f, 0, 0))),
            new SliderDefinition("S00_O_mimiR", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 1, 0), Vector3.Zero, new Vector3(0, -0.64346f, 0))),
            new SliderDefinition("S00_O_mimiL", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 1, 0), Vector3.Zero, new Vector3(0, -0.64346f, 0))),
            new SliderDefinition("S00_O_mimiL", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 0, 1), Vector3.Zero, new Vector3(0, 0, 0.23f))),
            new SliderDefinition("S00_O_mimiR", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 0, 1), Vector3.Zero, new Vector3(0, 0, 0.23f))),
            new SliderDefinition("S00_O_mimiL", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(1, 0, 0))),
            new SliderDefinition("S00_O_mimiR", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(-1, 0, 0))),
            new SliderDefinition("S00_O_mimiL", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0, 1))),
            new SliderDefinition("S00_O_mimiR", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0, 1))),
            new SliderDefinition("S00_O_mimi", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1, 0))),
            new SliderDefinition("A00_J_nosebridge", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 1, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_J_mayuLrot", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0, 1))),
            new SliderDefinition("A00_J_mayuRrot", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0, 1))),
            new SliderDefinition("A00_J_mayuLrot", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, new Vector3(1, 0, 0), Vector3.Zero)),
            new SliderDefinition("A00_J_mayuRrot", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, new Vector3(1, 0, 0), Vector3.Zero)),
            new SliderDefinition("A00_J_teeth", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0, 1))),
            new SliderDefinition("A00_N_hitomiL", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(1, 0, 0))),
            new SliderDefinition("A00_N_hitomiR", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(-1, 0, 0))),
            new SliderDefinition("S00_N_hitomiL", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(1, 0, 0))),
            new SliderDefinition("S00_N_hitomiR", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(-1, 0, 0))),
            new SliderDefinition("A00_N_hitomiL", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1, 0))),
            new SliderDefinition("A00_N_hitomiR", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1, 0))),
            new SliderDefinition("S00_N_hitomiL", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1, 0))),
            new SliderDefinition("S00_N_hitomiR", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1, 0))),
            new SliderDefinition("A00_J_kao", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_J_mayuRrot", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(-1, 0, 0))),
            new SliderDefinition("A00_J_mayuLrot", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(1, 0, 0)))
        ],
        // Skeleton
        [
            new SliderDefinition("a01_J_Hip_010", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 1, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_Hip_010", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_Hip_010", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 0, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_ArmL_01", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_ArmR_01", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_HandL_02", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_HandR_02", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero))
            {
                Operation = AauSliderOperation.Multiply
            },
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 0, 1), Vector3.Zero, Vector3.Zero))
            {
                Operation = AauSliderOperation.Multiply
            },
            new SliderDefinition("a01_J_SiriL_010", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_SiriR_010", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_SiriL_010", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 0, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_SiriR_010", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 0, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_OyaL_01", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_OyaR_01", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_FootL_03", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 0, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_FootR_03", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 0, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_FootL_03", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_FootR_03", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_UplegL_020", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_UplegR_020", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_KataL_02", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 1, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_KataR_02", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 1, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_KataL_01", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1, 0))),
            new SliderDefinition("a01_J_KataR_01", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1, 0))),
            new SliderDefinition("a01_J_Kosi_020", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero))
            {
                Operation = AauSliderOperation.Divide
            },
            new SliderDefinition("a01_J_Kosi_020", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 0, 1), Vector3.Zero, Vector3.Zero))
            {
                Operation = AauSliderOperation.Divide
            },
            new SliderDefinition("a01_J_Neck_01", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 1), Vector3.Zero, Vector3.Zero))
            {
                Operation = AauSliderOperation.Multiply
            },
            new SliderDefinition("a01_J_Neck_02", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 1), Vector3.Zero, Vector3.Zero))
            {
                Operation = AauSliderOperation.Divide
            },
            new SliderDefinition("a_J_dan07", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 1, 1), Vector3.Zero, Vector3.Zero))
            {
                Operation = AauSliderOperation.Multiply
            },
            new SliderDefinition("a_J_dan03", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0, 1))),
            new SliderDefinition("a_J_ana03", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0, 1))),
            new SliderDefinition("a_J_dan02", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 1, 0), Vector3.Zero, Vector3.Zero))
            {
                Operation = AauSliderOperation.Multiply
            },
            new SliderDefinition("a_J_ana02", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 1, 0), Vector3.Zero, Vector3.Zero))
            {
                Operation = AauSliderOperation.Multiply
            },
            new SliderDefinition("a_J_dan06", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 1, 1), Vector3.Zero, Vector3.Zero))
            {
                Operation = AauSliderOperation.Multiply
            },
            new SliderDefinition("a_J_ana06", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 1, 1), Vector3.Zero, Vector3.Zero))
            {
                Operation = AauSliderOperation.Multiply
            },
            new SliderDefinition("a01_J_KataL_02", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_KataR_02", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_ArmL_00", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0.15f, 0, 0))),
            new SliderDefinition("a01_J_ArmR_00", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(-0.15f, 0, 0))),
            new SliderDefinition("a01_J_ArmL_00", AauTransformTarget.Frame, new AauSrt(new Vector3(0.15f, 0.15f, 0.15f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_ArmR_00", AauTransformTarget.Frame, new AauSrt(new Vector3(0.15f, 0.15f, 0.15f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_N_ribon_00", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0, 0.1f))),
            new SliderDefinition("a01_J_MuneL_01", AauTransformTarget.Frame, new AauSrt(new Vector3(0.1f, 0.1f, 0.1f), Vector3.Zero, new Vector3(0.1f, -0.15f, 0.035f))),
            new SliderDefinition("a01_J_MuneR_01", AauTransformTarget.Frame, new AauSrt(new Vector3(0.1f, 0.1f, 0.1f), Vector3.Zero, new Vector3(-0.1f, -0.15f, 0.035f))),
            new SliderDefinition("a01_J_SiriL_010", AauTransformTarget.Frame, new AauSrt(new Vector3(0.15f, 0.15f, 0.15f), Vector3.Zero, new Vector3(0.15f, 0, 0))),
            new SliderDefinition("a01_J_SiriR_010", AauTransformTarget.Frame, new AauSrt(new Vector3(0.15f, 0.15f, 0.15f), Vector3.Zero, new Vector3(-0.15f, 0, 0))),
            new SliderDefinition("a01_J_Kokan_010", AauTransformTarget.Frame, new AauSrt(new Vector3(0.1f, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_UplegL_010", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0.1f, 0, 0))),
            new SliderDefinition("a01_J_UplegR_010", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(-0.1f, 0, 0))),
            new SliderDefinition("a01_J_UplegDDL_010", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0.1f, 0, 0))),
            new SliderDefinition("a01_J_UplegDDR_010", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(-0.1f, 0, 0))),
            new SliderDefinition("a01_J_UplegDDL_020", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0.1f, 0, 0))),
            new SliderDefinition("a01_J_UplegDDR_020", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(-0.1f, 0, 0))),
            new SliderDefinition("a01_J_Neck_03", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 1, 1), Vector3.Zero, new Vector3(0, -0.4f, 0))),
            new SliderDefinition("a01_N_Zentai_010", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 1, 1), Vector3.Zero, new Vector3(0, -0.4f, 0))),
            new SliderDefinition("a01_J_MuneL_02", AauTransformTarget.Frame, new AauSrt(new Vector3(0.3f, 0.4f, 0.2f), Vector3.Zero, new Vector3(-0.18f, 0, 0))),
            new SliderDefinition("a01_J_MuneR_02", AauTransformTarget.Frame, new AauSrt(new Vector3(0.3f, 0.4f, 0.2f), Vector3.Zero, new Vector3(0.18f, 0, 0))),
            new SliderDefinition("a01_J_UplegL_010", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0, -0.75f))),
            new SliderDefinition("a01_J_UplegR_010", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0, -0.75f))),
            new SliderDefinition("a01_J_UplegDDL_010", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0, -0.75f))),
            new SliderDefinition("a01_J_UplegDDR_010", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0, -0.75f))),
            new SliderDefinition("a01_J_UplegDDL_020", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0, -0.75f))),
            new SliderDefinition("a01_J_UplegDDR_020", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0, -0.75f))),
            new SliderDefinition("a01_J_MuneL_02", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0.1f, 0))),
            new SliderDefinition("a01_J_MuneR_02", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0.1f, 0))),
            new SliderDefinition("a01_J_Neck_01", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0.2f, 0))),
            new SliderDefinition("a01_J_Neck_02", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, -0.2f, 0.0255f))),
            new SliderDefinition("a01_J_MuneL_01", AauTransformTarget.Frame, new AauSrt(new Vector3(0.1f, 0.1f, 0), Vector3.Zero, new Vector3(0.1f, -0.15f, 0))),
            new SliderDefinition("a01_J_MuneR_01", AauTransformTarget.Frame, new AauSrt(new Vector3(0.1f, 0.1f, 0), Vector3.Zero, new Vector3(-0.1f, -0.15f, 0))),
            new SliderDefinition("a01_N_ribon_00", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0, 0.1f))),
            new SliderDefinition("a01_J_MuneL_01", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 0, 0.1f), Vector3.Zero, new Vector3(0, 0, 0.035f))),
            new SliderDefinition("a01_J_MuneR_01", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 0, 0.1f), Vector3.Zero, new Vector3(0, 0, 0.035f))),
            new SliderDefinition("a01_J_SiriL_010", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 0.15f, 0.15f), Vector3.Zero, new Vector3(0.15f, 0, 0))),
            new SliderDefinition("a01_J_SiriR_010", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 0.15f, 0.15f), Vector3.Zero, new Vector3(-0.15f, 0, 0))),
            new SliderDefinition("a01_J_MuneR_01", AauTransformTarget.Frame, new AauSrt(new Vector3(0.1f, 0.1f, 0.1f), Vector3.Zero, new Vector3(0.1f, -0.1f, 0))),
            new SliderDefinition("a01_J_MuneL_01", AauTransformTarget.Frame, new AauSrt(new Vector3(0.1f, 0.1f, 0.1f), Vector3.Zero, new Vector3(-0.1f, -0.1f, 0))),
            new SliderDefinition("a01_J_MuneR_02", AauTransformTarget.Frame, new AauSrt(new Vector3(0.1f, 0.1f, 0.1f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_MuneL_02", AauTransformTarget.Frame, new AauSrt(new Vector3(0.1f, 0.1f, 0.1f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_ChikuR_01", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 0, 0.25f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_ChikuL_01", AauTransformTarget.Frame, new AauSrt(new Vector3(0, 0, 0.25f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_MuneR_01", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(-0.1f, 0, 0))),
            new SliderDefinition("a01_J_MuneL_01", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0.1f, 0, 0)))
        ],
        // Body
        [
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Bone, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 1), Vector3.Zero, new Vector3(0, 0, 0.2f))),
            new SliderDefinition("a01_J_Neck_01", AauTransformTarget.Bone, new AauSrt(new Vector3(1, 0, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_Neck_02", AauTransformTarget.Bone, new AauSrt(new Vector3(1, 0, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_ArmL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.264981031f))),
            new SliderDefinition("a01_J_UdeL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_HijiL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_ArmR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.264981031f))),
            new SliderDefinition("a01_J_UdeR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_HijiR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_TekubiL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_TekubiR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_ArmL_02", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.264981031f))),
            new SliderDefinition("a01_J_ArmR_02", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.264981031f))),
            new SliderDefinition("a01_J_Spin_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0.1f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0.06f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_UplegL_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0.15f), Vector3.Zero, new Vector3(-0.2f, 0, 0))),
            new SliderDefinition("a01_J_UplegL_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0.15f), Vector3.Zero, new Vector3(-0.1f, 0, 0))),
            new SliderDefinition("a01_J_UplegR_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0.15f), Vector3.Zero, new Vector3(0.2f, 0, 0))),
            new SliderDefinition("a01_J_UplegR_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0.15f), Vector3.Zero, new Vector3(0.1f, 0, 0))),
            new SliderDefinition("a01_J_Spin_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0.2f, 0), Vector3.Zero, new Vector3(0, -3.2f, 0))),
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0.2f, 0), Vector3.Zero, new Vector3(0, -2.0f, 0))),
            new SliderDefinition("a01_J_Spin_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0.1f, 0), Vector3.Zero, new Vector3(0, -1.2f, 0))),
            new SliderDefinition("a01_J_Spin_010", AauTransformTarget.Bone, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1.0f, 0))),
            new SliderDefinition("a01_J_UplegR_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0.15f, 0), Vector3.Zero, new Vector3(0, -1.5f, 0))),
            new SliderDefinition("a01_J_UplegL_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0.15f, 0), Vector3.Zero, new Vector3(0, -1.5f, 0))),
            new SliderDefinition("a01_J_Spin_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.15f), Vector3.Zero, new Vector3(0, 0, 0.10f))),
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.10f), Vector3.Zero, new Vector3(0, 0, 0.06f))),
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Bone, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_MuneL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0.25f, 0, 0), Vector3.Zero, new Vector3(-0.22f, 0, 0))),
            new SliderDefinition("a01_J_MuneR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0.25f, 0, 0), Vector3.Zero, new Vector3(0.22f, 0, 0))),
            new SliderDefinition("a01_J_MuneL_02", AauTransformTarget.Bone, new AauSrt(new Vector3(0.1f, 0, 0), Vector3.Zero, new Vector3(-0.1f, 0, 0))),
            new SliderDefinition("a01_J_MuneR_02", AauTransformTarget.Bone, new AauSrt(new Vector3(0.1f, 0, 0), Vector3.Zero, new Vector3(0.1f, 0, 0))),
            new SliderDefinition("a01_J_MuneL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0.2f, 0.29f, 0), Vector3.Zero, new Vector3(-0.4f, -4.4f, 0))),
            new SliderDefinition("a01_J_MuneR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0.2f, 0.29f, 0), Vector3.Zero, new Vector3(0.4f, -4.4f, 0))),
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Bone, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0, -0.75f))),
            new SliderDefinition("a01_J_ChikuL_02", AauTransformTarget.Bone, new AauSrt(new Vector3(1, 0.7f, 0), Vector3.Zero, new Vector3(-0.965f, -10.265f, 0.1f))),
            new SliderDefinition("a01_J_ChikuR_02", AauTransformTarget.Bone, new AauSrt(new Vector3(1, 0.7f, 0), Vector3.Zero, new Vector3(0.965f, -10.265f, 0.1f))),
            new SliderDefinition("a01_J_Spin_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_Spin_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.1f), Vector3.Zero, new Vector3(0, 0, 0.06f))),
            new SliderDefinition("a01_J_ArmL_02", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.264981031f))),
            new SliderDefinition("a01_J_ArmL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.264981031f))),
            new SliderDefinition("a01_J_ArmR_02", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.264981031f))),
            new SliderDefinition("a01_J_ArmR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.264981031f))),
            new SliderDefinition("a01_J_HijiL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_HijiR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_UdeL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_TekubiL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_UdeR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_TekubiR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.06f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_UplegL_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0), Vector3.Zero, new Vector3(-0.2f, 0, 0))),
            new SliderDefinition("a01_J_UplegR_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0), Vector3.Zero, new Vector3(0.2f, 0, 0))),
            new SliderDefinition("a01_J_UplegL_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.15f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_UplegR_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.15f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_UplegL_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0), Vector3.Zero, new Vector3(-0.1f, 0, 0))),
            new SliderDefinition("a01_J_UplegR_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0), Vector3.Zero, new Vector3(0.1f, 0, 0))),
            new SliderDefinition("a01_J_UplegL_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.15f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_UplegR_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.15f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_LegL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0), Vector3.Zero, new Vector3(-0.1f, 0, 0))),
            new SliderDefinition("a01_J_LegR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0), Vector3.Zero, new Vector3(0.1f, 0, 0))),
            new SliderDefinition("a01_J_LegL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.15f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_LegR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.15f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_LegL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0.15f), Vector3.Zero, new Vector3(-0.1f, 0, 0))),
            new SliderDefinition("a01_J_LegR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0.15f), Vector3.Zero, new Vector3(0.1f, 0, 0)))
        ],
        // Legs
        [
            new SliderDefinition("a01_J_UplegR_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0.15f), Vector3.Zero, new Vector3(0.1f, 0, 0))),
            new SliderDefinition("a01_J_UplegL_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0.15f), Vector3.Zero, new Vector3(-0.1f, 0, 0))),
            new SliderDefinition("a01_J_UplegR_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0.15f), Vector3.Zero, new Vector3(0.2f, 0, 0))),
            new SliderDefinition("a01_J_UplegL_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0.15f), Vector3.Zero, new Vector3(-0.2f, 0, 0))),
            new SliderDefinition("a01_J_LegL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0.15f), Vector3.Zero, new Vector3(-0.1f, 0, 0))),
            new SliderDefinition("a01_J_LegR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0.15f), Vector3.Zero, new Vector3(0.1f, 0, 0))),
            new SliderDefinition("a01_J_UplegR_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0.15f, 0), Vector3.Zero, new Vector3(0, -1.5f, 0))),
            new SliderDefinition("a01_J_UplegL_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0.15f, 0), Vector3.Zero, new Vector3(0, -1.5f, 0))),
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Bone, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 1), Vector3.Zero, new Vector3(0, 0, 0.2f))),
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0.06f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_Spin_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.15f), Vector3.Zero, new Vector3(0, 0, 0.10f))),
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.10f), Vector3.Zero, new Vector3(0, 0, 0.06f))),
            new SliderDefinition("a01_J_Spin_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0.1f, 0), Vector3.Zero, new Vector3(0, -1.2f, 0))),
            new SliderDefinition("a01_J_Spin_010", AauTransformTarget.Bone, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1.0f, 0))),
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Bone, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0, -0.75f))),
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0.2f, 0), Vector3.Zero, new Vector3(0, -2.0f, 0))),
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.06f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_UplegR_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0), Vector3.Zero, new Vector3(0.2f, 0, 0))),
            new SliderDefinition("a01_J_UplegL_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0), Vector3.Zero, new Vector3(-0.2f, 0, 0))),
            new SliderDefinition("a01_J_UplegR_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.15f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_UplegL_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.15f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_UplegR_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0), Vector3.Zero, new Vector3(0.1f, 0, 0))),
            new SliderDefinition("a01_J_UplegL_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0), Vector3.Zero, new Vector3(-0.1f, 0, 0))),
            new SliderDefinition("a01_J_UplegR_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.15f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_UplegL_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.15f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_LegL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0), Vector3.Zero, new Vector3(-0.1f, 0, 0))),
            new SliderDefinition("a01_J_LegR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0), Vector3.Zero, new Vector3(0.1f, 0, 0))),
            new SliderDefinition("a01_J_LegL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.15f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_LegR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.15f), Vector3.Zero, Vector3.Zero))
        ],
        // FrontHair
        [
            new SliderDefinition("A00_N_kamiF", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 1, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_N_kamiFtop", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 1, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_N_kamiF", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0.09f, 0))),
            new SliderDefinition("A00_N_kamiFtop", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0.09f, 0))),
            new SliderDefinition("A00_N_kamiF", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_N_kamiFtop", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_N_kamiFtop00", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 1, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_N_kamiFtop00", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0.09f, 0))),
            new SliderDefinition("A00_N_kamiFtop00", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero))
        ],
        // SideHair
        [
            new SliderDefinition("A00_N_kamiS", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 1, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_N_kamiStop", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 1, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_N_kamiS", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0.09f, 0))),
            new SliderDefinition("A00_N_kamiStop", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0.09f, 0))),
            new SliderDefinition("A00_N_kamiS", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_N_kamiStop", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero))
        ],
        // BackHair
        [
            new SliderDefinition("A00_N_kamiB", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 1, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_N_kamiBtop", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 1, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_N_kamiBtop00", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 1, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_N_kamiB", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0.09f, 0))),
            new SliderDefinition("A00_N_kamiBtop", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0.09f, 0))),
            new SliderDefinition("A00_N_kamiBtop00", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0.09f, 0))),
            new SliderDefinition("A00_N_kamiB", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_N_kamiBtop", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_N_kamiBtop00", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero))
        ],
        // ExtraHair
        [
            new SliderDefinition("A00_N_kamiO", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 1, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_N_kamiOtop", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 1, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_N_kamiO", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0.09f, 0))),
            new SliderDefinition("A00_N_kamiOtop", AauTransformTarget.Frame, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0.09f, 0))),
            new SliderDefinition("A00_N_kamiO", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("A00_N_kamiOtop", AauTransformTarget.Frame, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero))
        ],
        // FaceSliders
        [],
        // Skirt
        [
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0.06f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_Spin_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0.1f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_UplegL_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0.15f), Vector3.Zero, new Vector3(-0.2f, 0, 0))),
            new SliderDefinition("a01_J_UplegL_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0.15f), Vector3.Zero, new Vector3(-0.1f, 0, 0))),
            new SliderDefinition("a01_J_UplegR_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0.15f), Vector3.Zero, new Vector3(0.2f, 0, 0))),
            new SliderDefinition("a01_J_UplegR_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0.15f), Vector3.Zero, new Vector3(0.1f, 0, 0))),
            new SliderDefinition("a01_J_Spin_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0.2f, 0), Vector3.Zero, new Vector3(0, -3.2f, 0))),
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0.2f, 0), Vector3.Zero, new Vector3(0, -2.0f, 0))),
            new SliderDefinition("a01_J_Spin_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0.1f, 0), Vector3.Zero, new Vector3(0, -1.2f, 0))),
            new SliderDefinition("a01_J_Spin_010", AauTransformTarget.Bone, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 1.0f, 0))),
            new SliderDefinition("a01_J_UplegR_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0.15f, 0), Vector3.Zero, new Vector3(0, -1.5f, 0))),
            new SliderDefinition("a01_J_UplegL_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0.15f, 0), Vector3.Zero, new Vector3(0, -1.5f, 0))),
            new SliderDefinition("a01_J_Spin_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.15f), Vector3.Zero, new Vector3(0, 0, 0.10f))),
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.10f), Vector3.Zero, new Vector3(0, 0, 0.06f))),
            new SliderDefinition("a01_J_ArmL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.264981031f))),
            new SliderDefinition("a01_J_UdeL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_HijiL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_ArmR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.264981031f))),
            new SliderDefinition("a01_J_UdeR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_HijiR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_TekubiL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_TekubiR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_LegL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0.15f), Vector3.Zero, new Vector3(-0.1f, 0, 0))),
            new SliderDefinition("a01_J_LegR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0.15f), Vector3.Zero, new Vector3(0.1f, 0, 0))),
            new SliderDefinition("a01_J_Neck_01", AauTransformTarget.Bone, new AauSrt(new Vector3(1, 0, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_Neck_02", AauTransformTarget.Bone, new AauSrt(new Vector3(1, 0, 1), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Bone, new AauSrt(new Vector3(1, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 1), Vector3.Zero, new Vector3(0, 0, 0.2f))),
            new SliderDefinition("a01_J_MuneL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0.25f, 0, 0), Vector3.Zero, new Vector3(-0.22f, 0, 0))),
            new SliderDefinition("a01_J_MuneR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0.25f, 0, 0), Vector3.Zero, new Vector3(0.22f, 0, 0))),
            new SliderDefinition("a01_J_MuneL_02", AauTransformTarget.Bone, new AauSrt(new Vector3(0.1f, 0, 0), Vector3.Zero, new Vector3(-0.1f, 0, 0))),
            new SliderDefinition("a01_J_MuneR_02", AauTransformTarget.Bone, new AauSrt(new Vector3(0.1f, 0, 0), Vector3.Zero, new Vector3(0.1f, 0, 0))),
            new SliderDefinition("a01_J_ArmL_02", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.264981031f))),
            new SliderDefinition("a01_J_ArmR_02", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.264981031f))),
            new SliderDefinition("a01_J_MuneL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0.2f, 0.29f, 0), Vector3.Zero, new Vector3(-0.4f, -4.4f, 0))),
            new SliderDefinition("a01_J_MuneR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0.2f, 0.29f, 0), Vector3.Zero, new Vector3(0.4f, -4.4f, 0))),
            new SliderDefinition("a01_J_MuneL_02", AauTransformTarget.Frame, new AauSrt(new Vector3(0.3f, 0.4f, 0.2f), Vector3.Zero, new Vector3(-0.18f, 0, 0))),
            new SliderDefinition("a01_J_MuneR_02", AauTransformTarget.Frame, new AauSrt(new Vector3(0.3f, 0.4f, 0.2f), Vector3.Zero, new Vector3(0.18f, 0, 0))),
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Bone, new AauSrt(Vector3.Zero, Vector3.Zero, new Vector3(0, 0, -0.75f))),
            new SliderDefinition("a01_J_Spin_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_Spin_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.1f), Vector3.Zero, new Vector3(0, 0, 0.06f))),
            new SliderDefinition("a01_J_ArmL_02", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.264981031f))),
            new SliderDefinition("a01_J_ArmL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.264981031f))),
            new SliderDefinition("a01_J_ArmR_02", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.264981031f))),
            new SliderDefinition("a01_J_ArmR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.264981031f))),
            new SliderDefinition("a01_J_HijiL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_HijiR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_UdeL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_TekubiL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_UdeR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_TekubiR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 1, 1), Vector3.Zero, new Vector3(0, -15.795f, 0.346239984f))),
            new SliderDefinition("a01_J_Kosi_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.06f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_UplegL_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0), Vector3.Zero, new Vector3(-0.2f, 0, 0))),
            new SliderDefinition("a01_J_UplegR_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0), Vector3.Zero, new Vector3(0.2f, 0, 0))),
            new SliderDefinition("a01_J_UplegL_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.15f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_UplegR_020", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.15f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_UplegL_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0), Vector3.Zero, new Vector3(-0.1f, 0, 0))),
            new SliderDefinition("a01_J_UplegR_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0), Vector3.Zero, new Vector3(0.1f, 0, 0))),
            new SliderDefinition("a01_J_UplegL_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.15f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_UplegR_010", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.15f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_LegL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0), Vector3.Zero, new Vector3(-0.1f, 0, 0))),
            new SliderDefinition("a01_J_LegR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0.15f, 0, 0), Vector3.Zero, new Vector3(0.1f, 0, 0))),
            new SliderDefinition("a01_J_LegL_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.15f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_LegR_01", AauTransformTarget.Bone, new AauSrt(new Vector3(0, 0, 0.15f), Vector3.Zero, Vector3.Zero)),
            new SliderDefinition("a01_J_ChikuL_02", AauTransformTarget.Bone, new AauSrt(new Vector3(1, 0.7f, 0), Vector3.Zero, new Vector3(-0.965f, -10.265f, 0.1f))),
            new SliderDefinition("a01_J_ChikuR_02", AauTransformTarget.Bone, new AauSrt(new Vector3(1, 0.7f, 0), Vector3.Zero, new Vector3(0.965f, -10.265f, 0.1f)))
        ]
    ];

    private List<SliderValue> _sliderValues = [];

    internal static float SliderNeutral(AauSliderId id) => SliderTable[(int)id.Group][id.Index].Operation == AauSliderOperation.Add ? 0 : 1;

    private void ApplySliderValues(AauSliderValue[] records)
    {
        _sliderValues.Clear();

        foreach (AauSliderValue record in records)
        {
            var group = (int)record.Id.Group;
            int index = record.Id.Index;

            if ((uint)group >= SliderTable.Length || (uint)index >= SliderTable[group].Length || !float.IsFinite(record.Amount))
                continue;

            SliderDefinition slider = SliderTable[group][index];
            AauSrt axes = slider.Axes;
            Vector3 scale = axes.Scale * record.Amount;
            Vector3 rotation = axes.Rotation * record.Amount;
            Vector3 translation = axes.Translation * record.Amount;
            var adjustment = new AauSrt(scale, rotation, translation);
            _sliderValues.Add(new SliderValue(record.Id.Group, slider, adjustment));
        }
    }

    private readonly record struct SliderValue(AauModelGroup Group, SliderDefinition Definition, AauSrt Adjustment);

    private readonly record struct SliderDefinition(string Name, AauTransformTarget Target, AauSrt Axes)
    {
        internal AauSliderOperation Operation { get; init; }
    }
}