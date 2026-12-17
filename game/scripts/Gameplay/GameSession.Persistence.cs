using System.Text;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Formats.Original.ClassSaves;
using AAReborn.Formats.Reborn;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Storage.Cards;
using AAReborn.Storage.Saves;
using Godot;

namespace AAReborn.Gameplay;

public partial class GameSession
{
    public Error SaveActive(bool replace = false)
    {
        if (_phase == ClassPhase.Campus && (_captureCampusSnapshot is null || _canSaveCampus?.Invoke() != true))
            return Error.Busy;

        if (_active is null || ClassData.Normalize(_active) is not { } classToSave)
            return Error.InvalidData;

        string id = ActiveId();
        bool overwrite = _savedId == id || replace;
        Error preflight = ClassSaveStore.Preflight(id, overwrite);

        if (preflight != Error.Ok)
            return preflight;

        EncodedClassSave snapshot;

        try
        {
            ClassSaveResume resume = CaptureResume();
            classToSave = CaptureClass(classToSave);
            AauModuleSave? moduleState = Modules?.Capture(classToSave, resume.Snapshot is not null);
            snapshot = ClassSaveStore.Encode(classToSave, (long)_elapsedMs, new ClassSaveTrailer(resume, moduleState));
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or EncoderFallbackException)
        {
            GD.PushWarning($"Could not encode class save. {error.Message}");

            return Error.InvalidData;
        }

        Error result = ClassSaveStore.Write(id, snapshot.Bytes, overwrite);

        if (result == Error.Ok)
        {
            _active = classToSave with { NativeState = snapshot.NativeState };
            Social.RebindSavedCards(_active);
            _savedId = id;
            CatalogChanged?.Invoke();
        }

        return result;
    }

    internal CampusSessionCheckpoint CaptureCampusSession()
    {
        var characterIds = _active!.Roster.ToDictionary(entry => entry.Key, entry => entry.Value.CharacterId);
        var removedIds = _active.RemovedMembers.ToDictionary(entry => entry.Key, entry => entry.Value.Identity.CharacterId);

        return new CampusSessionCheckpoint(_elapsedMs, characterIds, removedIds);
    }

    private ClassSaveResume CaptureResume()
    {
        // DEVIATION: AAU skips its morning bedroom period on restore; AAReborn restores it. Reason: resume the saved morning without another sleep and date change.
        return _phase switch
        {
            ClassPhase.Night => new ClassSaveResume(CampusPeriod.Home),
            ClassPhase.Morning => _loadedCampusResume ?? new ClassSaveResume(null),
            ClassPhase.Campus => new ClassSaveResume(_campusClock!.Period) { Snapshot = _captureCampusSnapshot!() },
            _ => throw new ArgumentOutOfRangeException(nameof(_phase))
        };
    }

    public Error EraseSave(string id)
    {
        Error result = ClassSaveStore.Erase(id);

        if (result == Error.Ok)
            CatalogChanged?.Invoke();

        return result;
    }

    private ClassData CaptureClass(ClassData classToSave)
    {
        classToSave = CharacterCardAssets.InstallClass(classToSave, Assets.DataDirectory);
        RosterMember? selected = classToSave.Roster.GetValueOrDefault(classToSave.PlayerSeat);
        var members = new Dictionary<int, RosterMember>();

        foreach ((int seat, RosterMember member) in classToSave.Roster)
            members.Add(seat, Social.WithUpdatedCard(seat, member));

        return classToSave with { Progress = Social.CaptureProgress(classToSave), Roster = members, SelectedPlayer = selected is null ? null : new SelectedPlayerIdentity(classToSave.PlayerSeat, selected.CharacterId) };
    }
}