using AAReborn.Storage.Cards;
using System.Text;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Formats.Original.ClassSaves;
using AAReborn.Gameplay.Class;
using AAReborn.Storage.Saves;

namespace AAReborn.Gameplay;

public partial class GameSession
{
    public bool HasSaves()
    {
        return ClassSaveStore.HasSaves();
    }

    public ClassCatalog Catalog()
    {
        return ClassSaveStore.Catalog();
    }

    public ClassSave? ReadSave(string id)
    {
        return ClassSaveStore.Read(id);
    }

    public Error SaveActive(bool replace = false)
    {
        return SaveActive(replace, CampusResume);
    }

    internal Error SaveActive(bool replace, ClassSaveResume? campusResume)
    {
        if (_active is null || ClassData.Normalize(_active) is not { } classToSave)
            return Error.InvalidData;

        string id = ActiveId();
        bool overwrite = _savedId == id || replace;
        var preflight = ClassSaveStore.Preflight(id, overwrite);
        if (preflight != Error.Ok)
            return preflight;

        EncodedClassSave snapshot;
        try
        {
            classToSave = CaptureClass(classToSave);
            // DEVIATION: AAU skips its morning bedroom period on restore; AAReborn restores it. Reason: resume the saved morning without another sleep and date change.
            var resume = campusResume ?? (_phase == ClassPhase.Morning ? new ClassSaveResume(null) : null);
            snapshot = ClassSaveStore.Encode(classToSave, (long)_elapsedMs, resume, Modules?.Storage.Snapshot());
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or EncoderFallbackException)
        {
            GD.PushWarning($"Could not encode class save. {error.Message}");

            return Error.InvalidData;
        }

        var result = ClassSaveStore.Write(id, snapshot.Bytes, overwrite);
        if (result == Error.Ok)
        {
            foreach (var (seat, member) in classToSave.Roster)
                snapshot.NativeState.Members[seat] = snapshot.NativeState.Members[seat] with { Member = member };

            _active = classToSave with { NativeState = snapshot.NativeState };
            Social.RebindSavedCards(_active);
            _savedId = id;
            CatalogChanged?.Invoke();
        }

        return result;
    }

    public Error EraseSave(string id)
    {
        var result = ClassSaveStore.Erase(id);
        if (result == Error.Ok)
            CatalogChanged?.Invoke();

        return result;
    }

    private ClassData CaptureClass(ClassData classToSave)
    {
        classToSave = CharacterCardAssets.InstallClass(classToSave, Assets.DataDirectory);
        var selected = classToSave.Roster.GetValueOrDefault(classToSave.PlayerSeat);
        var members = new Dictionary<int, RosterMember>();
        foreach (var (seat, member) in classToSave.Roster)
        {
            var updated = Social.WithUpdatedCard(seat, member);
            updated = Modules?.ModelAppearance(seat, updated)?.BuildMember(updated) ?? updated;
            members.Add(seat, Modules?.CaptureProgramState(seat, updated) ?? updated);
        }

        return classToSave with
        {
            Progress = Social.CaptureProgress(classToSave),
            Roster = members,
            SelectedPlayer = selected is null ? null : new(classToSave.PlayerSeat, selected.CharacterId)
        };
    }
}
