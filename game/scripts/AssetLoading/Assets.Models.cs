using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.Original.Models;

namespace AAReborn.AssetLoading;

public partial class Assets
{
    internal XxModel ReadModel(byte[] bytes, CardModelOverrides? overrides = null, string modelName = "", bool skipTextures = false)
    {
        var model = XxModel.DecodeNative(bytes, modelName, ReadGlobalTexture, skipTextures);

        if (model.SupportsObjectOverrides && overrides is { HasObjectOverrides: true })
            model = model with
            {
                Root = overrides.ApplyObjectOverrides(model.Root)
            };

        model.ValidateMaterialIndices();

        if (overrides is not null)
        {
            model = model with
            {
                Root = overrides.ApplyTransforms(model.Root, modelName)
            };

            overrides.ApplySubmeshRules(model);
        }

        return model;
    }
}