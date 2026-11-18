using System.Text.Json;
using Godot;

public partial class GameSession
{
    private const string CollidingSaveSuffix = " (AAReborn)";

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
        if (_active is null || ClassData.Normalize(_active) is not { } classToSave)
            return Error.InvalidData;

        string id = ActiveId();
        if (!ClassSaveStore.ValidName(id))
            return Error.InvalidData;

        while (ClassSaveStore.Exists(id))
        {
            if (ReadSave(id) is not null)
            {
                if (_savedId != id && !replace)
                    return Error.AlreadyExists;

                break;
            }

            if (!ClassSaveStore.IsAauSidecar(id))
                return Error.FileCorrupt;

            id += CollidingSaveSuffix;
        }

        byte[] snapshot;
        try
        {
            classToSave = CaptureClass(classToSave);
            snapshot = ClassJsonSaveFormat.Encode(classToSave, (long)_elapsedMs);
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or JsonException)
        {
            GD.PushWarning($"Could not encode class save. {error.Message}");

            return Error.InvalidData;
        }

        var result = ClassSaveStore.Write(id, snapshot);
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
        return FormattableString.Invariant($"{classDetails.University}  {classDetails.Year}-{classDetails.ClassNumber}");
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
