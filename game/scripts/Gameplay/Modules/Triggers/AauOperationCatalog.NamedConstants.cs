using AAReborn.Formats.AA2U;

namespace AAReborn.Gameplay.Modules.Triggers;

internal static partial class AauOperationCatalog
{
    private static readonly int[] NamedIntegers = IndexNamedIntegers([
        new NamedInteger(1, 0), // Love Points
        new NamedInteger(2, 1), // Like Points
        new NamedInteger(3, 2), // Dislike Points
        new NamedInteger(4, 3), // Hate Points
        new NamedInteger(5, 0), // ENCOURAGE
        new NamedInteger(6, 1), // CALM
        new NamedInteger(7, 2), // PRAISE
        new NamedInteger(8, 3), // GRUMBLE
        new NamedInteger(9, 4), // APOLOGIZE
        new NamedInteger(10, 5), // ENCOURAGE_STUDY
        new NamedInteger(11, 6), // ENCOURAGE_EXERCISE
        new NamedInteger(12, 7), // ENCOURAGE_CLUB
        new NamedInteger(13, 8), // ENCOURAGE_GET_ALONG
        new NamedInteger(14, 9), // REPRIMAND_LEWD
        new NamedInteger(15, 10), // GOOD_RUMOR
        new NamedInteger(16, 11), // GET_ALONG_WITH
        new NamedInteger(17, 12), // I_WANNA_GET_ALONG_WITH
        new NamedInteger(18, 13), // BAD_RUMOR
        new NamedInteger(19, 14), // DO_YOU_LIKE
        new NamedInteger(20, 15), // TALK_LIFE
        new NamedInteger(21, 16), // TALK_HOBBIES
        new NamedInteger(22, 17), // TALK_FOOD
        new NamedInteger(23, 18), // TALK_LOVE
        new NamedInteger(24, 19), // TALK_LEWD
        new NamedInteger(25, 20), // STUDY_TOGETHER
        new NamedInteger(26, 21), // EXERCISE_TOGETHER
        new NamedInteger(27, 22), // CLUB_TOGETHER
        new NamedInteger(28, 23), // MASSAGE
        new NamedInteger(29, 24), // GOTO_CLASS
        new NamedInteger(30, 25), // LUNCH_TOGETHER
        new NamedInteger(31, 26), // TEA_TOGETHER
        new NamedInteger(32, 27), // GO_HOME_TOGETHER
        new NamedInteger(33, 28), // GO_PLAY_TOGETHER
        new NamedInteger(34, 29), // GO_EAT_TOGETHER
        new NamedInteger(35, 30), // GO_KARAOKE_TOGETHER
        new NamedInteger(36, 31), // STUDY_HOME
        new NamedInteger(37, 32), // STUDY_HOME_H
        new NamedInteger(38, 33), // INSULT
        new NamedInteger(39, 34), // FIGHT
        new NamedInteger(40, 35), // FORCE_IGNORE
        new NamedInteger(41, 36), // FORCE_SHOW_THAT
        new NamedInteger(42, 37), // FORCE_PUT_THIS_ON
        new NamedInteger(43, 38), // FORCE_H
        new NamedInteger(44, 39), // MAKE_JOIN_CLUB
        new NamedInteger(45, 40), // ASK_DATE
        new NamedInteger(46, 41), // CONFESS
        new NamedInteger(47, 42), // ASK_COUPLE
        new NamedInteger(48, 43), // ASK_BREAKUP
        new NamedInteger(49, 44), // HEADPAT
        new NamedInteger(50, 45), // HUG
        new NamedInteger(51, 46), // KISS
        new NamedInteger(52, 47), // TOUCH
        new NamedInteger(53, 48), // NORMAL_H
        new NamedInteger(54, 49), // FOLLOW_ME
        new NamedInteger(55, 50), // GO_AWAY
        new NamedInteger(56, 51), // COME_TO
        new NamedInteger(57, 52), // NEVERMIND
        new NamedInteger(58, 53), // MINNA_STUDY
        new NamedInteger(59, 54), // MINNA_SPORTS
        new NamedInteger(60, 55), // MINNA_CLUB
        new NamedInteger(61, 56), // MINNA_LUNCH
        new NamedInteger(62, 57), // MINNA_REST
        new NamedInteger(63, 59), // MINNA_EAT
        new NamedInteger(64, 60), // MINNA_KARAOKE
        new NamedInteger(65, 61), // MINNA_BE_FRIENDLY
        new NamedInteger(66, 62), // MINNA_COME
        new NamedInteger(67, 63), // INTERRUPT_COMPETE
        new NamedInteger(68, 64), // INTERRUPT_WHAT_ARE_YOU_DOING
        new NamedInteger(69, 65), // INTERRUPT_STOP_QUARREL
        new NamedInteger(70, 66), // H_END
        new NamedInteger(71, 67), // H_NOTE
        new NamedInteger(72, 68), // TRY_3P
        new NamedInteger(73, 69), // REQUEST_MASSAGE
        new NamedInteger(74, 70), // REQUEST_KISS
        new NamedInteger(75, 71), // REQUEST_HUG
        new NamedInteger(76, 72), // SKIP_CLASS
        new NamedInteger(77, 73), // SKIP_CLASS_H
        new NamedInteger(78, 74), // SKIP_CLASS_SURPRISE_H
        new NamedInteger(79, 77), // DID_YOU_HAVE_H
        new NamedInteger(80, 76), // SHOW_UNDERWEAR
        new NamedInteger(81, 75), // DID_YOU_HAVE_H_WITH
        new NamedInteger(82, 78), // EXCHANGE_ITEMS
        new NamedInteger(83, 79), // LEWD_PROMISE
        new NamedInteger(84, 80), // LEWD_REWARD
        new NamedInteger(85, 81), // TOGETHER_FOREVER
        new NamedInteger(86, 82), // MURDER
        new NamedInteger(87, 83), // SLAP
        new NamedInteger(88, 84), // GOOD_MORNING_KISS
        new NamedInteger(89, 85), // GOOD_BYE_KISS
        new NamedInteger(90, 86), // NO_PROMPT_KISS
        new NamedInteger(91, 87), // FORCE_BREAKUP
        new NamedInteger(92, 88), // REVEAL_PREGNANCY
        new NamedInteger(93, 89), // I_WILL_CHEAT
        new NamedInteger(94, 90), // EXPLOITABLE_LINE
        new NamedInteger(95, 91), // STOP_FOLLOWING
        new NamedInteger(96, 92), // MURDER_NOTICE
        new NamedInteger(97, 93), // SOMEONE_LIKES_YOU
        new NamedInteger(98, 94), // SOMEONE_GOT_CONFESSED_TO
        new NamedInteger(99, 95), // DID_YOU_DATE_SOMEONE
        new NamedInteger(100, 96), // I_SAW_SOMEONE_HAVE_H
        new NamedInteger(101, 114), // GUST_OF_WIND
        new NamedInteger(102, 97), // DO_NOT_GET_INVOLVED
        new NamedInteger(103, 98), // SHAMELESS
        new NamedInteger(104, 99), // NO_PROMPT_H
        new NamedInteger(105, 101), // AFTER_DATE_H
        new NamedInteger(106, 102), // FOLLOW_ME_H
        new NamedInteger(107, 103), // DATE_GREETING
        new NamedInteger(108, 105), // CHANGE_CLOTHES
        new NamedInteger(109, 106), // STALK
        new NamedInteger(110, 107), // STALK_FROM_AFAR
        new NamedInteger(111, 108), // DO_STUDY
        new NamedInteger(112, 109), // DO_EXERCISE
        new NamedInteger(113, 110), // DO_CLUB
        new NamedInteger(114, 112), // BREAK_CHAT
        new NamedInteger(115, 113), // BREAK_H
        new NamedInteger(116, 115), // TEST_3P
        new NamedInteger(117, 117), // MINNA_H
        new NamedInteger(118, 0), // EASYGOING
        new NamedInteger(119, 1), // AFFABLE
        new NamedInteger(120, 2), // BAD_WITH_GUYS
        new NamedInteger(121, 3), // BAD_WITH_GIRLS
        new NamedInteger(122, 4), // CHARMING
        new NamedInteger(123, 5), // TSUNDERE
        new NamedInteger(124, 6), // CHIVALROUS
        new NamedInteger(125, 7), // TRENDY
        new NamedInteger(126, 8), // OBEDIENT
        new NamedInteger(127, 9), // POSITIVE
        new NamedInteger(128, 10), // SHY
        new NamedInteger(129, 11), // JEALOUS
        new NamedInteger(130, 12), // MELANCHOLY
        new NamedInteger(131, 13), // PERVERTED
        new NamedInteger(132, 14), // SERIOUS
        new NamedInteger(133, 15), // CALM
        new NamedInteger(134, 16), // IMPULSIVE
        new NamedInteger(135, 17), // ABSENTMINDED
        new NamedInteger(136, 18), // VIOLENT
        new NamedInteger(137, 19), // PASSIVE
        new NamedInteger(138, 20), // MEDDLESOME
        new NamedInteger(139, 21), // CLASS_PREZ
        new NamedInteger(140, 22), // CHATTY
        new NamedInteger(141, 23), // ALWAYS_HUNGRY
        new NamedInteger(142, 24), // ROMANTIC
        new NamedInteger(143, 25), // SINGLEMINDED
        new NamedInteger(144, 26), // INDECISIVE
        new NamedInteger(145, 27), // COMPETITIVE
        new NamedInteger(146, 28), // SCHEMING
        new NamedInteger(147, 29), // DILIGENT
        new NamedInteger(148, 30), // WILD
        new NamedInteger(149, 31), // MASOCHIST
        new NamedInteger(150, 32), // SWEATY
        new NamedInteger(151, 33), // EVIL
        new NamedInteger(152, 34), // DEAF
        new NamedInteger(153, 35), // EXPLOITABLE
        new NamedInteger(154, 36), // ASEXUAL
        new NamedInteger(155, 37), // LUCKY
        new NamedInteger(156, 38), // RAINBOW
        new NamedInteger(157, 0), // MORNING_ROOM
        new NamedInteger(158, 1), // MORNING_SCHOOL
        new NamedInteger(159, 3), // FIRST_LESSON
        new NamedInteger(160, 4), // FIRST_BREAK
        new NamedInteger(161, 5), // SPORTS
        new NamedInteger(162, 6), // SECOND_BREAK
        new NamedInteger(163, 7), // CLUB
        new NamedInteger(164, 8), // EVENING_SCHOOL
        new NamedInteger(165, 9), // EVENING_ROOM
        new NamedInteger(166, 10), // SLEEP
        new NamedInteger(167, 1), // MONDAY
        new NamedInteger(168, 2), // TUESDAY
        new NamedInteger(169, 3), // WEDNESDAY
        new NamedInteger(170, 4), // THURSDAY
        new NamedInteger(171, 5), // FRIDAY
        new NamedInteger(172, 6), // SATURDAY
        new NamedInteger(173, 0), // SUNDAY
        new NamedInteger(174, 0), // NORMAL
        new NamedInteger(175, 1), // SAFE
        new NamedInteger(176, 2), // DANGEROUS
        new NamedInteger(177, 0), // INVALID
        new NamedInteger(178, 1), // Clothes Changed
        new NamedInteger(179, 2), // Card Initialized
        new NamedInteger(180, 3), // Card Destroyed
        new NamedInteger(181, 4), // Hi Poly Model Initialized
        new NamedInteger(182, 5), // Hi Poly Model Loaded
        new NamedInteger(183, 6), // Card Added to Class
        new NamedInteger(184, 7), // A Period Ends
        new NamedInteger(185, 8), // NPC Answers in Conversation
        new NamedInteger(186, 9), // Npc Starts Walking to a Room
        new NamedInteger(187, 10), // Npc Wants to do something with no Target
        new NamedInteger(188, 11), // Npc Wants to Talk With Someone
        new NamedInteger(189, 12), // Npc Wants to Talk With Someone About Someone
        new NamedInteger(190, 13), // PC conversation state updated
        new NamedInteger(298, 14), // Pc Answers in a Conversation
        new NamedInteger(299, 15), // PC conversation line updated
        new NamedInteger(300, 16), // Card Changes Room
        new NamedInteger(301, 17), // Key Press
        new NamedInteger(302, 18), // H Position Change
        new NamedInteger(303, 19), // After PC Response
        new NamedInteger(304, 20), // After NPC Response
        new NamedInteger(305, 21), // HI Poly Despawn
        new NamedInteger(306, 21), // HI Poly Despawn
        new NamedInteger(307, 22), // H End
        new NamedInteger(308, 23), // H Start
        new NamedInteger(191, 0), // ENERGETIC
        new NamedInteger(192, 1), // EMBARRASSED
        new NamedInteger(193, 2), // JEALOUS
        new NamedInteger(194, 3), // ANGRY
        new NamedInteger(195, 4), // SAD
        new NamedInteger(196, 5), // RELAXED
        new NamedInteger(197, 6), // AROUSED
        new NamedInteger(198, 7), // SERIOUS
        new NamedInteger(199, 8), // NORMAL
        new NamedInteger(200, 0), // Kissing
        new NamedInteger(201, 1), // Breast Caress
        new NamedInteger(202, 2), // Vagina Caress
        new NamedInteger(203, 3), // Penis Caress
        new NamedInteger(204, 4), // Cunningus
        new NamedInteger(205, 5), // Fellation
        new NamedInteger(206, 6), // Doggy Style
        new NamedInteger(207, 7), // Femdom
        new NamedInteger(208, 8), // Anal
        new NamedInteger(209, 9), // No Condom
        new NamedInteger(210, 10), // Swallow
        new NamedInteger(211, 11), // Creampies
        new NamedInteger(212, 12), // Bukkake
        new NamedInteger(213, 4), // Together Forever
        new NamedInteger(214, 5), // I'll get you
        new NamedInteger(215, 6), // Unforgivable
        new NamedInteger(216, 7), // Cheater
        new NamedInteger(217, 8), // I hate that I...
        new NamedInteger(218, 9), // The lowest trash...
        new NamedInteger(219, 10), // Gone too far...
        new NamedInteger(220, 11), // What shall I do next
        new NamedInteger(221, 12), // Haven't spoken to
        new NamedInteger(222, 13), // Don't know
        new NamedInteger(223, 14), // Who?
        new NamedInteger(224, 15), // No interest
        new NamedInteger(225, 16), // I'm curious!
        new NamedInteger(226, 17), // Wanna get back together
        new NamedInteger(227, 18), // Former GF/BF
        new NamedInteger(228, 19), // Let's get married
        new NamedInteger(229, 20), // Mai waifu
        new NamedInteger(230, 21), // Lover, for now
        new NamedInteger(231, 22), // I want to break up
        new NamedInteger(232, 23), // Overflowing love!
        new NamedInteger(233, 24), // Angel
        new NamedInteger(234, 25), // Like, but can't say it
        new NamedInteger(235, 26), // One-Sided Love
        new NamedInteger(236, 27), // No doubt it's love!
        new NamedInteger(237, 28), // I think I like them...
        new NamedInteger(238, 29), // Shameless!
        new NamedInteger(239, 30), // Hate but love
        new NamedInteger(240, 31), // Best Friend
        new NamedInteger(241, 32), // Good buddies
        new NamedInteger(242, 33), // Hole Brother/ Rod Sister
        new NamedInteger(243, 34), // Friend
        new NamedInteger(244, 35), // Sex Friend
        new NamedInteger(245, 36), // Closer than friends
        new NamedInteger(246, 37), // Normal Fags go die
        new NamedInteger(247, 38), // Love Rival
        new NamedInteger(248, 39), // Classmate
        new NamedInteger(249, 40), // Piece of shit...
        new NamedInteger(250, 41), // Fated Enemies
        new NamedInteger(251, 42), // You should die
        new NamedInteger(252, 43), // 1000 deaths not enough
        new NamedInteger(253, 44), // Love but hate
        new NamedInteger(254, 45), // Physically Impossible
        new NamedInteger(255, 46), // Don't want to get involved
        new NamedInteger(256, 47), // Not good with these types
        new NamedInteger(257, 48), // Homeroom Teacher
        new NamedInteger(258, 49), // Incompetent Teacher
        new NamedInteger(259, 50), // Ideal Teacher
        new NamedInteger(260, 51), // Teacher I've longed for
        new NamedInteger(261, 52), // Normal Student
        new NamedInteger(262, 53), // Problem Student
        new NamedInteger(263, 54), // Favorite Student
        new NamedInteger(264, 55), // Special Student
        new NamedInteger(265, 56), // Forbidden Relationship
        new NamedInteger(266, 57), // Secret Relationship
        new NamedInteger(267, 58), // Makes my heart throb
        new NamedInteger(268, 59), // Really pisses me off
        new NamedInteger(269, 60), // ( •᷄ὤ•᷅)
        new NamedInteger(270, 61), // Really wanna fuck
        new NamedInteger(271, 62), // Slut
        new NamedInteger(272, 63), // Lewd Promise
        new NamedInteger(273, 64), // Good Chemistry
        new NamedInteger(274, 65), // Death flag for lover cheating
        new NamedInteger(275, 66), // Inactive with > 600 love, active otherwise
        new NamedInteger(276, 67), // Seat number of the card their lover cheated with
        new NamedInteger(277, 68), // Opinion65
        new NamedInteger(278, 69), // Witnessed target card having public H
        new NamedInteger(279, 70), // Witnessed partner of target card having public H
        new NamedInteger(280, 71), // Active if insulted by target card at least once
        new NamedInteger(281, 72), // Active if lost fight to target card at least once
        new NamedInteger(282, 73), // Opinion70
        new NamedInteger(282, 73), // Opinion70
        new NamedInteger(283, 74), // Opinion71
        new NamedInteger(284, 75), // Opinion72
        new NamedInteger(285, 76), // Opinion73
        new NamedInteger(286, 77), // Opinion74
        new NamedInteger(287, 78), // Active if slapped by target card at least once
        new NamedInteger(288, 79), // 0 if this is a fresh class, 1 otherwise
        new NamedInteger(289, 80), // Opinion77
        new NamedInteger(290, 81), // Opinion78
        new NamedInteger(291, 82), // Opinion79
        new NamedInteger(292, 83), // Opinion80
        new NamedInteger(293, 84), // Opinion81
        new NamedInteger(294, 85), // Opinion82
        new NamedInteger(295, 86), // Opinion83
        new NamedInteger(296, 87), // Opinion84
        new NamedInteger(297, 88), // Opinion85
        new NamedInteger(298, 0), // School gates
        new NamedInteger(299, 1), // Back street
        new NamedInteger(300, 2), // Outside gymnasium
        new NamedInteger(301, 3), // School route
        new NamedInteger(302, 4), // Boys' changing room
        new NamedInteger(303, 5), // Girls' changing room
        new NamedInteger(304, 6), // Boys' shower
        new NamedInteger(305, 7), // Girls' shower
        new NamedInteger(306, 8), // Lockers
        new NamedInteger(307, 9), // Outside teachers lounge
        new NamedInteger(308, 10), // Outside toilets
        new NamedInteger(309, 11), // Outside classroom
        new NamedInteger(310, 12), // Rooftop access
        new NamedInteger(311, 13), // Old building 1st floor
        new NamedInteger(312, 14), // Old building 2nd floor
        new NamedInteger(313, 15), // Old building 3rd floor
        new NamedInteger(314, 16), // Teachers lounge
        new NamedInteger(315, 17), // Infirmary
        new NamedInteger(316, 18), // Library
        new NamedInteger(317, 19), // Classroom
        new NamedInteger(318, 20), // Boys' Toilets
        new NamedInteger(319, 21), // Girls' Toilets
        new NamedInteger(320, 22), // Rooftop
        new NamedInteger(321, 23), // Outside counsel
        new NamedInteger(322, 24), // Outside cafeteria
        new NamedInteger(323, 25), // Courtyard
        new NamedInteger(324, 26), // 2nd floor hallway
        new NamedInteger(325, 27), // 3rd floor passage
        new NamedInteger(326, 28), // Swimming pool
        new NamedInteger(327, 29), // Track
        new NamedInteger(328, 30), // Baseball field
        new NamedInteger(329, 31), // Dojo
        new NamedInteger(330, 32), // Gymnasium
        new NamedInteger(331, 33), // Arts room
        new NamedInteger(332, 34), // Multipurpose room
        new NamedInteger(333, 35), // Japanese room
        new NamedInteger(334, 36), // Behind Dojo
        new NamedInteger(335, 37), // Outside Dojo
        new NamedInteger(336, 38), // Cafeteria
        new NamedInteger(337, 39), // Outside Station
        new NamedInteger(338, 40), // Karaoke
        new NamedInteger(339, 41), // Boys' night room
        new NamedInteger(340, 42), // Girls' night room
        new NamedInteger(341, 43), // Boys' room
        new NamedInteger(342, 44), // Girls' room
        new NamedInteger(343, 45), // Boys' shower stall
        new NamedInteger(344, 46), // Girls' shower stall
        new NamedInteger(345, 47), // Boys' toilet stall
        new NamedInteger(346, 48), // Girls' toilet stall
        new NamedInteger(347, 49), // Counseling room
        new NamedInteger(348, 50), // Gym storeroom
        new NamedInteger(349, 51), // Love Hotel
        new NamedInteger(350, 52), // Machine room
        new NamedInteger(351, 58), // MINNA_PLAY
        new NamedInteger(352, 2), // HOMEROOM
        new NamedInteger(352, 11) // EXAM
    ]);

    private static int[] IndexNamedIntegers(ReadOnlySpan<NamedInteger> constants)
    {
        var indexed = new int[constants.Length];

        for (var index = 0; index < constants.Length; index++)
            indexed[index] = constants[index].Integer;

        // Explicit selectors win over ordinal fallback, and the first duplicate wins.
        for (int index = constants.Length - 1; index >= 0; index--)
            indexed[constants[index].Selector - 1] = constants[index].Integer;

        return indexed;
    }

    internal static AauValue NamedConstant(AauValueKind type, int selector) => type == AauValueKind.Integer && selector >= 1 && selector <= NamedIntegers.Length ? new AauValue(NamedIntegers[selector - 1]) : default;

    private readonly record struct NamedInteger(int Selector, int Integer);
}