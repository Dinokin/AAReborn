using AAReborn.AssetLoading;
using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using Godot;
using Invocation = AAReborn.Gameplay.Modules.AauModuleSession.Invocation;
using ModuleMember = AAReborn.Gameplay.Modules.AauModuleSession.ModuleMember;

namespace AAReborn.Gameplay.Modules.Compatibility;

internal sealed partial class AauModuleCompatibility
{
    private const int ConfidantThreshold = 600;
    private const int GossipThreshold = 300;
    private const int DispositionLoveWeight = 2;

    private static readonly string[] InvestigationReputationFlags =
    [
        "Murderous",
        "Cheating",
        "Sex Crazed",
        "Brute",
        "Blackmailer",
        "Delinquent",
        "Dominant",
        "Forceful",
        "Homewrecker",
        "Hot Body",
        "Insecure",
        "Kidnapper",
        "Killer",
        "Martial Artist",
        "Moody",
        "Paranoid",
        "Pheromones",
        "Profane",
        "Resentful",
        "Sadist",
        "Saint",
        "Seducer",
        "Sex Addict",
        "Shaming",
        "Stalker",
        "Thief",
        "White Knight"
    ];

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
        if (InvestigationReportArguments(arguments, kind) is not { } report || !_members.TryGetValue(report.Detective, out ModuleMember? detective) || ReadInvestigation(report.Case, report.Witness) is not { } investigation || !investigation.Members.TryGetValue(report.Witness, out InvestigationMember? witness))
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

        invocation.WriteCard([
            new AauValue(report.Detective),
            new AauValue(report.Case + " murderer"),
            new AauValue(investigation.Members[investigation.Culprit].NativeKey)
        ]);

        detective.Store(reportKey, new AauStoredValue(disclosed.Select(static line => new AauStoredValue(new AauValue(line))).ToArray()));
    }

    private void PrintInvestigationReport(string[] arguments, InvestigationReportKind kind)
    {
        if (InvestigationReportArguments(arguments, kind) is not { } report || !_members.TryGetValue(report.Detective, out ModuleMember? detective))
            return;

        IEnumerable<string> observations = ReadInvestigationReport(detective, InvestigationReportKey(report));
        Assets.Log?.Write(string.Join(" ", observations), report.Heading);
    }

    private static IEnumerable<string> CompileInvestigationAlibi(Invocation invocation, Investigation investigation, int witness)
    {
        // DEVIATION: original reports use the companion's English prose and label tables; now format the same evidence with AAReborn's room and action labels. Reason: reuse the game's terminology.
        InvestigationMember subject = investigation.Members[witness];

        if (witness == investigation.Culprit)
        {
            // The companion chooses from every room in this range, including the culprit's real room.
            int statedRoom = invocation.RandomInteger([
                new AauValue((int)CampusRoom.MainGate),
                new AauValue((int)CampusRoom.AthleticFieldPrivateRoom)
            ]).Integer;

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

        string action = activity.Action switch
        {
            CampusAction.None => "do nothing",
            // Investigation reports used numeric labels for these actions before the planner named them.
            CampusAction.Stalk or CampusAction.StalkFromAfar => ((int)activity.Action).ToString(),
            _ => activity.Action.ToString().Capitalize()
        };

        if (activity.Target is not int target || !investigation.Members.TryGetValue(target, out InvestigationMember? peer))
            return $"trying to {action}";

        return peer.Activity.Target == seat ? $"talking to {peer.NativeKey} about {action}" : $"heading to talk to {peer.NativeKey} about {action}";
    }

    private static IEnumerable<string> CompileInvestigationIntrigue(Investigation investigation, int witness)
    {
        InvestigationMember victim = investigation.Members[investigation.Victim];
        AauRelationshipPoints familiarity = RelationshipAt(victim, witness).Points;

        if (witness == investigation.Victim || familiarity.Love + familiarity.Like < ConfidantThreshold)
            yield break;

        foreach ((int seat, InvestigationMember peer) in investigation.Members)
        {
            if (seat == witness || seat == investigation.Victim)
                continue;

            foreach (string feeling in InvestigationFeelings(RelationshipAt(victim, seat).Points))
                yield return $"{victim.NativeKey} {feeling} {peer.NativeKey}.";

            foreach (string feeling in InvestigationFeelings(RelationshipAt(peer, investigation.Victim).Points))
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

            AauRelationshipPoints feelings = RelationshipAt(peer, witness).Points;

            if (feelings.Love + feelings.Like >= GossipThreshold)
                for (var partner = 0; partner < peer.Relationships.Count; partner++)
                {
                    if (RelationshipAt(peer, partner).Lovers && investigation.Members.TryGetValue(partner, out InvestigationMember? lover))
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

    private sealed record InvestigationReport(string Case, int Detective, int Witness, string Heading);
}