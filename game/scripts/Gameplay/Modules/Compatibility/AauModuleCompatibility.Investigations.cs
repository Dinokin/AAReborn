using AAReborn.Formats.AA2U;
using AAReborn.Formats.Reborn;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using Godot;
using Invocation = AAReborn.Gameplay.Modules.AauModuleSession.Invocation;
using ModuleMember = AAReborn.Gameplay.Modules.AauModuleSession.ModuleMember;

namespace AAReborn.Gameplay.Modules.Compatibility;

internal sealed partial class AauModuleCompatibility
{
    private const string InvestigatorFlag = "Detective";
    private const string AssignedInvestigation = "Murder Case";
    private const string LatestInvestigation = "Latest murder case";
    private const string LatestVictimSeat = "Latest murdered seat";
    private const string ClosedInvestigation = "CLOSED";
    private const string ColdInvestigation = "COLD";
    private const int ConfidantThreshold = 600;
    private const int GossipThreshold = 300;
    private const int DispositionLoveWeight = 2;

    private static readonly string[] InvestigationReputationFlags = ["Murderous", "Cheating", "Sex Crazed", "Brute", "Blackmailer", "Delinquent", "Dominant", "Forceful", "Homewrecker", "Hot Body", "Insecure", "Kidnapper", "Killer", "Martial Artist", "Moody", "Paranoid", "Pheromones", "Profane", "Resentful", "Sadist", "Saint", "Seducer", "Sex Addict", "Shaming", "Stalker", "Thief", "White Knight"];

    internal void RecordInvestigationRemoval(CampusSpecialRemoval removal, Guid departingId)
    {
        if (removal.Attack is not { } attack || !_members.Values.Any(IsInvestigator))
            return;

        CampusSpecialAttackRequest request = attack.Request;
        Guid attackedId = removal.Seat == request.Recipient ? attack.RecipientId : attack.InitiatorId;

        if (departingId != attackedId)
            return;

        // DEVIATION: original infers the aggressor from its last observed action; now use the resolved attack and card identities. Reason: removal follows the end of the contact routine.
        if (removal.Seat != request.Recipient || _game.ModuleMemberAt(request.Initiator)?.CharacterId != attack.InitiatorId)
        {
            _classStorage[LatestInvestigation] = new AauValue(ClosedInvestigation);

            return;
        }

        var investigation = $"{SnapshotTargetKey(removal.Seat)}'s murder case";

        if (_classStorage.GetValueOrDefault(LatestInvestigation).String == investigation && _classStorage.ContainsKey(investigation))
            return;

        _classStorage[investigation] = CaptureInvestigation(request);
        _classStorage[LatestInvestigation] = new AauValue(investigation);
        _classStorage[LatestVictimSeat] = new AauValue(removal.Seat);
    }

    private AauStoredValue CaptureInvestigation(CampusSpecialAttackRequest attack)
    {
        var seats = new Dictionary<int, string>();

        for (var seat = 0; seat < GameSession.SeatCount; seat++)
        {
            if (SnapshotTargetKey(seat) is { } key)
                seats.Add(seat, key);
        }

        var members = new AauStoredValue[GameSession.SeatCount];
        CampusSocialState social = _game.Social;

        foreach ((int seat, string key) in seats)
        {
            CampusAiActivity activity = social.AiActivity(seat);
            bool attacker = seat == attack.Initiator;
            var relationships = new AauStoredValue[GameSession.SeatCount];

            foreach (int target in seats.Keys)
            {
                if (target != seat)
                    relationships[target] = new AauStoredValue([AauModuleSession.ReadDirectedRelationshipPoints(social, new CampusDirectedPair(seat, target)).ToStoredValue(), new AauValue(social.HasLover(seat, target))]);
            }

            members[seat] = new AauStoredValue(new Dictionary<string, AauStoredValue>(StringComparer.Ordinal)
            {
                ["card"] = new AauValue(key),
                ["room"] = new AauValue(activity.RoomId ?? _currentRoom(seat)),
                ["action"] = new AauValue(attacker ? (int)attack.Action : activity.ActionId),
                ["movement"] = new AauValue(attacker ? (int)CampusAiState.Executing : activity.AiState),
                ["target"] = new AauValue(attacker ? attack.Recipient : activity.ControllerTargetSeat ?? AauModuleSession.NoSeat),
                ["relationships"] = new(relationships)
            });
        }

        return new AauStoredValue(new Dictionary<string, AauStoredValue>(StringComparer.Ordinal)
        {
            ["victim"] = new AauValue(attack.Recipient),
            ["culprit"] = new AauValue(attack.Initiator),
            ["members"] = new(members)
        });
    }

    private static bool IsInvestigator(ModuleMember member) => member.Storage.GetValueOrDefault(InvestigatorFlag) is { Type: AauValueKind.Boolean, Boolean: true };

    private InvestigationHeader? InvestigationHeaderFor(string name)
    {
        AauStoredValue stored = _classStorage.GetValueOrDefault(name);

        if (stored.Field("victim") is not { Type: AauValueKind.Integer } victim || stored.Field("culprit") is not { Type: AauValueKind.Integer } culprit || victim.Integer == culprit.Integer || (uint)victim.Integer >= GameSession.SeatCount || (uint)culprit.Integer >= GameSession.SeatCount || stored.Field("members").List is not { Count: GameSession.SeatCount } rows)
            return null;

        return ReadStoredInvestigationMember(rows[victim.Integer]) is not null && ReadStoredInvestigationMember(rows[culprit.Integer]) is not null ? new InvestigationHeader(victim.Integer, culprit.Integer, rows) : null;
    }

    private Investigation? ReadInvestigation(string name)
    {
        if (InvestigationHeaderFor(name) is not { } header)
            return null;

        var members = new Dictionary<int, InvestigationMember>();

        for (var seat = 0; seat < header.Members.Count; seat++)
        {
            if (ReadInvestigationMember(header.Members[seat]) is { } member)
                members.Add(seat, member);
        }

        return new Investigation(header.Victim, header.Culprit, members);
    }

    private static StoredInvestigationMember? ReadStoredInvestigationMember(AauStoredValue stored)
    {
        if (stored.Field("card") is not { Type: AauValueKind.String } card || stored.Field("room") is not { Type: AauValueKind.Integer } room || stored.Field("action") is not { Type: AauValueKind.Integer } action || stored.Field("movement") is not { Type: AauValueKind.Integer } || stored.Field("target") is not { Type: AauValueKind.Integer } target || stored.Field("relationships").List is not { Count: GameSession.SeatCount } rows)
            return null;

        return new StoredInvestigationMember(card.String, new InvestigationActivity(room.Integer, (CampusAction)action.Integer, target.Integer == AauModuleSession.NoSeat ? null : target.Integer), rows);
    }

    private static InvestigationMember? ReadInvestigationMember(AauStoredValue stored)
    {
        if (ReadStoredInvestigationMember(stored) is not { } member)
            return null;

        IReadOnlyList<AauStoredValue> rows = member.Relationships;
        var relationships = new Dictionary<int, InvestigationRelationship>();

        for (var seat = 0; seat < rows.Count; seat++)
        {
            if (rows[seat].List is [var points, { Type: AauValueKind.Boolean } lovers] && AauRelationshipPoints.FromStoredValue(points) is { } saved)
                relationships.Add(seat, new InvestigationRelationship(saved, lovers.Boolean));
        }

        return new InvestigationMember(member.NativeKey, member.Activity, relationships);
    }

    internal void CheckInvestigationsForPeriod()
    {
        string latest = _classStorage.GetValueOrDefault(LatestInvestigation).String;

        if (InvestigationHeaderFor(latest) is { } current && (SnapshotTargetKey(current.Victim) == current.Members[current.Victim].Field("card").String || SnapshotTargetKey(current.Culprit) != current.Members[current.Culprit].Field("card").String))
            CloseInvestigation(latest);

        foreach (ModuleMember member in _members.Values)
        {
            string assigned = member.Storage.GetValueOrDefault(AssignedInvestigation).String;

            if (IsInvestigator(member) && InvestigationHeaderFor(assigned) is { } investigation && _game.ModuleMemberAt(investigation.Culprit) is null)
                member.Store(AssignedInvestigation, new AauValue(ColdInvestigation));
        }
    }

    private void CloseInvestigation(string name)
    {
        _classStorage.Remove(name);
        _classStorage[LatestInvestigation] = new AauValue(ClosedInvestigation);
    }

    private void CloseInvestigationFromCall(Invocation invocation, string[] arguments)
    {
        if (arguments.Length == 0 || arguments[0].Length == 0)
            return;

        if (SupplementalInteger(arguments, 1) is int detective)
            invocation.WriteCard([new AauValue(detective), new AauValue(AssignedInvestigation), new AauValue(ClosedInvestigation)]);

        CloseInvestigation(arguments[0]);
    }

    private InvestigationReport? InvestigationReportArguments(string[] arguments, InvestigationReportKind kind)
    {
        if (SupplementalInteger(arguments, 1) is not int detective || SupplementalInteger(arguments, 2) is not int witness || SnapshotTargetKey(witness) is not { } witnessKey)
            return null;

        return new InvestigationReport(arguments[0], detective, witness, $"{witnessKey}'s {kind.ToString().ToLowerInvariant()} report");
    }

    private static string InvestigationReportKey(InvestigationReport report) => $"{report.Case} : {report.Heading}";

    private static IEnumerable<string> ReadInvestigationReport(ModuleMember owner, string key)
    {
        if (owner.Storage.GetValueOrDefault(key).List is not { } report)
            yield break;

        foreach (AauStoredValue line in report)
        {
            if (line.Type == AauValueKind.String)
                yield return line.String;
        }
    }

    private void GatherInvestigationReport(Invocation invocation, string[] arguments, InvestigationReportKind kind)
    {
        if (InvestigationReportArguments(arguments, kind) is not { } report || !_members.TryGetValue(report.Detective, out ModuleMember? detective) || ReadInvestigation(report.Case) is not { } investigation || !investigation.Members.TryGetValue(report.Witness, out InvestigationMember? witness) || witness.NativeKey != SnapshotTargetKey(report.Witness))
            return;

        AauRelationshipPoints points = AauModuleSession.ReadDirectedRelationshipPoints(_game.Social, new CampusDirectedPair(report.Witness, report.Detective));
        float disposition = (DispositionLoveWeight * points.Love + points.Like) / (float)AauModuleSession.RelationshipCapacity;
        string reportKey = InvestigationReportKey(report);
        var disclosed = new HashSet<string>(ReadInvestigationReport(detective, reportKey), StringComparer.Ordinal);

        IEnumerable<string> observations = kind switch
        {
            InvestigationReportKind.Alibi => CompileInvestigationAlibi(invocation, investigation, report.Witness),
            InvestigationReportKind.Intrigue => CompileInvestigationIntrigue(investigation, report.Witness),
            InvestigationReportKind.Trivia => CompileInvestigationTrivia(investigation, report.Witness),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        foreach (string observation in observations)
        {
            if (invocation.RandomFloat(0, MathF.BitDecrement(1f)) < disposition)
                disclosed.Add(observation);
        }

        invocation.WriteCard([new AauValue(report.Detective), new AauValue(report.Case + " murderer"), new AauValue(investigation.Members[investigation.Culprit].NativeKey)]);
        detective.Store(reportKey, new AauStoredValue(disclosed.Select(static line => new AauStoredValue(new AauValue(line))).ToArray()));
    }

    private void PrintInvestigationReport(string[] arguments, InvestigationReportKind kind)
    {
        if (InvestigationReportArguments(arguments, kind) is not { } report || !_members.TryGetValue(report.Detective, out ModuleMember? detective))
            return;

        IEnumerable<string> observations = ReadInvestigationReport(detective, InvestigationReportKey(report));
        GD.Print(report.Heading);
        GD.Print(string.Join("\n", observations));
    }

    private static IEnumerable<string> CompileInvestigationAlibi(Invocation invocation, Investigation investigation, int witness)
    {
        // DEVIATION: original reports use the companion's English prose and label tables; now format the same evidence with AAReborn's room and action labels. Reason: reuse the game's terminology.
        InvestigationMember subject = investigation.Members[witness];

        if (witness == investigation.Culprit)
        {
            // The companion chooses from every room in this range, including the culprit's real room.
            int statedRoom = invocation.RandomInteger([new AauValue((int)CampusRoom.MainGate), new AauValue((int)CampusRoom.AthleticFieldPrivateRoom)]).Integer;

            yield return $"At the time I was in {CampusRoomNames.Format((CampusRoom)statedRoom)}, doing nothing.";
        }
        else
        {
            string room = subject.Activity.Room == AauModuleSession.UnknownRoom ? "an unknown location" : CampusRoomNames.Format((CampusRoom)subject.Activity.Room);

            yield return $"At the time I was in {room}, {DescribeInvestigationActivity(investigation, witness)}.";
        }

        if (subject.Activity.Room == AauModuleSession.UnknownRoom)
            yield break;

        foreach ((int seat, InvestigationMember member) in investigation.Members)
        {
            if (seat != witness && seat != investigation.Victim && seat != investigation.Culprit && member.Activity.Room == subject.Activity.Room)
                yield return $"{member.NativeKey} was also there, {DescribeInvestigationActivity(investigation, seat)}.";
        }
    }

    private static string DescribeInvestigationActivity(Investigation investigation, int seat)
    {
        InvestigationActivity activity = investigation.Members[seat].Activity;
        string action = activity.Action == CampusAction.None ? "do nothing" : activity.Action.ToString().Capitalize();

        if (activity.Target is not int target || !investigation.Members.TryGetValue(target, out InvestigationMember? peer))
            return $"trying to {action}";

        return peer.Activity.Target == seat ? $"talking to {peer.NativeKey} about {action}" : $"heading to talk to {peer.NativeKey} about {action}";
    }

    private static IEnumerable<string> CompileInvestigationIntrigue(Investigation investigation, int witness)
    {
        InvestigationMember victim = investigation.Members[investigation.Victim];
        AauRelationshipPoints familiarity = victim.Relationships.GetValueOrDefault(witness).Points;

        if (witness == investigation.Victim || familiarity.Love + familiarity.Like < ConfidantThreshold)
            yield break;

        foreach ((int seat, InvestigationMember peer) in investigation.Members)
        {
            if (seat == witness || seat == investigation.Victim)
                continue;

            foreach (string feeling in InvestigationFeelings(victim.Relationships.GetValueOrDefault(seat).Points))
                yield return $"{victim.NativeKey} {feeling} {peer.NativeKey}.";

            foreach (string feeling in InvestigationFeelings(peer.Relationships.GetValueOrDefault(investigation.Victim).Points))
                yield return $"{victim.NativeKey} felt {feeling} by {peer.NativeKey}.";
        }
    }

    private static IEnumerable<string> InvestigationFeelings(AauRelationshipPoints points)
    {
        if (points.Like >= ConfidantThreshold)
            yield return "liked";

        if (points.Dislike >= ConfidantThreshold)
            yield return "disliked";

        if (points.Love >= ConfidantThreshold)
            yield return "loved";

        if (points.Hate >= ConfidantThreshold)
            yield return "hated";
    }

    private IEnumerable<string> CompileInvestigationTrivia(Investigation investigation, int witness)
    {
        foreach ((int seat, InvestigationMember peer) in investigation.Members)
        {
            if (seat == witness)
                continue;

            AauRelationshipPoints feelings = peer.Relationships.GetValueOrDefault(witness).Points;

            if (feelings.Love + feelings.Like >= GossipThreshold)
                foreach ((int partner, InvestigationRelationship relationship) in peer.Relationships)
                {
                    if (relationship.Lovers && investigation.Members.TryGetValue(partner, out InvestigationMember? lover))
                        yield return $"{peer.NativeKey} and {lover.NativeKey} were dating.";
                }

            if (feelings.Dislike + feelings.Hate < GossipThreshold || _game.Social.ActorAt(seat) is null)
                continue;

            if (_members.TryGetValue(seat, out ModuleMember? member) && SnapshotTargetKey(seat) == peer.NativeKey)
                foreach (string flag in InvestigationReputationFlags)
                {
                    if (member.Storage.GetValueOrDefault(flag) is { Type: AauValueKind.Boolean, Boolean: true })
                        yield return $"{peer.NativeKey} has a {flag} reputation.";
                }

            foreach (InvestigationTrait trait in Enum.GetValues<InvestigationTrait>())
            {
                if (_game.Social.HasTrait(seat, (int)trait))
                    yield return $"{peer.NativeKey} seems {trait.ToString().Capitalize()}.";
            }
        }
    }

    private enum InvestigationTrait
    {
        Easygoing = 0,
        Charming = 4,
        Jealous = 11,
        Perverted = 13,
        Impulsive = 16,
        Violent = 18,
        Meddlesome = 20,
        Singleminded = 25,
        Competitive = 27,
        Scheming = 28,
        Wild = 30,
        Evil = 33,
        Exploitable = 35,
        Lucky = 37
    }

    private enum InvestigationReportKind
    {
        Alibi,
        Intrigue,
        Trivia
    }

    private sealed record Investigation(int Victim, int Culprit, Dictionary<int, InvestigationMember> Members);
    private sealed record InvestigationMember(string NativeKey, InvestigationActivity Activity, Dictionary<int, InvestigationRelationship> Relationships);
    private readonly record struct InvestigationActivity(int Room, CampusAction Action, int? Target);
    private sealed record InvestigationHeader(int Victim, int Culprit, IReadOnlyList<AauStoredValue> Members);
    private sealed record StoredInvestigationMember(string NativeKey, InvestigationActivity Activity, IReadOnlyList<AauStoredValue> Relationships);
    private readonly record struct InvestigationRelationship(AauRelationshipPoints Points, bool Lovers);
    private sealed record InvestigationReport(string Case, int Detective, int Witness, string Heading);
}