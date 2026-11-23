using System.Text;
using Godot;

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
        return SaveActive(replace, null);
    }

    internal Error SaveActive(bool replace, ClassSaveResume? campusResume)
    {
        if (_active is null || ClassData.Normalize(_active) is not { } classToSave)
            return Error.InvalidData;

        string id = ActiveId();
        if (!ClassSaveStore.ValidName(id))
            return Error.InvalidData;

        if (ClassSaveStore.Exists(id))
        {
            if (ReadSave(id) is null)
                return Error.FileCorrupt;
            if (_savedId != id && !replace)
                return Error.AlreadyExists;
        }

        byte[] snapshot;
        try
        {
            classToSave = CaptureClass(classToSave);
            // DEVIATION: AAU skips its morning bedroom period on restore; AAReborn restores it. Reason: resume the saved morning without another sleep and date change.
            var resume = campusResume ?? (_phase == ClassPhase.Morning ? new ClassSaveResume(null) : null);
            snapshot = ClassSaveFile.Write(classToSave, (long)_elapsedMs, resume, Modules!.Storage.CaptureStyles(classToSave.Roster));
            var native = ClassSaveFile.Read(snapshot, id, 0).SavedClass.NativeState!;
            foreach (var (seat, member) in classToSave.Roster)
            {
                native.Members[seat] = native.Members[seat] with
                {
                    Member = member
                };
            }

            classToSave = classToSave with
            {
                NativeState = native
            };
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or EncoderFallbackException)
        {
            GD.PushWarning($"Could not encode class save. {error.Message}");

            return Error.InvalidData;
        }

        var result = ClassSaveStore.Write(id, snapshot, _savedId == id || replace);
        if (result == Error.Ok)
        {
            _active = classToSave;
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

    public static string ClassNameText(ClassData classDetails)
    {
        return FormattableString.Invariant($"{classDetails.University} Year {classDetails.Year} Class {classDetails.ClassNumber}");
    }

    private ClassData CaptureClass(ClassData classToSave)
    {
        classToSave = CharacterCardAssets.InstallClass(classToSave, Assets.DataDirectory);
        var selected = classToSave.Roster.GetValueOrDefault(classToSave.PlayerSeat);
        var members = new Dictionary<int, RosterMember>();
        foreach (var (seat, member) in classToSave.Roster)
            members.Add(seat, Modules!.CaptureCard(seat, Social.WithUpdatedCard(seat, member)));

        return classToSave with
        {
            Progress = Social.CaptureProgress(classToSave),
            Roster = members,
            SelectedPlayer = selected is null ? null : new(classToSave.PlayerSeat, selected.CharacterId)
        };
    }
}
