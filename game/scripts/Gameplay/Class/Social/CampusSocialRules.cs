using AAReborn.AssetLoading;
using AAReborn.Formats.Original;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Modules;
using AAReborn.Settings;
using Actor = AAReborn.Gameplay.Class.Social.CampusSocialState.Actor;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialRules
{
    private const int MoodAxisCount = 9;
    private const int ReassuranceRows = 40;
    private const int SuggestionRows = 41;
    private const int AboutResponseRows = 37;
    private const int TalkResponseRows = 44;
    private const int OrdinaryResponseColumns = 5;
    private const int InvitationRows = 87;
    private const int InvitationColumns = 13;
    private const int DeafResponseRows = 66;
    private const int RelationshipRows = 186;
    private const int AboutRelationshipRows = 139;
    private const int ManualPlayerAboutRelationshipOffset = 7;
    private const int RelationshipColumns = 8;
    private const int OrdinaryMoodRows = 191;
    private const int OrdinaryMoodColumns = 18;
    private const int AboutMoodRows = 134;
    private const int ManualPlayerAboutMoodOffset = 8;
    private const int SexPartnerQuestionRelationshipAcceptedRow = 93;
    private const int SexPartnerQuestionRelationshipRefusedRow = 102;
    private const int SexPartnerQuestionMoodAcceptedRow = 88;
    private const int SexPartnerQuestionMoodRefusedRow = 97;
    private const int SexPartnerQuestionNonloverGroup = 3;
    private const int SexPartnerQuestionNeutralGroup = 6;
    private const int SpecialMoodRows = 27;
    private const int TrainingMoodRows = 62;
    private const int TraitRows = 40;
    private const int TraitColumns = 2;
    private const int PardonEffectRow = 184;
    private const int RepeatedEffectRow = 185;
    private const float RelationshipShareDenominator = 21f;
    private const float RelationshipTransfer = 0.8f;
    private const int BacklogTokenMinimum = 21;
    private const int AutomaticBacklogScale = 10;
    private const int ManualBacklogScale = 2;
    private const int RelationshipMoodThreshold = 30;
    private const int LoveThresholdMoodRow = 13;
    private const int LikeThresholdMoodRow = 14;
    private const int HateThresholdMoodRow = 15;

    private static readonly int[] MoodTraits =
    [
        9,
        10,
        11,
        18,
        12,
        17,
        13,
        14,
        15
    ];

    private static readonly int[] MoodTraitRows =
    [
        10,
        11,
        12,
        19,
        13,
        18,
        14,
        15,
        16
    ];

    private readonly float[][] _about;
    private readonly float[][] _aboutInitiatorMood;
    private readonly float[][] _aboutInitiatorRelationship;
    private readonly float[][] _aboutRecipientMood;
    private readonly float[][] _aboutRecipientRelationship;
    private readonly float[][] _deaf;
    private readonly float[][] _invitations;
    private readonly float[][] _mood;

    private readonly float[][] _reassurance;
    private readonly Action<Actor, Actor> _refreshRelationshipOpinions;
    private readonly float[][] _relationship;
    private readonly float[][] _specialMood;
    private readonly float[][] _suggestions;
    private readonly float[][] _talk;
    private readonly float[][] _trainingMood;
    private readonly float[][] _traits;

    private CampusSocialRules(Func<string, string, byte[]?> read, Action<Actor, Actor> refreshRelationshipOpinions)
    {
        _refreshRelationshipOpinions = refreshRelationshipOpinions;
        _reassurance = OriginalSocialTables.Read(read, new OriginalCoefficientTableLayout("jg2_01_00_00.lst", ReassuranceRows, OrdinaryResponseColumns, true));
        _suggestions = OriginalSocialTables.Read(read, new OriginalCoefficientTableLayout("jg2_01_00_01.lst", SuggestionRows, OrdinaryResponseColumns, true));
        _about = OriginalSocialTables.Read(read, new OriginalCoefficientTableLayout("jg2_01_00_02.lst", AboutResponseRows, OrdinaryResponseColumns, true));
        _talk = OriginalSocialTables.Read(read, new OriginalCoefficientTableLayout("jg2_01_00_03.lst", TalkResponseRows, OrdinaryResponseColumns, true));
        _invitations = OriginalSocialTables.Read(read, new OriginalCoefficientTableLayout("jg2_01_00_04.lst", InvitationRows, InvitationColumns, true));
        _deaf = OriginalSocialTables.Read(read, new OriginalCoefficientTableLayout("jg2_01_00_13.lst", DeafResponseRows, 1, true));
        _relationship = OriginalSocialTables.Read(read, new OriginalCoefficientTableLayout("jg2_01_02_00.lst", RelationshipRows, RelationshipColumns));
        _aboutInitiatorRelationship = OriginalSocialTables.Read(read, new OriginalCoefficientTableLayout("jg2_01_02_02.lst", AboutRelationshipRows, RelationshipColumns));
        _aboutRecipientRelationship = OriginalSocialTables.Read(read, new OriginalCoefficientTableLayout("jg2_01_02_01.lst", AboutRelationshipRows, RelationshipColumns));
        _mood = OriginalSocialTables.Read(read, new OriginalCoefficientTableLayout("jg2_01_01_00.lst", OrdinaryMoodRows, OrdinaryMoodColumns));
        _aboutInitiatorMood = OriginalSocialTables.Read(read, new OriginalCoefficientTableLayout("jg2_01_01_02.lst", AboutMoodRows, MoodAxisCount));
        _aboutRecipientMood = OriginalSocialTables.Read(read, new OriginalCoefficientTableLayout("jg2_01_01_01.lst", AboutMoodRows, MoodAxisCount));
        _specialMood = OriginalSocialTables.Read(read, new OriginalCoefficientTableLayout("jg2_01_01_06.lst", SpecialMoodRows, MoodAxisCount));
        _trainingMood = OriginalSocialTables.Read(read, new OriginalCoefficientTableLayout("jg2_01_01_03.lst", TrainingMoodRows, MoodAxisCount));
        _traits = OriginalSocialTables.Read(read, new OriginalCoefficientTableLayout("jg2_00_00_04.lst", TraitRows, TraitColumns));
    }

    internal AauModuleSession? Modules { get; set; }

    internal static CampusSocialRules? Load(Func<string, string, byte[]?> read, Action<Actor, Actor> refreshRelationshipOpinions)
    {
        try
        {
            return new CampusSocialRules(read, refreshRelationshipOpinions);
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            var loadWarning = $"Could not load the original campus social tables. {error.Message}";
            Assets.Log?.Warn(loadWarning);

            return null;
        }
    }

    internal static int EffectRow(int action, int response, bool repeatedRefusal, CampusSocialRelation relation, bool hadLunch = false, bool campusTime = false)
    {
        if (response == (int)CampusResponse.Pardon)
            return PardonEffectRow;

        if (repeatedRefusal)
            return RepeatedEffectRow;

        bool neutral = relation.Levels[0] == 2 && relation.Levels[1] == 2;

        return action switch
        {
            (int)CampusAction.Encourage or (int)CampusAction.Calm => response == (int)CampusResponse.Accepted ? 0 : 1,
            (int)CampusAction.Praise => response == (int)CampusResponse.Accepted ? 2 : 3,
            (int)CampusAction.Grumble => response == (int)CampusResponse.Accepted ? 4 : 5,
            (int)CampusAction.Apologize => response == (int)CampusResponse.Accepted ? 6 : 7,
            >= (int)CampusAction.EncourageStudy and <= (int)CampusAction.Reprimand => response == (int)CampusResponse.Accepted ? 8 : neutral ? 9 : 10,
            >= (int)CampusAction.ChatDailyLife and <= (int)CampusAction.ChatLewdTopics => response == (int)CampusResponse.Accepted ? -1 : neutral ? 11 : 12,
            (int)CampusAction.StudyTogether or (int)CampusAction.DoSports or (int)CampusAction.DoClubActivity or (int)CampusAction.Massage or (int)CampusAction.TakeRest => response == (int)CampusResponse.Accepted ? -1 : neutral ? 13 : 14,
            (int)CampusAction.GoToClass or (int)CampusAction.GoHome => response == (int)CampusResponse.Accepted ? relation.Levels[0] == 0 ? 19 : 18 : neutral ? 20 : 21,
            (int)CampusAction.HaveLunch => response == (int)CampusResponse.Accepted ? -1 : neutral ? 15 : hadLunch ? 17 : 16,
            >= (int)CampusAction.HaveFun and <= (int)CampusAction.GoToKaraoke => response == (int)CampusResponse.Accepted ? -1 : neutral ? 22 : campusTime ? 24 : 23,
            (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter => response == (int)CampusResponse.Accepted ? -1 : neutral ? 25 : relation.Levels[0] == 0 ? 26 : 27,
            _ => -1
        };
    }

    internal void ApplyAboutRelationship(int action, int response, bool initiatorOwns, bool aboutIsInitiator, Actor relationshipOwner, Actor relationshipTarget, Actor subject, CampusSocialRelation relation, CampusSocialRelation? toSubject, Func<int> draw)
    {
        if (response == (int)CampusResponse.Pardon)
            return;

        int relationshipEffectRow;

        if (action == (int)CampusAction.AskAboutSexWithSomeone)
        {
            if (toSubject is null)
                return;

            int questionRelationOffset = SexPartnerQuestionAboutOffset(initiatorOwns, relationshipOwner, relationshipTarget, relation, toSubject);
            relationshipEffectRow = (response == (int)CampusResponse.Refused ? SexPartnerQuestionRelationshipRefusedRow : SexPartnerQuestionRelationshipAcceptedRow) + questionRelationOffset;
        }
        else if (action != (int)CampusAction.AskAboutLove)
        {
            relationshipEffectRow = (action - (int)CampusAction.SpreadGoodRumor) * 18 + (response == (int)CampusResponse.Refused ? 9 : 0) + 3 * AboutRelationshipCategory(relation) + AboutRelationshipCategory(toSubject);
        }
        else if (response == (int)CampusResponse.Refused)
        {
            relationshipEffectRow = aboutIsInitiator ? IsNeutral(relation) ? 84 : 85 : IsNeutral(relation) ? 77 : 78;
        }
        else if (aboutIsInitiator)
        {
            relationshipEffectRow = relation.Levels[0] == 0 ? toSubject is null ? 82 : 79 : 83;
        }
        else
        {
            relationshipEffectRow = relation.Levels[0] == 0 ? RelationshipAboutBand(toSubject) : 76;
        }

        bool manualPlayerSelfQuestion = action == (int)CampusAction.AskAboutLove && aboutIsInitiator && (initiatorOwns ? relationshipTarget.IsPlayer : relationshipOwner.IsPlayer) && !GameSession.EffectiveAutoPlayer;

        if (manualPlayerSelfQuestion)
            relationshipEffectRow += ManualPlayerAboutRelationshipOffset;

        // 544A40 switches both the table and its directed owner by activity byte 19.
        float[] relationshipEffects = (initiatorOwns ? _aboutInitiatorRelationship : _aboutRecipientRelationship)[relationshipEffectRow];
        ApplyBlock(0, relationshipTarget, relation, true);

        if (!aboutIsInitiator && toSubject is not null)
            ApplyBlock(4, subject, toSubject, false);

        void ApplyBlock(int blockColumn, Actor contact, CampusSocialRelation targetRelation, bool backlog)
        {
            int[] points =
            [
                (int)relationshipEffects[blockColumn],
                (int)relationshipEffects[blockColumn + 1],
                (int)relationshipEffects[blockColumn + 2],
                (int)relationshipEffects[blockColumn + 3]
            ];

            if (points.Sum() != 0)
                ApplyRelationshipValues(points, relationshipOwner, contact, targetRelation, draw, backlog, false, false);
        }
    }

    internal void ApplyAboutMood(int action, int response, bool initiatorOwns, bool aboutIsInitiator, Actor moodOwner, Actor sourceActor, CampusSocialRelation relation, CampusSocialRelation? toSubject, Func<int> draw)
    {
        if (response == (int)CampusResponse.Pardon)
            return;

        int moodEffectRow;

        if (action == (int)CampusAction.AskAboutSexWithSomeone)
        {
            if (toSubject is null)
                return;

            int questionRelationOffset = SexPartnerQuestionAboutOffset(initiatorOwns, moodOwner, sourceActor, relation, toSubject);
            moodEffectRow = (response == (int)CampusResponse.Refused ? SexPartnerQuestionMoodRefusedRow : SexPartnerQuestionMoodAcceptedRow) + questionRelationOffset;
        }
        else if (action != (int)CampusAction.AskAboutLove)
        {
            moodEffectRow = (action - (int)CampusAction.SpreadGoodRumor) * 18 + (response == (int)CampusResponse.Refused ? 9 : 0) + 3 * AboutRelationshipCategory(relation) + AboutRelationshipCategory(toSubject);
        }
        else if (response == (int)CampusResponse.Refused)
        {
            moodEffectRow = IsNeutral(relation) ? 78 : 79;
        }
        else if (relation.Levels[0] != 0)
        {
            moodEffectRow = 77;
        }
        else if (aboutIsInitiator)
        {
            moodEffectRow = moodOwner.HasLover(sourceActor.Seat) ? 73 : 72;
        }
        else
        {
            moodEffectRow = toSubject?.Levels[0] == 0 ? 73 : !IsNeutral(toSubject) ? 74 : toSubject?.Levels[3] == 2 ? 76 : 75;
        }

        bool manualPlayerSelfQuestion = action == (int)CampusAction.AskAboutLove && aboutIsInitiator && (initiatorOwns ? sourceActor.IsPlayer : moodOwner.IsPlayer) && !GameSession.EffectiveAutoPlayer;

        if (manualPlayerSelfQuestion)
            moodEffectRow += ManualPlayerAboutMoodOffset;

        float[][] table = _aboutRecipientMood;

        if (initiatorOwns)
            table = _aboutInitiatorMood;

        ApplyMood(table[moodEffectRow], 0, moodOwner, draw, sourceActor);
    }

    private static int SexPartnerQuestionAboutOffset(bool initiatorOwns, Actor relationshipOwner, Actor relationshipTarget, CampusSocialRelation relation, CampusSocialRelation toSubject)
    {
        bool recipientLover = initiatorOwns ? relationshipTarget.HasLover(relationshipOwner.Seat) : relationshipOwner.HasLover(relationshipTarget.Seat);
        int group = recipientLover ? 0 : relation.Levels[0] == 2 ? SexPartnerQuestionNeutralGroup : SexPartnerQuestionNonloverGroup;

        return group + toSubject.Levels[0];
    }

    private static int AboutRelationshipCategory(CampusSocialRelation? relation) => relation?.Levels[0] == 0 ? 0 : IsNeutral(relation) ? 2 : 1;

    private static int RelationshipAboutBand(CampusSocialRelation? relation) => relation is null ? 75 : relation.Levels[0] == 0 ? 72 : !IsNeutral(relation) ? 73 : relation.Levels[3] != 2 ? 74 : 75;

    private static bool IsNeutral(CampusSocialRelation? relation) => relation is null || (relation.Levels[0] == 2 && relation.Levels[1] == 2);

    internal bool ApplyRelationship(int relationshipEffectRow, int block, Actor relationshipOwner, Actor relationshipTarget, CampusSocialRelation relation, Func<int> draw)
    {
        float[] relationshipEffects = _relationship[relationshipEffectRow];

        ReadOnlySpan<int> points =
        [
            (int)relationshipEffects[block],
            (int)relationshipEffects[block + 1],
            (int)relationshipEffects[block + 2],
            (int)relationshipEffects[block + 3]
        ];

        return ApplyRelationshipValues(points, relationshipOwner, relationshipTarget, relation, draw);
    }

    internal bool ApplyRelationshipValues(ReadOnlySpan<int> points, Actor relationshipOwner, Actor relationshipTarget, CampusSocialRelation relation, Func<int> draw, bool backlog = true, bool thresholdMood = true, bool requireTransformedSum = true)
    {
        int love = points[0];
        int like = points[1];
        int dislike = points[2];
        int hate = points[3];
        bool sameGender = relationshipOwner.Gender == relationshipTarget.Gender;

        if (relationshipOwner.HasTrait(0) && relation.Dominates(0))
            love = Multiply(love, _traits[1][0]);

        if (relationshipOwner.HasTrait(1) && relation.Dominates(1))
            like = Multiply(like, _traits[2][0]);

        int badWith = relationshipTarget.Gender == 0 ? 2 : 3;

        if (relationshipOwner.HasTrait(badWith))
        {
            int loveBeforeGenderTrait = love;
            float loveGenderTraitScale = _traits[badWith + 1][1];
            love = Multiply(loveBeforeGenderTrait, loveGenderTraitScale);
            int likeBeforeGenderTrait = like;
            float likeGenderTraitScale = _traits[badWith + 1][1];
            like = Multiply(likeBeforeGenderTrait, likeGenderTraitScale);
            int dislikeBeforeGenderTrait = dislike;
            float dislikeGenderTraitScale = _traits[badWith + 1][0];
            dislike = Multiply(dislikeBeforeGenderTrait, dislikeGenderTraitScale);
            int hateBeforeGenderTrait = hate;
            float hateGenderTraitScale = _traits[badWith + 1][0];
            hate = Multiply(hateBeforeGenderTrait, hateGenderTraitScale);
        }

        if (relationshipTarget.HasTrait(4))
        {
            if (sameGender)
            {
                dislike = Multiply(dislike, _traits[5][1]);
                hate = Multiply(hate, _traits[5][1]);
            }
            else
            {
                love = Multiply(love, _traits[5][0]);
                like = Multiply(like, _traits[5][0]);
            }
        }

        if (relationshipOwner.HasTrait(5))
        {
            float unclampedLoveShare = relation.Counts[0] * (1f / RelationshipShareDenominator);
            float loveShare = Math.Clamp(unclampedLoveShare, 0, 1);
            float unclampedHateShare = relation.Counts[3] * (1f / RelationshipShareDenominator);
            float hateShare = Math.Clamp(unclampedHateShare, 0, 1);
            float loveTransfer = hateShare * RelationshipTransfer;
            float hateTransfer = loveShare * -RelationshipTransfer + RelationshipTransfer;
            int oldLove = love;
            love += Multiply(hate, loveTransfer);
            hate += Multiply(oldLove, hateTransfer);
        }

        if (sameGender && relationshipTarget.HasTrait(6))
        {
            love = Multiply(love, _traits[7][0]);
            like = Multiply(like, _traits[7][0]);
        }

        if (relationshipOwner.HasTrait(7))
        {
            love = Multiply(love, _traits[8][0]);
            like = Multiply(like, _traits[8][0]);
            dislike = Multiply(dislike, _traits[8][0]);
            hate = Multiply(hate, _traits[8][0]);
        }

        if (relationshipOwner.HasTrait(17))
        {
            dislike = Multiply(dislike, _traits[18][1]);
            hate = Multiply(hate, _traits[18][1]);
        }

        // 546020 checks the literal card byte 0x6F1, independently of community trait names.
        if (relationshipTarget.HasTrait(38))
        {
            love = Multiply(love, _traits[39][0]);
            like = Multiply(like, _traits[39][0]);
        }

        string ratePrefix = relationshipOwner.IsPlayer ? "pc_to_npc" : relationshipTarget.IsPlayer ? "npc_to_pc" : "npc_to_npc";
        string positiveRelationshipRateKey = ratePrefix + "_love";
        int? positiveRate = AdditionalRate(positiveRelationshipRateKey);
        string negativeRelationshipRateKey = ratePrefix + "_hate";
        int? negativeRate = AdditionalRate(negativeRelationshipRateKey);
        love *= positiveRate ?? 1;
        like *= positiveRate ?? 1;
        dislike *= negativeRate ?? 1;
        hate *= negativeRate ?? 1;

        (love, like) = (relationshipOwner.Orientation, sameGender) switch
        {
            (0, true) or (4, false) => (0, like),
            (0, false) or (4, true) => (love, 0),
            (1, true) or (3, false) => (love >> 1, like),
            (1, false) or (3, true) => (love, like >> 1),
            _ => (love, like)
        };

        if (backlog && relation.TokenCount < BacklogTokenMinimum)
        {
            int scale = (!relationshipOwner.IsPlayer && !relationshipTarget.IsPlayer) || GameSession.EffectiveAutoPlayer ? AutomaticBacklogScale : ManualBacklogScale;

            if (!positiveRate.HasValue)
            {
                love *= scale;
                like *= scale;
            }

            if (!negativeRate.HasValue)
            {
                dislike *= scale / 2;
                hate *= scale / 2;
            }
        }

        if (requireTransformedSum && love + like + dislike + hate == 0)
            return false;

        if (thresholdMood)
        {
            if (love >= RelationshipMoodThreshold)
                ApplySpecialMood(LoveThresholdMoodRow, relationshipOwner, draw, relationshipTarget);

            if (like >= RelationshipMoodThreshold)
                ApplySpecialMood(LikeThresholdMoodRow, relationshipOwner, draw, relationshipTarget);

            if (hate >= RelationshipMoodThreshold)
                ApplySpecialMood(HateThresholdMoodRow, relationshipOwner, draw, relationshipTarget);
        }

        Span<int> transformedPoints =
        [
            love,
            like,
            dislike,
            hate
        ];

        Modules?.RewriteRelationship(relationshipOwner.Seat, relationshipTarget.Seat, transformedPoints, draw);
        relation.Apply(transformedPoints, draw, () => relationshipOwner.Status.RecordEvent(70, 0, relationshipTarget.Seat));
        _refreshRelationshipOpinions(relationshipOwner, relationshipTarget);

        return true;
    }

    internal bool ApplyMood(int moodEffectRow, int block, Actor moodOwner, Func<int> draw, Actor? sourceActor = null)
    {
        float[] moodEffects = _mood[moodEffectRow];

        return ApplyMood(moodEffects, block, moodOwner, draw, sourceActor);
    }

    internal void ApplySpecialMood(int specialMoodRow, Actor moodOwner, Func<int> draw, Actor? sourceActor = null)
    {
        float[] moodEffects = _specialMood[specialMoodRow];
        ApplyMood(moodEffects, 0, moodOwner, draw, sourceActor);
    }

    internal bool ApplyMood(float[] moodEffects, int block, Actor moodOwner, Func<int> draw, Actor? sourceActor = null)
    {
        Span<int> points = stackalloc int[MoodAxisCount];
        var total = 0;

        for (var axis = 0; axis < points.Length; axis++)
        {
            var moodPoints = (int)moodEffects[axis + block];

            // 53F800 uses the absolute column, so only the first block gets the per-axis trait multipliers.
            if (moodOwner.HasTrait(16))
            {
                moodPoints = Multiply(moodPoints, _traits[17][0]);
            }
            else if (block == 0)
            {
                int moodTraitIndex = MoodTraits[axis];

                if (moodOwner.HasTrait(moodTraitIndex))
                {
                    float scale = _traits[MoodTraitRows[axis]][0];
                    moodPoints = Multiply(moodPoints, scale);
                }

                if (axis == 6 && moodOwner.HasTrait(19))
                    moodPoints = Multiply(moodPoints, _traits[20][0]);
            }

            points[axis] = moodPoints;
            total += moodPoints;
        }

        if (total == 0)
            return false;

        moodOwner.Mood.Apply(points, draw);

        if (sourceActor is not null)
            moodOwner.RecordMoodSources(sourceActor, points);

        return true;
    }

    private static int Multiply(int points, float scale) => (int)(points * scale);

    internal static bool AdditionalFlag(string settingKey) => GameSettings.Instance?.GetValue("additional", settingKey).AsBool() ?? false;

    private static int? AdditionalRate(string settingKey)
    {
        string enabledKey = settingKey + "_enabled";

        return AdditionalFlag(enabledKey) ? GameSettings.Instance.GetValue("additional", settingKey).AsInt32() : null;
    }
}