using Godot;

public partial class CreatorScreen
{
    // Preview state is deliberately separate from the saved outfit choice.
    private CharacterModel.EncounterOutfit? PreviewOutfit()
    {
        return _clothingState == 1 ? null :
        new(
            _clothingState,
            false,
            HideSkirt: _clothingState is 0 or 3,
            Socks: _clothingState == 0 ? 0 : null,
            Shoes: _clothingState is 0 or 3 ? 0 : null);
    }

    private void RefreshClothingStates()
    {
        var states = ClothingStates();
        if (!states.Any(
            s => s.Id == _clothingState))
        {
            _clothingState = 1;
            QueuePreview();
        }
        _clothingStatePicker.Clear();
        foreach (var state in states)
        {
            _clothingStatePicker.AddItem(state.Name, state.Id);
        }

        _clothingStatePicker.Select(
            states.FindIndex(
                s => s.Id == _clothingState));
    }

    private readonly Dictionary<(int Gender, int Height, int Slot), List<(int Id, string Name)>> _clothingStatesCache = [];

    private List<(int Id, string Name)> ClothingStates()
    {
        var result = new List<(int Id, string Name)>
        {
            (1, "Dressed")
        };
        string prefix = Document.Gender == 0 ? "S00" : "A00";
        int height = (int)Document.Get(Document.Gender == 0 ? "maleHeight" : "height");
        int slot = WardrobeFile.StyleId(Document.Wardrobe, _useCase);
        var key = (Document.Gender, height, slot);
        if (_clothingStatesCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        foreach (var state in new[]
        {
            (2, "Partly undressed"),
            (3, "Underwear")
        })
        {
            string file = $"{prefix}_{slot:00}_{height:00}_{state.Item1:00}.xx";
            if (Assets.Instance.ReadMember("jg2p01_00_00", file) is not null || Assets.Instance.ReadRegisteredMember("jg2p01_", file) is not null)
            {
                result.Add(state);
            }
        }
        result.Add((0, "Naked"));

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
            if (!settings.GetValue("sound", key + "_enabled").AsBool())
            {
                return;
            }

            volume = settings.GetValue("sound", key + "_volume").AsSingle() / 100;
        }
        _voicePreview.Stream = voice;
        _voicePreview.PitchScale = CharacterVoice.PitchScale((int)Document.Get("voicePitch"));
        _voicePreview.VolumeDb = settings?.ChannelVolumeDb("voice", volume) ?? 0;
        _voicePreview.Play();
    }
}
