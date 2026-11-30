using AAReborn.Storage.Cards;
using System.Text;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Formats.Original.ClassSaves;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Storage.Saves;

namespace AAReborn.Gameplay;

public partial class GameSession
{
    public bool HasSaves()
    {
        return ClassSaveStore.HasSaves();
    }

    public IReadOnlyList<ClassSave> Catalog()
    {
        return ClassSaveStore.Catalog();
    }

    public ClassSave? ReadSave(string id)
    {
        return ClassSaveStore.Read(id);
    }

    public Error SaveActive(bool replace = false)
    {
        if (_phase == ClassPhase.Campus && (_captureCampusSnapshot is null || _canSaveCampus?.Invoke() != true))
            return Error.Busy;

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
            var resume = CaptureResume();
            classToSave = CaptureClass(classToSave);
            var moduleState = Modules?.Capture(classToSave, includeWorld: resume?.Snapshot is not null);
            snapshot = ClassSaveStore.Encode(classToSave, (long)_elapsedMs, new ClassSaveTrailer(resume, moduleState));
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or EncoderFallbackException)
        {
            GD.PushWarning($"Could not encode class save. {error.Message}");

            return Error.InvalidData;
        }

        var result = ClassSaveStore.Write(id, snapshot.Bytes, overwrite);
        if (result == Error.Ok)
        {
            _active = classToSave with
            {
                NativeState = snapshot.NativeState
            };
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

        return new(_elapsedMs, GameplayRandom.CaptureState(), characterIds, removedIds);
    }

    private ClassSaveResume? CaptureResume()
    {
        // DEVIATION: AAU skips its morning bedroom period on restore; AAReborn restores it. Reason: resume the saved morning without another sleep and date change.
        return _phase switch
        {
            ClassPhase.Night => null,
            ClassPhase.Morning => _loadedCampusResume ?? new ClassSaveResume(null),
            ClassPhase.Campus => new ClassSaveResume(_campusClock!.Period, _campusClock.ScheduledResultShown) { Snapshot = _captureCampusSnapshot!() },
            _ => throw new ArgumentOutOfRangeException(nameof(_phase))
        };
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
            members.Add(seat, Social.WithUpdatedCard(seat, member));

        return classToSave with
        {
            Progress = Social.CaptureProgress(classToSave),
            Roster = members,
            SelectedPlayer = selected is null ? null : new(classToSave.PlayerSeat, selected.CharacterId)
        };
    }
}
