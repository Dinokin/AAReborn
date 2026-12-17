using AAReborn.Formats.AA2U;

namespace AAReborn.Gameplay.Modules;

internal static partial class AauOperationCatalog
{
    private static readonly NamedInteger[] namedIntegers =
    [
        new(1, 0), // Love Points
        new(2, 1), // Like Points
        new(3, 2), // Dislike Points
        new(4, 3), // Hate Points
        new(5, 0), // ENCOURAGE
        new(6, 1), // CALM
        new(7, 2), // PRAISE
        new(8, 3), // GRUMBLE
        new(9, 4), // APOLOGIZE
        new(10, 5), // ENCOURAGE_STUDY
        new(11, 6), // ENCOURAGE_EXERCISE
        new(12, 7), // ENCOURAGE_CLUB
        new(13, 8), // ENCOURAGE_GET_ALONG
        new(14, 9), // REPRIMAND_LEWD
        new(15, 10), // GOOD_RUMOR
        new(16, 11), // GET_ALONG_WITH
        new(17, 12), // I_WANNA_GET_ALONG_WITH
        new(18, 13), // BAD_RUMOR
        new(19, 14), // DO_YOU_LIKE
        new(20, 15), // TALK_LIFE
        new(21, 16), // TALK_HOBBIES
        new(22, 17), // TALK_FOOD
        new(23, 18), // TALK_LOVE
        new(24, 19), // TALK_LEWD
        new(25, 20), // STUDY_TOGETHER
        new(26, 21), // EXERCISE_TOGETHER
        new(27, 22), // CLUB_TOGETHER
        new(28, 23), // MASSAGE
        new(29, 24), // GOTO_CLASS
        new(30, 25), // LUNCH_TOGETHER
        new(31, 26), // TEA_TOGETHER
        new(32, 27), // GO_HOME_TOGETHER
        new(33, 28), // GO_PLAY_TOGETHER
        new(34, 29), // GO_EAT_TOGETHER
        new(35, 30), // GO_KARAOKE_TOGETHER
        new(36, 31), // STUDY_HOME
        new(37, 32), // STUDY_HOME_H
        new(38, 33), // INSULT
        new(39, 34), // FIGHT
        new(40, 35), // FORCE_IGNORE
        new(41, 36), // FORCE_SHOW_THAT
        new(42, 37), // FORCE_PUT_THIS_ON
        new(43, 38), // FORCE_H
        new(44, 39), // MAKE_JOIN_CLUB
        new(45, 40), // ASK_DATE
        new(46, 41), // CONFESS
        new(47, 42), // ASK_COUPLE
        new(48, 43), // ASK_BREAKUP
        new(49, 44), // HEADPAT
        new(50, 45), // HUG
        new(51, 46), // KISS
        new(52, 47), // TOUCH
        new(53, 48), // NORMAL_H
        new(54, 49), // FOLLOW_ME
        new(55, 50), // GO_AWAY
        new(56, 51), // COME_TO
        new(57, 52), // NEVERMIND
        new(58, 53), // MINNA_STUDY
        new(59, 54), // MINNA_SPORTS
        new(60, 55), // MINNA_CLUB
        new(61, 56), // MINNA_LUNCH
        new(62, 57), // MINNA_REST
        new(63, 59), // MINNA_EAT
        new(64, 60), // MINNA_KARAOKE
        new(65, 61), // MINNA_BE_FRIENDLY
        new(66, 62), // MINNA_COME
        new(67, 63), // INTERRUPT_COMPETE
        new(68, 64), // INTERRUPT_WHAT_ARE_YOU_DOING
        new(69, 65), // INTERRUPT_STOP_QUARREL
        new(70, 66), // H_END
        new(71, 67), // H_NOTE
        new(72, 68), // TRY_3P
        new(73, 69), // REQUEST_MASSAGE
        new(74, 70), // REQUEST_KISS
        new(75, 71), // REQUEST_HUG
        new(76, 72), // SKIP_CLASS
        new(77, 73), // SKIP_CLASS_H
        new(78, 74), // SKIP_CLASS_SURPRISE_H
        new(79, 77), // DID_YOU_HAVE_H
        new(80, 76), // SHOW_UNDERWEAR
        new(81, 75), // DID_YOU_HAVE_H_WITH
        new(82, 78), // EXCHANGE_ITEMS
        new(83, 79), // LEWD_PROMISE
        new(84, 80), // LEWD_REWARD
        new(85, 81), // TOGETHER_FOREVER
        new(86, 82), // MURDER
        new(87, 83), // SLAP
        new(88, 84), // GOOD_MORNING_KISS
        new(89, 85), // GOOD_BYE_KISS
        new(90, 86), // NO_PROMPT_KISS
        new(91, 87), // FORCE_BREAKUP
        new(92, 88), // REVEAL_PREGNANCY
        new(93, 89), // I_WILL_CHEAT
        new(94, 90), // EXPLOITABLE_LINE
        new(95, 91), // STOP_FOLLOWING
        new(96, 92), // MURDER_NOTICE
        new(97, 93), // SOMEONE_LIKES_YOU
        new(98, 94), // SOMEONE_GOT_CONFESSED_TO
        new(99, 95), // DID_YOU_DATE_SOMEONE
        new(100, 96), // I_SAW_SOMEONE_HAVE_H
        new(101, 114), // GUST_OF_WIND
        new(102, 97), // DO_NOT_GET_INVOLVED
        new(103, 98), // SHAMELESS
        new(104, 99), // NO_PROMPT_H
        new(105, 101), // AFTER_DATE_H
        new(106, 102), // FOLLOW_ME_H
        new(107, 103), // DATE_GREETING
        new(108, 105), // CHANGE_CLOTHES
        new(109, 106), // STALK
        new(110, 107), // STALK_FROM_AFAR
        new(111, 108), // DO_STUDY
        new(112, 109), // DO_EXERCISE
        new(113, 110), // DO_CLUB
        new(114, 112), // BREAK_CHAT
        new(115, 113), // BREAK_H
        new(116, 115), // TEST_3P
        new(117, 117), // MINNA_H
        new(118, 0), // EASYGOING
        new(119, 1), // AFFABLE
        new(120, 2), // BAD_WITH_GUYS
        new(121, 3), // BAD_WITH_GIRLS
        new(122, 4), // CHARMING
        new(123, 5), // TSUNDERE
        new(124, 6), // CHIVALROUS
        new(125, 7), // TRENDY
        new(126, 8), // OBEDIENT
        new(127, 9), // POSITIVE
        new(128, 10), // SHY
        new(129, 11), // JEALOUS
        new(130, 12), // MELANCHOLY
        new(131, 13), // PERVERTED
        new(132, 14), // SERIOUS
        new(133, 15), // CALM
        new(134, 16), // IMPULSIVE
        new(135, 17), // ABSENTMINDED
        new(136, 18), // VIOLENT
        new(137, 19), // PASSIVE
        new(138, 20), // MEDDLESOME
        new(139, 21), // CLASS_PREZ
        new(140, 22), // CHATTY
        new(141, 23), // ALWAYS_HUNGRY
        new(142, 24), // ROMANTIC
        new(143, 25), // SINGLEMINDED
        new(144, 26), // INDECISIVE
        new(145, 27), // COMPETITIVE
        new(146, 28), // SCHEMING
        new(147, 29), // DILIGENT
        new(148, 30), // WILD
        new(149, 31), // MASOCHIST
        new(150, 32), // SWEATY
        new(151, 33), // EVIL
        new(152, 34), // DEAF
        new(153, 35), // EXPLOITABLE
        new(154, 36), // ASEXUAL
        new(155, 37), // LUCKY
        new(156, 38), // RAINBOW
        new(157, 0), // MORNING_ROOM
        new(158, 1), // MORNING_SCHOOL
        new(159, 3), // FIRST_LESSON
        new(160, 4), // FIRST_BREAK
        new(161, 5), // SPORTS
        new(162, 6), // SECOND_BREAK
        new(163, 7), // CLUB
        new(164, 8), // EVENING_SCHOOL
        new(165, 9), // EVENING_ROOM
        new(166, 10), // SLEEP
        new(167, 1), // MONDAY
        new(168, 2), // TUESDAY
        new(169, 3), // WEDNESDAY
        new(170, 4), // THURSDAY
        new(171, 5), // FRIDAY
        new(172, 6), // SATURDAY
        new(173, 0), // SUNDAY
        new(174, 0), // NORMAL
        new(175, 1), // SAFE
        new(176, 2), // DANGEROUS
        new(177, 0), // INVALID
        new(178, 1), // Clothes Changed
        new(179, 2), // Card Initialized
        new(180, 3), // Card Destroyed
        new(181, 4), // Hi Poly Model Initialized
        new(182, 5), // Hi Poly Model Loaded
        new(183, 6), // Card Added to Class
        new(184, 7), // A Period Ends
        new(185, 8), // NPC Answers in Conversation
        new(186, 9), // Npc Starts Walking to a Room
        new(187, 10), // Npc Wants to do something with no Target
        new(188, 11), // Npc Wants to Talk With Someone
        new(189, 12), // Npc Wants to Talk With Someone About Someone
        new(190, 13), // PC conversation state updated
        new(298, 14), // Pc Answers in a Conversation
        new(299, 15), // PC conversation line updated
        new(300, 16), // Card Changes Room
        new(301, 17), // Key Press
        new(302, 18), // H Position Change
        new(303, 19), // After PC Response
        new(304, 20), // After NPC Response
        new(305, 21), // HI Poly Despawn
        new(306, 21), // HI Poly Despawn
        new(307, 22), // H End
        new(308, 23), // H Start
        new(191, 0), // ENERGETIC
        new(192, 1), // EMBARRASSED
        new(193, 2), // JEALOUS
        new(194, 3), // ANGRY
        new(195, 4), // SAD
        new(196, 5), // RELAXED
        new(197, 6), // AROUSED
        new(198, 7), // SERIOUS
        new(199, 8), // NORMAL
        new(200, 0), // Kissing
        new(201, 1), // Breast Caress
        new(202, 2), // Vagina Caress
        new(203, 3), // Penis Caress
        new(204, 4), // Cunningus
        new(205, 5), // Fellation
        new(206, 6), // Doggy Style
        new(207, 7), // Femdom
        new(208, 8), // Anal
        new(209, 9), // No Condom
        new(210, 10), // Swallow
        new(211, 11), // Creampies
        new(212, 12), // Bukkake
        new(213, 4), // Together Forever
        new(214, 5), // I'll get you
        new(215, 6), // Unforgivable
        new(216, 7), // Cheater
        new(217, 8), // I hate that I...
        new(218, 9), // The lowest trash...
        new(219, 10), // Gone too far...
        new(220, 11), // What shall I do next
        new(221, 12), // Haven't spoken to
        new(222, 13), // Don't know
        new(223, 14), // Who?
        new(224, 15), // No interest
        new(225, 16), // I'm curious!
        new(226, 17), // Wanna get back together
        new(227, 18), // Former GF/BF
        new(228, 19), // Let's get married
        new(229, 20), // Mai waifu
        new(230, 21), // Lover, for now
        new(231, 22), // I want to break up
        new(232, 23), // Overflowing love!
        new(233, 24), // Angel
        new(234, 25), // Like, but can't say it
        new(235, 26), // One-Sided Love
        new(236, 27), // No doubt it's love!
        new(237, 28), // I think I like them...
        new(238, 29), // Shameless!
        new(239, 30), // Hate but love
        new(240, 31), // Best Friend
        new(241, 32), // Good buddies
        new(242, 33), // Hole Brother/ Rod Sister
        new(243, 34), // Friend
        new(244, 35), // Sex Friend
        new(245, 36), // Closer than friends
        new(246, 37), // Normal Fags go die
        new(247, 38), // Love Rival
        new(248, 39), // Classmate
        new(249, 40), // Piece of shit...
        new(250, 41), // Fated Enemies
        new(251, 42), // You should die
        new(252, 43), // 1000 deaths not enough
        new(253, 44), // Love but hate
        new(254, 45), // Physically Impossible
        new(255, 46), // Don't want to get involved
        new(256, 47), // Not good with these types
        new(257, 48), // Homeroom Teacher
        new(258, 49), // Incompetent Teacher
        new(259, 50), // Ideal Teacher
        new(260, 51), // Teacher I've longed for
        new(261, 52), // Normal Student
        new(262, 53), // Problem Student
        new(263, 54), // Favorite Student
        new(264, 55), // Special Student
        new(265, 56), // Forbidden Relationship
        new(266, 57), // Secret Relationship
        new(267, 58), // Makes my heart throb
        new(268, 59), // Really pisses me off
        new(269, 60), // ( •᷄ὤ•᷅)
        new(270, 61), // Really wanna fuck
        new(271, 62), // Slut
        new(272, 63), // Lewd Promise
        new(273, 64), // Good Chemistry
        new(274, 65), // Death flag for lover cheating
        new(275, 66), // Inactive with > 600 love, active otherwise
        new(276, 67), // Seat number of the card their lover cheated with
        new(277, 68), // Opinion65
        new(278, 69), // Witnessed target card having public H
        new(279, 70), // Witnessed partner of target card having public H
        new(280, 71), // Active if insulted by target card at least once
        new(281, 72), // Active if lost fight to target card at least once
        new(282, 73), // Opinion70
        new(282, 73), // Opinion70
        new(283, 74), // Opinion71
        new(284, 75), // Opinion72
        new(285, 76), // Opinion73
        new(286, 77), // Opinion74
        new(287, 78), // Active if slapped by target card at least once
        new(288, 79), // 0 if this is a fresh class, 1 otherwise
        new(289, 80), // Opinion77
        new(290, 81), // Opinion78
        new(291, 82), // Opinion79
        new(292, 83), // Opinion80
        new(293, 84), // Opinion81
        new(294, 85), // Opinion82
        new(295, 86), // Opinion83
        new(296, 87), // Opinion84
        new(297, 88), // Opinion85
        new(298, 0), // School gates
        new(299, 1), // Back street
        new(300, 2), // Outside gymnasium
        new(301, 3), // School route
        new(302, 4), // Boys' changing room
        new(303, 5), // Girls' changing room
        new(304, 6), // Boys' shower
        new(305, 7), // Girls' shower
        new(306, 8), // Lockers
        new(307, 9), // Outside teachers lounge
        new(308, 10), // Outside toilets
        new(309, 11), // Outside classroom
        new(310, 12), // Rooftop access
        new(311, 13), // Old building 1st floor
        new(312, 14), // Old building 2nd floor
        new(313, 15), // Old building 3rd floor
        new(314, 16), // Teachers lounge
        new(315, 17), // Infirmary
        new(316, 18), // Library
        new(317, 19), // Classroom
        new(318, 20), // Boys' Toilets
        new(319, 21), // Girls' Toilets
        new(320, 22), // Rooftop
        new(321, 23), // Outside counsel
        new(322, 24), // Outside cafeteria
        new(323, 25), // Courtyard
        new(324, 26), // 2nd floor hallway
        new(325, 27), // 3rd floor passage
        new(326, 28), // Swimming pool
        new(327, 29), // Track
        new(328, 30), // Baseball field
        new(329, 31), // Dojo
        new(330, 32), // Gymnasium
        new(331, 33), // Arts room
        new(332, 34), // Multipurpose room
        new(333, 35), // Japanese room
        new(334, 36), // Behind Dojo
        new(335, 37), // Outside Dojo
        new(336, 38), // Cafeteria
        new(337, 39), // Outside Station
        new(338, 40), // Karaoke
        new(339, 41), // Boys' night room
        new(340, 42), // Girls' night room
        new(341, 43), // Boys' room
        new(342, 44), // Girls' room
        new(343, 45), // Boys' shower stall
        new(344, 46), // Girls' shower stall
        new(345, 47), // Boys' toilet stall
        new(346, 48), // Girls' toilet stall
        new(347, 49), // Counseling room
        new(348, 50), // Gym storeroom
        new(349, 51), // Love Hotel
        new(350, 52), // Machine room
        new(351, 58), // MINNA_PLAY
        new(352, 2), // HOMEROOM
        new(352, 11) // EXAM
    ];

    internal static AauValue NamedConstant(AauValueKind type, int selector)
    {
        if (type != AauValueKind.Integer)
            return default;

        foreach (NamedInteger constant in namedIntegers)
        {
            if (constant.Selector == selector)
                return new AauValue(constant.Integer);
        }

        // Native lookup tries the row position after searching every explicit selector.
        return selector >= 1 && selector <= namedIntegers.Length ? new AauValue(namedIntegers[selector - 1].Integer) : default;
    }

    private readonly record struct NamedInteger(int Selector, int Integer);
}