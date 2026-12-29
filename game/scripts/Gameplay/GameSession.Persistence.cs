using System.Text;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Formats.Original.ClassSaves;
using AAReborn.Formats.Reborn;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Modules;
using AAReborn.Storage.Cards;
using AAReborn.Storage.Saves;
using Godot;

namespace AAReborn.Gameplay;

public partial class GameSession
{
    private CampusSimulation? _campus;
    private Func<bool>? _canSaveCampus;
    private Func<CampusPresentationCheckpoint>? _captureCampusPresentation;
    private ClassSaveResume? _loadedCampusResume;
    private Task<ClassSaveStore.Publication>? _publishing;

    public event Action? CatalogChanged;

    internal async Task ResumeClassAsync(ClassSave record)
    {
        switch (record.Resume?.SnapshotStatus)
        {
            case CampusSnapshotStatus.Invalid:
                throw new InvalidDataException("The campus snapshot is incomplete or damaged.");
            case CampusSnapshotStatus.UnsupportedVersion:
                throw new InvalidDataException("The campus snapshot was saved with an unsupported version.");
            case CampusSnapshotStatus.Complete:
            case CampusSnapshotStatus.Bedroom:
            case null:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(record));
        }

        if (record.Resume?.Snapshot?.Autonomy.Planning is { } planning)
            NpcPlanner.ValidatePlanningReplay(planning, Assets.Instance.ReadMember);

        Assets.ResetClassCaches(true);
        ClassData loaded;
        AauModuleSession.PreparedRoster? prepared;

        try
        {
            loaded = CardAssetInstaller.InstallClass(record.SavedClass, Assets.DataDirectory);
            // Embedded files must be installed before resolving loose module replacements.
            prepared = await Assets.Instance.PrepareInBackground(stop => AauModuleSession.ReadRoster(loaded, stop), CancellationToken.None);
        }
        catch
        {
            Assets.ResetClassCaches(_active is not null);

            throw;
        }

        if (prepared is null || Instance != this)
            return;

        CloseModules();
        ResetCampusCheckpoint();

        if (record.Resume is { Period: not null and not CampusPeriod.Home } campusResume)
            _loadedCampusResume = campusResume;

        _classGeneration++;
        _active = loaded;
        Social.Load(_active);

        _phase = record.Resume is { Period: not CampusPeriod.Home } ? ClassPhase.Morning : ClassPhase.Night;
        _savedId = record.Id;

        if (record.Resume?.Snapshot is { } snapshot)
        {
            _elapsedMs = snapshot.Session.PlaytimeMs;
            Social.RestoreCheckpoint(snapshot.Social);
        }
        else
        {
            _elapsedMs = record.PlaytimeMs;
        }

        OpenModules(record.ModuleState, prepared);
    }

    private void ResetCampusCheckpoint()
    {
        ClearCampusBinding();
        _loadedCampusResume = null;
    }

    internal void AttachCampus(CampusSimulation campus, Func<bool> canSave, Func<CampusPresentationCheckpoint> capture)
    {
        _campus = campus;
        _canSaveCampus = canSave;
        _captureCampusPresentation = capture;
    }

    internal void DetachCampus(CampusSimulation campus)
    {
        if (!ReferenceEquals(_campus, campus))
            return;

        ClearCampusBinding();
    }

    private void ClearCampusBinding()
    {
        Modules?.DetachWorld();
        _campus = null;
        _canSaveCampus = null;
        _captureCampusPresentation = null;
    }

    internal async Task<Error> SaveActiveAsync(bool replace)
    {
        if (_publishing is not null)
            return Error.Busy;

        if (_phase == ClassPhase.Campus && (_campus is null || _canSaveCampus?.Invoke() != true))
            return Error.Busy;

        if (_active is null || ClassData.Normalize(_active) is not { } classToSave)
            return Error.InvalidData;

        ClassData source = _active;
        int generation = _classGeneration;
        var originalRoster = new Dictionary<int, RosterMember>(source.Roster);
        string id = ActiveId();
        bool overwrite = _savedId == id || replace;

        ClassSaveStore.Publication publication;

        try
        {
            ClassSaveResume resume = CaptureResume();
            classToSave = CaptureClass(classToSave);
            AauModuleSave? moduleState = Modules?.Capture(classToSave, resume.Snapshot is not null);
            ReadOnlyMemory<byte> bytes = ClassSaveFile.Write(classToSave, (long)_elapsedMs, new ClassSaveTrailer(resume, moduleState));
            var expected = new SaveExpectation(resume.Period, resume.Snapshot is null ? CampusSnapshotStatus.Bedroom : CampusSnapshotStatus.Complete, moduleState is not null);
            _publishing = ClassSaveStore.WriteAsync(id, bytes, expected, overwrite);
            publication = await _publishing;
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or EncoderFallbackException)
        {
            Assets.Log?.Warn($"Could not encode class save. {error.Message}");

            return Error.InvalidData;
        }
        finally
        {
            _publishing = null;
        }

        if (publication.State is { } state && ReferenceEquals(Instance, this) && generation == _classGeneration && _active is not null)
        {
            if (ReferenceEquals(_active, source) && MatchesRoster(source, originalRoster))
            {
                foreach ((int seat, RosterMember member) in classToSave.Roster)
                {
                    state.Members[seat] = state.Members[seat] with
                    {
                        CharacterId = member.CharacterId
                    };
                }

                _active = classToSave with
                {
                    NativeState = state
                };

                Social.RebindSavedCards(_active);
            }

            _savedId = id;
            CatalogChanged?.Invoke();
        }

        return publication.Status;
    }

    private static bool MatchesRoster(ClassData source, Dictionary<int, RosterMember> originalRoster)
    {
        if (source.Roster.Count != originalRoster.Count)
            return false;

        foreach ((int seat, RosterMember member) in originalRoster)
        {
            if (!source.Roster.TryGetValue(seat, out RosterMember? current) || !ReferenceEquals(member, current))
                return false;
        }

        return true;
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
            ClassPhase.Campus => new ClassSaveResume(_campusClock!.Period)
            {
                Snapshot = _campus!.CaptureSnapshot(_captureCampusPresentation!)
            },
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
        classToSave = CardAssetInstaller.InstallClass(classToSave, Assets.DataDirectory);
        RosterMember? selected = classToSave.Roster.GetValueOrDefault(classToSave.PlayerSeat);
        var members = new Dictionary<int, RosterMember>();

        foreach ((int seat, RosterMember member) in classToSave.Roster)
            members.Add(seat, Social.WithUpdatedCard(seat, member));

        return classToSave with
        {
            Progress = Social.CaptureProgress(classToSave),
            Roster = members,
            SelectedPlayer = selected is null ? null : new SelectedPlayerIdentity(classToSave.PlayerSeat, selected.CharacterId)
        };
    }
}