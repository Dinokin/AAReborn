using Godot;

public partial class CreatorScreen
{
    private const int VoiceVolumePercentageScale = 100;

    // Preview state is deliberately separate from the saved outfit choice.
    private CharacterModel.EncounterOutfit? PreviewOutfit()
    {
        if (_clothingState == (int)ClothingPreviewState.Dressed)
        {
            return null;
        }

        bool hideSkirt = _clothingState is (int)ClothingPreviewState.Naked or (int)ClothingPreviewState.Underwear;
        int? socks = _clothingState == (int)ClothingPreviewState.Naked ? 0 : null;
        int? shoes = hideSkirt ? 0 : null;

        return new(
            _clothingState,
            false,
            HideSkirt: hideSkirt,
            Socks: socks,
            Shoes: shoes);
    }

    private void RefreshClothingStates()
    {
        var states = ClothingStates();
        if (!states.Any(
            s => s.Id == _clothingState))
        {
            _clothingState = (int)ClothingPreviewState.Dressed;
            QueuePreview();
        }
        _clothingStatePicker.Clear();
        foreach (var state in states)
        {
            _clothingStatePicker.AddItem(state.Name, state.Id);
        }

        global::Godot.OptionButton receiverClothingStatePicker = _clothingStatePicker;
        int computedIdx = states.FindIndex(
            s => s.Id == _clothingState);
        receiverClothingStatePicker.Select(
            computedIdx);
    }

    private readonly Dictionary<(int Gender, int Height, int Slot), List<CreatorCatalog.Choice>> _clothingStatesCache = [];

    private List<CreatorCatalog.Choice> ClothingStates()
    {
        var result = new List<CreatorCatalog.Choice>
        {
            new((int)ClothingPreviewState.Dressed, "Dressed")
        };
        string prefix = Document.Gender == 0 ? "S00" : "A00";
        string heightKey = Document.Gender == 0 ? "maleHeight" : "height";
        int height = (int)Document.Get(heightKey);
        int slot = WardrobeFile.StyleId(Document.Wardrobe, _useCase);
        var key = (Document.Gender, height, slot);
        if (_clothingStatesCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        foreach (var state in new CreatorCatalog.Choice[]
        {
            new((int)ClothingPreviewState.PartlyUndressed, "Partly undressed"),
            new((int)ClothingPreviewState.Underwear, "Underwear")
        })
        {
            string file = $"{prefix}_{slot:00}_{height:00}_{state.Id:00}.xx";
            if (Assets.Instance.ReadMember("jg2p01_00_00", file) is not null || Assets.Instance.ReadRegisteredMember("jg2p01_", file) is not null)
            {
                result.Add(state);
            }
        }
        var naked = new CreatorCatalog.Choice((int)ClothingPreviewState.Naked, "Naked");
        result.Add(naked);

        return _clothingStatesCache[key] = result;
    }

    private void PlayVoicePreview()
    {
        _voicePreview.Stop();
        int personality = (int)Document.Get("personality");
        if (CampusLowTalk.VoiceCode(personality) is not { } code || Assets.Instance.Voice(code, "") is not { } voice)
        {
            return;
        }

        var settings = GameSettings.Instance;
        float volume = 1;
        if (settings is not null && (uint)personality < GameSettings.Personalities.Length)
        {
            string key = GameSettings.Personalities[personality].ToLowerInvariant();
            string enabledKey = key + "_enabled";
            if (!settings.GetValue("sound", enabledKey).AsBool())
            {
                return;
            }

            string volumeKey = key + "_volume";
            volume = settings.GetValue("sound", volumeKey).AsSingle() / VoiceVolumePercentageScale;
        }
        _voicePreview.Stream = voice;
        var voicePreview = _voicePreview;
        int voicePitch = (int)Document.Get("voicePitch");
        voicePreview.PitchScale = CharacterVoice.PitchScale(voicePitch);
        _voicePreview.VolumeDb = settings?.ChannelVolumeDb("voice", volume) ?? 0;
        _voicePreview.Play();
    }
}
