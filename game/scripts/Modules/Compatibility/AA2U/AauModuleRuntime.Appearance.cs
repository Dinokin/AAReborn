using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Modules.Compatibility.AA2U;

internal sealed partial class AauModuleRuntime
{
    private const int DefaultStyle = 0;
    private readonly Dictionary<int, AppearanceActor> _appearanceCards = [];

    private enum AppearanceAction
    {
        SwitchStyle = 10,
        SetClothingState = 81,
        SetMouthDecal = 83,
        SetTears = 84,
        SetEyeHighlight = 85,
        SetGlasses = 86,
        SetPose = 87,
        SetDecals = 100,
        SetSkirt = 143
    }

    private enum AppearanceExpression
    {
        CurrentStyle = 51,
        FindStyle = 64,
        Decals = 114,
        CurrentOutfit = 139,
        Skirt = 153
    }

    private enum AppearanceBoolean
    {
        MouthDecal = 39,
        Tears = 40,
        EyeHighlight = 41,
        Glasses = 42,
        PoseExists = 43
    }

    internal event Action<int>? LowDetailAppearanceChanged;

    private void RegisterAppearance(int seat, RosterMember member)
    {
        _appearanceCards.Add(seat, new(this, seat, member));
    }

    private void RemoveAppearance(int seat)
    {
        if (_appearanceCards.Remove(seat, out var appearance))
            appearance.Detach();
    }

    internal AppearanceActor? ModelAppearance(int seat, RosterMember member)
    {
        return _appearanceCards.TryGetValue(seat, out var appearance) && appearance.CharacterId == member.CharacterId ? appearance : null;
    }

    private RosterMember ApplyAppearanceStyle(int seat, RosterMember member)
    {
        return ModelAppearance(seat, member)?.BuildMember(member) ?? member;
    }

    internal RosterMember ApplyLowDetailStyle(int seat, RosterMember member)
    {
        return ModelAppearance(seat, member)?.BuildLowDetailMember(member) ?? member;
    }

    private static bool SupportsAppearanceAction(int id)
    {
        return (AppearanceAction)id is AppearanceAction.SwitchStyle or AppearanceAction.SetClothingState
            or >= AppearanceAction.SetMouthDecal and <= AppearanceAction.SetGlasses or AppearanceAction.SetDecals or AppearanceAction.SetSkirt;
    }

    private static bool SupportsAppearanceExpression(AauValueType type, int id)
    {
        return type switch
        {
            AauValueType.Integer => (AppearanceExpression)id is AppearanceExpression.CurrentStyle or AppearanceExpression.FindStyle
                or AppearanceExpression.Decals or AppearanceExpression.CurrentOutfit or AppearanceExpression.Skirt,
            AauValueType.Boolean => (AppearanceBoolean)id is >= AppearanceBoolean.MouthDecal and <= AppearanceBoolean.PoseExists,
            _ => false
        };
    }

    private sealed partial class AauInvocation
    {
        internal void ExecuteAppearanceAction(int id, AauValue[] arguments)
        {
            if (!runtime._appearanceCards.TryGetValue(arguments[0].Integer, out var appearance))
                return;

            var action = (AppearanceAction)id;
            switch (action)
            {
                case AppearanceAction.SwitchStyle:
                    appearance.SwitchStyle(arguments[1].Integer, triggerEvent.Id == AauEventId.HighDetailInitializing);
                    break;
                case AppearanceAction.SetClothingState:
                    int state = arguments[1].Integer % ((int)ClothingPreviewState.ReducedUnderwear + 1);
                    // DEVIATION: original accepts a negative remainder as a native byte; now ignores unrecognized clothing states.
                    if (state >= 0)
                    {
                        if (triggerEvent.Seat == arguments[0].Integer && triggerEvent.ClothingLoad is { } load)
                            load.Clothing = (ClothingPreviewState)state;
                        else
                            appearance.SetModelClothing((ClothingPreviewState)state);
                    }
                    break;
                case >= AppearanceAction.SetMouthDecal and <= AppearanceAction.SetGlasses:
                    appearance.SetModelEffect((CharacterModuleEffect)(action - AppearanceAction.SetMouthDecal), arguments[1].Boolean);
                    break;
                case AppearanceAction.SetDecals:
                    appearance.SetModelDecals(arguments[1].Integer, arguments[2].Integer);
                    break;
                case AppearanceAction.SetSkirt:
                    appearance.SetModelSkirt(arguments[1].Integer);
                    break;
                default:
                    throw new InvalidDataException($"AA2U appearance action {id} was not bound.");
            }
        }

        internal AauValue EvaluateAppearanceExpression(AauValueType type, int id, AauValue[] arguments)
        {
            if (!SupportsAppearanceExpression(type, id))
                throw new InvalidDataException($"AA2U {type} appearance expression {id} was not bound.");

            if (type == AauValueType.Boolean && (AppearanceBoolean)id == AppearanceBoolean.PoseExists)
                return new(runtime.PoseExists(arguments[0].String));

            var appearance = runtime._appearanceCards.GetValueOrDefault(arguments[0].Integer);
            if (type == AauValueType.Boolean)
                return new(appearance?.ModelEffect((CharacterModuleEffect)((AppearanceBoolean)id - AppearanceBoolean.MouthDecal)) ?? false);

            return (AppearanceExpression)id switch
            {
                AppearanceExpression.CurrentStyle => new(appearance?.StyleIndex ?? DefaultStyle),
                AppearanceExpression.FindStyle => new(appearance?.FindStyle(arguments[1].String) ?? DefaultStyle),
                AppearanceExpression.Decals => new(runtime.EncounterDecals(arguments[0].Integer, arguments[1].Integer)),
                AppearanceExpression.CurrentOutfit => new(appearance?.CurrentOutfit() ?? -1),
                AppearanceExpression.Skirt => new(appearance?.ModelSkirt() ?? -1),
                _ => throw new InvalidDataException($"AA2U appearance expression {id} was not bound.")
            };
        }
    }

    private int EncounterDecals(int seat, int region)
    {
        if (_encounterRoles is not { } roles || !_appearanceCards.ContainsKey(seat))
            return -1;

        return _appearanceCards.GetValueOrDefault(seat == roles.Active ? roles.Active : roles.Passive)?.ModelDecals(region) ?? -1;
    }

    private bool PoseExists(string name)
    {
        string[] parts = name.Split(['/', '\\'], StringSplitOptions.None);
        if (dataDirectory.Length == 0 || parts.Any(part => part.Length == 0 || part is "." or ".." || part.Contains(':')))
            return false;

        return File.Exists(Path.Combine(Path.Combine(dataDirectory, "..", "AAUnlimited", "poser", "poses"), Path.Combine(parts)));
    }

    internal sealed partial class AppearanceActor(AauModuleRuntime runtime, int seat, RosterMember registeredMember)
    {
        private IReadOnlyList<AauStyle>? _styles;
        private int _lowDetailStyle = registeredMember.AauStyleIndex;
        private int _activeModels;
        private bool _styleSwitched;
        private bool _deferredLowDetail;
        private bool _lowDetailStyleSwitched;
        private bool _attached = true;

        internal Guid CharacterId => registeredMember.CharacterId;
        internal int StyleIndex { get; private set; } = registeredMember.AauStyleIndex;

        internal ClothingPreviewState? Initializing()
        {
            var load = new AauClothingLoad();
            if (_attached)
                runtime.Dispatch(new(AauEventId.HighDetailInitializing, seat)
                {
                    ClothingLoad = load
                });

            return load.Clothing;
        }

        internal void Loaded(bool initial)
        {
            if (!_attached)
                return;

            if (initial)
                _activeModels++;

            runtime.Dispatch(new(AauEventId.HighDetailLoaded, seat));
            if (initial)
                RefreshDeferredLowDetail();
        }

        internal void Despawning(AauRenderedModel? model)
        {
            if (!_attached)
                return;

            var activeModel = _renderedModel;
            _renderedModel = model;
            try
            {
                runtime.Dispatch(new(AauEventId.HighDetailDespawning, seat));
            }
            finally
            {
                if (ReferenceEquals(_renderedModel, model))
                    _renderedModel = _attached && !ReferenceEquals(activeModel, model) ? activeModel : null;
            }

            _activeModels--;
            if (_activeModels == 0)
                RefreshDeferredLowDetail();
        }

        internal void Detach()
        {
            _attached = false;
            _renderedModel = null;
        }

        internal int FindStyle(string name)
        {
            var styles = Styles();
            for (int index = 0; index < styles.Count; index++)
            {
                if (string.Equals(styles[index].Name, name, StringComparison.Ordinal))
                    return index;
            }

            return DefaultStyle;
        }

        internal void SwitchStyle(int index, bool highDetailInitializing)
        {
            if ((uint)index < (uint)Math.Max(1, Styles().Count))
            {
                _deferredLowDetail = !_lowDetailStyleSwitched || index != _lowDetailStyle;
                _styleSwitched = true;
                StyleIndex = index;
            }

            runtime.Storage.SetCard(runtime._cards[seat].StorageKey, AauClassStorage.StyleKey, new(StyleIndex));
            if (!highDetailInitializing && _activeModels == 0)
                RefreshDeferredLowDetail();
        }

        internal RosterMember BuildMember(RosterMember member)
        {
            return ApplyStyle(member, StyleIndex, _styleSwitched);
        }

        internal RosterMember BuildLowDetailMember(RosterMember member)
        {
            return ApplyStyle(member, _lowDetailStyle, _lowDetailStyleSwitched);
        }

        internal int? StyleBodyByte(int nativeOffset)
        {
            if (_styleSwitched && (uint)StyleIndex < (uint)Styles().Count && Styles()[StyleIndex].Data is { } fields)
                return AauCardMetadata.StyleBodyByte(fields, nativeOffset);

            return null;
        }

        private RosterMember ApplyStyle(RosterMember member, int index, bool copyNativeFields)
        {
            if (!copyNativeFields || member.NativeCard is not { } card)
                return member.AauStyleIndex == index ? member : member with
                {
                    AauStyleIndex = index
                };

            var styles = Styles();
            if ((uint)index >= (uint)styles.Count || styles[index].Data is not { } fields)
                return member with
                {
                    AauStyleIndex = index
                };

            byte[] native = (byte[])card.Clone();
            AauCardMetadata.ApplyStyle(fields, native.AsSpan(RosterCard.PreviewLength(native)));

            return member with
            {
                NativeCard = native,
                AauStyleIndex = index
            };
        }

        private IReadOnlyList<AauStyle> Styles()
        {
            if (_styles is null)
            {
                byte[]? card = registeredMember.ImportedCardData ?? registeredMember.NativeCard;
                _styles = card is null ? [] : CardModelOverrides.ReadStyle(card, RosterCard.PreviewLength(card), DefaultStyle, loadAssets: false)?.Styles ?? [];
            }

            return _styles;
        }

        private void RefreshDeferredLowDetail()
        {
            if (!_deferredLowDetail)
                return;

            _lowDetailStyle = StyleIndex;
            _deferredLowDetail = false;
            _lowDetailStyleSwitched = true;
            runtime.LowDetailAppearanceChanged?.Invoke(seat);
        }
    }
}
