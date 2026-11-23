using Operand = AAReborn.Formats.AA2U.AauValueType;
using AAReborn.Formats.AA2U;

namespace AAReborn.Modules.Compatibility.AA2U.Language;

// Tables follow Event.cpp, Actions.cpp, Expressions.cpp and NamedConstant.cpp in AA2Unlimited 312c658b256f41771a5488fbf79a677d7b4551a8.
internal static partial class AauOperationCatalog
{
    private static readonly AauOperationDefinition[] Events =
    [
        new("Clothes Changed", []), // 1
        new("Card Initialized", []), // 2
        new("Card Destroyed", []), // 3
        new("Hi Poly Model Initialized", []), // 4
        new("Hi Poly Model Loaded", []), // 5
        new("Card Added to Class", []), // 6
        new("A Period Ends", []), // 7
        new("Npc Answers in a Conversation", []), // 8
        new("Npc Starts Walking to a Room", []), // 9
        new("Npc Wants to do something with no Target", []), // 10
        new("Npc Wants to Talk With Someone", []), // 11
        new("Npc Wants to Talk With Someone About Someone", []), // 12
        new("PC conversation state updated", []), // 13
        new("Pc Answers in a Conversation", []), // 14
        new("PC conversation line updated", []), // 15
        new("Card Changes Room", []), // 16
        new("Key Press", []), // 17
        new("H Position Change", []), // 18
        new("After PC Response", []), // 19
        new("After NPC Response", []), // 20
        new("HI Poly Despawn", []), // 21
        new("H End", []), // 22
        new("H Start", []), // 23
        new("Card Expelled", []), // 24
        new("Conversation End", []), // 25
        new("Relationship Points Changed", []), // 26
        new("Delayed Execution", []), // 27
    ];

    private static readonly AauOperationDefinition[] Actions =
    [
        new("Set Variable", [Operand.Invalid, Operand.Invalid]), // 1
        new("If", [Operand.Boolean]), // 2
        new("Else If", [Operand.Boolean]), // 3
        new("Else", []), // 4
        new("Conditional Jump", [Operand.Integer, Operand.Boolean]), // 5
        new("Loop", []), // 6
        new("Break If", [Operand.Boolean]), // 7
        new("Continue If", [Operand.Boolean]), // 8
        new("For Loop", [Operand.Invalid, Operand.Integer, Operand.Integer]), // 9
        new("Switch Style", [Operand.Integer, Operand.Integer]), // 10
        new("End Execution", []), // 11
        new("Add Love Points", [Operand.Integer, Operand.Integer, Operand.Integer]), // 12
        new("Add Like Points", [Operand.Integer, Operand.Integer, Operand.Integer]), // 13
        new("Add Dislike Points", [Operand.Integer, Operand.Integer, Operand.Integer]), // 14
        new("Add Hate Points", [Operand.Integer, Operand.Integer, Operand.Integer]), // 15
        new("Add Points", [Operand.Integer, Operand.Integer, Operand.Integer, Operand.Integer]), // 16
        new("Conditional End Execution", [Operand.Boolean]), // 17
        new("Set Npc Normal Response Success", [Operand.Boolean]), // 18
        new("Set Npc Normal Response Percent", [Operand.Integer]), // 19
        new("Make Npc Move to Room", [Operand.Integer, Operand.Integer]), // 20
        new("Make Npc do Action with no Target", [Operand.Integer, Operand.Integer]), // 21
        new("Make Npc Talk to Character", [Operand.Integer, Operand.Integer, Operand.Integer]), // 22
        new("Make Npc Talk to Character about someone", [Operand.Integer, Operand.Integer, Operand.Integer, Operand.Integer]), // 23
        new("Set Card Storage Integer", [Operand.Integer, Operand.String, Operand.Integer]), // 24
        new("Set Card Storage Float", [Operand.Integer, Operand.String, Operand.Float]), // 25
        new("Set Card Storage String", [Operand.Integer, Operand.String, Operand.String]), // 26
        new("Set Card Storage Bool", [Operand.Integer, Operand.String, Operand.Boolean]), // 27
        new("Remove Card Storage Integer", [Operand.Integer, Operand.String]), // 28
        new("Remove Card Storage Float", [Operand.Integer, Operand.String]), // 29
        new("Remove Card Storage String", [Operand.Integer, Operand.String]), // 30
        new("Remove Card Storage Bool", [Operand.Integer, Operand.String]), // 31
        new("Set Virtue", [Operand.Integer, Operand.Integer]), // 32
        new("Set Trait", [Operand.Integer, Operand.Integer, Operand.Boolean]), // 33
        new("Set Personality", [Operand.Integer, Operand.Integer]), // 34
        new("Set Voice Pitch", [Operand.Integer, Operand.Integer]), // 35
        new("Set Club", [Operand.Integer, Operand.Integer]), // 36
        new("Set Club Value", [Operand.Integer, Operand.Integer]), // 37
        new("Set Club Rank", [Operand.Integer, Operand.Integer]), // 38
        new("Set Intelligence", [Operand.Integer, Operand.Integer]), // 39
        new("Set Intelligence Value", [Operand.Integer, Operand.Integer]), // 40
        new("Set Intelligence Rank", [Operand.Integer, Operand.Integer]), // 41
        new("Set Strength", [Operand.Integer, Operand.Integer]), // 42
        new("Set Strength Value", [Operand.Integer, Operand.Integer]), // 43
        new("Set Strength Rank", [Operand.Integer, Operand.Integer]), // 44
        new("Set Sociability", [Operand.Integer, Operand.Integer]), // 45
        new("Set First Name", [Operand.Integer, Operand.String]), // 46
        new("Set Last Name", [Operand.Integer, Operand.String]), // 47
        new("Set Sex Orientation", [Operand.Integer, Operand.Integer]), // 48
        new("Set Description", [Operand.Integer, Operand.String]), // 49
        new("Change Player Character", [Operand.Integer]), // 50
        new("Start H scene", [Operand.Integer, Operand.Integer]), // 51
        new("Set Sex Experience: Vaginal", [Operand.Integer, Operand.Boolean]), // 52
        new("Set Sex Experience: Anal", [Operand.Integer, Operand.Boolean]), // 53
        new("Add Mood", [Operand.Integer, Operand.Integer, Operand.Integer]), // 54
        new("Replace Mood", [Operand.Integer, Operand.Integer, Operand.Integer, Operand.Integer]), // 55
        new("Set Item - Lover's", [Operand.Integer, Operand.String]), // 56
        new("Set Item - Friend's", [Operand.Integer, Operand.String]), // 57
        new("Set Item - Sexual", [Operand.Integer, Operand.String]), // 58
        new("Set H Compatibility", [Operand.Integer, Operand.Integer, Operand.Integer]), // 59
        new("Set NPC status", [Operand.Integer, Operand.Integer]), // 60
        new("Voyeur Clean Up", []), // 61
        new("Set Points", [Operand.Integer, Operand.Integer, Operand.Float, Operand.Float, Operand.Float, Operand.Float, Operand.Float]), // 62
        new("Write Log", [Operand.String]), // 63
        new("Cum Stat - Vaginal", [Operand.Integer, Operand.Integer, Operand.Integer]), // 64
        new("Cum Stat - Anal", [Operand.Integer, Operand.Integer, Operand.Integer]), // 65
        new("Cum Stat - Oral", [Operand.Integer, Operand.Integer, Operand.Integer]), // 66
        new("Cum Stat - All", [Operand.Integer, Operand.Integer, Operand.Integer]), // 67
        new("Climax Stat - Single", [Operand.Integer, Operand.Integer, Operand.Integer]), // 68
        new("Climax Stat - Simultaneous", [Operand.Integer, Operand.Integer, Operand.Integer]), // 69
        new("H Stat - Condoms Used", [Operand.Integer, Operand.Integer, Operand.Integer]), // 70
        new("H Stat - Vaginal", [Operand.Integer, Operand.Integer, Operand.Integer]), // 71
        new("H Stat - Anal", [Operand.Integer, Operand.Integer, Operand.Integer]), // 72
        new("H Stat - All", [Operand.Integer, Operand.Integer, Operand.Integer]), // 73
        new("Cum Stat - Risky", [Operand.Integer, Operand.Integer, Operand.Integer]), // 74
        new("Set Lover", [Operand.Integer, Operand.Integer, Operand.Boolean]), // 75
        new("Sex Consensual", [Operand.Integer]), // 76
        new("Lock character", [Operand.Integer, Operand.Integer]), // 77
        new("Set Fap State", [Operand.Integer, Operand.Integer]), // 78
        new("Set Auto-PC state", [Operand.Boolean]), // 79
        new("Set Normal PC Response", [Operand.Integer]), // 80
        new("Set Clothing State", [Operand.Integer, Operand.Integer]), // 81
        new("Set Cherry Status", [Operand.Integer, Operand.Integer, Operand.Integer]), // 82
        new("Set Cum", [Operand.Integer, Operand.Boolean]), // 83
        new("Set Tears", [Operand.Integer, Operand.Boolean]), // 84
        new("Set Highlight", [Operand.Integer, Operand.Boolean]), // 85
        new("Set Glasses", [Operand.Integer, Operand.Boolean]), // 86
        new("Set Pose", [Operand.Integer, Operand.String]), // 87
        new("Cancel NPC's action", [Operand.Integer]), // 88
        new("Set Npc Current Response Answer", [Operand.Integer]), // 89
        new("Turn on H-AI", [Operand.Boolean]), // 90
        new("Change PC Target", [Operand.Integer]), // 91
        new("Set Strong PC Response", [Operand.Integer]), // 92
        new("Set Absolute PC Response", [Operand.Integer]), // 93
        new("Set Npc Strong Response Success", [Operand.Boolean]), // 94
        new("Set Npc Strong Response Percent", [Operand.Integer]), // 95
        new("Set Npc Absolute Response Percent", [Operand.Integer]), // 96
        new("Set Npc Absolute Response Success", [Operand.Boolean]), // 97
        new("Set H Preference", [Operand.Integer, Operand.Integer, Operand.Boolean]), // 98
        new("Set Opinion", [Operand.Integer, Operand.Integer, Operand.Integer, Operand.Integer]), // 99
        new("Set Decals", [Operand.Integer, Operand.Integer, Operand.Integer]), // 100
        new("Action About Room", [Operand.Integer, Operand.Integer]), // 101
        new("H-AI Exit Lock", [Operand.Boolean]), // 102
        new("Set Room Target", [Operand.Integer, Operand.Integer]), // 103
        new("Set Fighting Stance", [Operand.Integer, Operand.Integer]), // 104
        new("Swap Dominant", []), // 105
        new("Set Stamina", [Operand.Integer, Operand.Integer]), // 106
        new("Set period timer", [Operand.Integer]), // 107
        new("Notification", [Operand.String, Operand.Boolean]), // 108
        new("Call LUA Procedure", [Operand.String]), // 109
        new("Set Class Storage Integer", [Operand.String, Operand.Integer]), // 110
        new("Set Class Storage Float", [Operand.String, Operand.Float]), // 111
        new("Set Class Storage String", [Operand.String, Operand.String]), // 112
        new("Set Class Storage Bool", [Operand.String, Operand.Boolean]), // 113
        new("Add Stat Modifier: Virtue", [Operand.Integer, Operand.String, Operand.Integer]), // 114
        new("Add Stat Modifier: Sociability", [Operand.Integer, Operand.String, Operand.Integer]), // 115
        new("Add Stat Modifier: Strength", [Operand.Integer, Operand.String, Operand.Integer]), // 116
        new("Add Stat Modifier: Intelligence", [Operand.Integer, Operand.String, Operand.Integer]), // 117
        new("Add Stat Modifier: Club", [Operand.Integer, Operand.String, Operand.Integer]), // 118
        new("Kick out", [Operand.Integer]), // 119
        new("Add card to class", [Operand.Integer, Operand.Integer, Operand.String]), // 120
        new("Change h position", [Operand.Integer]), // 121
        new("Add Trait Modifier", [Operand.Integer, Operand.Integer, Operand.String, Operand.Integer]), // 122
        new("Set Gust of Wind", [Operand.Boolean]), // 123
        new("Set First H Partner", [Operand.Integer, Operand.String]), // 124
        new("Set First Anal Partner", [Operand.Integer, Operand.String]), // 125
        new("Set Latest H Partner", [Operand.Integer, Operand.String]), // 126
        new("Set Partner Count", [Operand.Integer, Operand.Integer]), // 127
        new("Set H Partner Count", [Operand.Integer, Operand.Integer]), // 128
        new("Set Victory Count", [Operand.Integer, Operand.Integer]), // 129
        new("Set Classes Skipped", [Operand.Integer, Operand.Integer]), // 130
        new("Set Winning Count", [Operand.Integer, Operand.Integer]), // 131
        new("Set Reject Count", [Operand.Integer, Operand.Integer]), // 132
        new("Set Academic Exam Grade", [Operand.Integer, Operand.Integer]), // 133
        new("Set Sports Exam Grade", [Operand.Integer, Operand.Integer]), // 134
        new("Set Club Exam Grade", [Operand.Integer, Operand.Integer]), // 135
        new("Set Applied Relationship Data", [Operand.Integer, Operand.Integer, Operand.Integer, Operand.Integer]), // 136
        new("Arrange Date", [Operand.Integer, Operand.Integer]), // 137
        new("Promise Lewd Reward", [Operand.Integer, Operand.Integer]), // 138
        new("Emit Delayed Optional Event", [Operand.Integer, Operand.String]), // 139
        new("Emit Delayed Required Event", [Operand.Integer, Operand.String]), // 140
        new("Set Condom-Override state", [Operand.Boolean]), // 141
        new("Set Condom-Value state", [Operand.Boolean]), // 142
        new("Set Skirt State", [Operand.Integer, Operand.Integer]), // 143
        new("Set Pregnancy Risk", [Operand.Integer, Operand.Integer, Operand.Integer]), // 144
    ];

    private static readonly AauOperationDefinition[] InvalidExpressions =
    [
        new("Constant", [], Operand.Invalid), // 1
        new("Variable", [], Operand.Invalid), // 2
        new("Enumeration", [], Operand.Invalid), // 3
    ];

    private static readonly AauOperationDefinition[] IntegerExpressions =
    [
        new("Constant", [], Operand.Integer), // 1
        new("Variable", [], Operand.Integer), // 2
        new("Enumeration", [], Operand.Integer), // 3
        new("Random Int", [Operand.Integer, Operand.Integer], Operand.Integer), // 4
        new("+", [Operand.Integer, Operand.Integer], Operand.Integer), // 5
        new("-", [Operand.Integer, Operand.Integer], Operand.Integer), // 6
        new("/", [Operand.Integer, Operand.Integer], Operand.Integer), // 7
        new("*", [Operand.Integer, Operand.Integer], Operand.Integer), // 8
        new("Triggering Card", [], Operand.Integer), // 9
        new("This Card", [], Operand.Integer), // 10
        new("Npc Answer - Target", [], Operand.Integer), // 11
        new("Npc Answer - Conversation ID", [], Operand.Integer), // 12
        new("Npc Room Target", [], Operand.Integer), // 13
        new("Npc Action", [], Operand.Integer), // 14
        new("Npc Talk Target", [], Operand.Integer), // 15
        new("Npc Talk About", [], Operand.Integer), // 16
        new("Period - Starting", [], Operand.Integer), // 17
        new("Period - Ending", [], Operand.Integer), // 18
        new("Love Points", [Operand.Integer, Operand.Integer], Operand.Integer), // 19
        new("Like Points", [Operand.Integer, Operand.Integer], Operand.Integer), // 20
        new("Dislike Points", [Operand.Integer, Operand.Integer], Operand.Integer), // 21
        new("Hate Points", [Operand.Integer, Operand.Integer], Operand.Integer), // 22
        new("Float to Int", [Operand.Float], Operand.Integer), // 23
        new("Get Card Storage Int", [Operand.Integer, Operand.String, Operand.Integer], Operand.Integer), // 24
        new("Virtue", [Operand.Integer], Operand.Integer), // 25
        new("Personality", [Operand.Integer], Operand.Integer), // 26
        new("Voice Pitch", [Operand.Integer], Operand.Integer), // 27
        new("Club", [Operand.Integer], Operand.Integer), // 28
        new("Club Value", [Operand.Integer], Operand.Integer), // 29
        new("Club Rank", [Operand.Integer], Operand.Integer), // 30
        new("Intelligence", [Operand.Integer], Operand.Integer), // 31
        new("Intelligence Value", [Operand.Integer], Operand.Integer), // 32
        new("Intelligence Rank", [Operand.Integer], Operand.Integer), // 33
        new("Strength", [Operand.Integer], Operand.Integer), // 34
        new("Strength Value", [Operand.Integer], Operand.Integer), // 35
        new("Strength Rank", [Operand.Integer], Operand.Integer), // 36
        new("Sociability", [Operand.Integer], Operand.Integer), // 37
        new("Partner Count", [Operand.Integer], Operand.Integer), // 38
        new("Npc Original Response Chance", [], Operand.Integer), // 39
        new("Npc Current Response Chance", [], Operand.Integer), // 40
        new("Sex Orientation", [Operand.Integer], Operand.Integer), // 41
        new("String Length", [Operand.String], Operand.Integer), // 42
        new("First Index Of", [Operand.String, Operand.String], Operand.Integer), // 43
        new("String to Int", [Operand.String], Operand.Integer), // 44
        new("First Index Of Starting At", [Operand.String, Operand.String, Operand.Integer], Operand.Integer), // 45
        new("Gender", [Operand.Integer], Operand.Integer), // 46
        new("Days Passed", [], Operand.Integer), // 47
        new("Current Day", [], Operand.Integer), // 48
        new("Current Period", [], Operand.Integer), // 49
        new("Pregnancy Risk", [Operand.Integer, Operand.Integer], Operand.Integer), // 50
        new("Current Style", [Operand.Integer], Operand.Integer), // 51
        new("State", [], Operand.Integer), // 52
        new("Actor", [Operand.Integer], Operand.Integer), // 53
        new("NPC Response", [], Operand.Integer), // 54
        new("Player Character", [], Operand.Integer), // 55
        new("Find Seat", [Operand.String], Operand.Integer), // 56
        new("Reject Count", [Operand.Integer], Operand.Integer), // 57
        new("Win Count", [Operand.Integer], Operand.Integer), // 58
        new("Victory Count", [Operand.Integer], Operand.Integer), // 59
        new("Skip Count", [Operand.Integer], Operand.Integer), // 60
        new("PC Original Response", [], Operand.Integer), // 61
        new("Conversation ID", [], Operand.Integer), // 62
        new("Event ID", [], Operand.Integer), // 63
        new("Find Style", [Operand.Integer, Operand.String], Operand.Integer), // 64
        new("Get Mood Strength", [Operand.Integer, Operand.Integer], Operand.Integer), // 65
        new("Get Strongest Mood", [Operand.Integer], Operand.Integer), // 66
        new("Get H compatibility", [Operand.Integer, Operand.Integer], Operand.Integer), // 67
        new("Get NPC Status", [Operand.Integer], Operand.Integer), // 68
        new("Answer Action", [], Operand.Integer), // 69
        new("Is Answering", [], Operand.Integer), // 70
        new("Cum Stat - Vaginal", [Operand.Integer, Operand.Integer], Operand.Integer), // 71
        new("Cum Stat - Anal", [Operand.Integer, Operand.Integer], Operand.Integer), // 72
        new("Cum Stat - Oral", [Operand.Integer, Operand.Integer], Operand.Integer), // 73
        new("Cum Stat - Total Vaginal", [Operand.Integer], Operand.Integer), // 74
        new("Cum Stat - Total Anal", [Operand.Integer], Operand.Integer), // 75
        new("Cum Stat - Total Oral", [Operand.Integer], Operand.Integer), // 76
        new("Cum Stat - All", [Operand.Integer, Operand.Integer], Operand.Integer), // 77
        new("Cum Stat - Total All", [Operand.Integer], Operand.Integer), // 78
        new("Climax Stat - Single", [Operand.Integer, Operand.Integer], Operand.Integer), // 79
        new("Climax Stat - Total Single", [Operand.Integer], Operand.Integer), // 80
        new("Climax Stat - Simultaneous", [Operand.Integer, Operand.Integer], Operand.Integer), // 81
        new("Climax Stat - Total Simultaneous", [Operand.Integer], Operand.Integer), // 82
        new("H Stat - Condoms Used", [Operand.Integer, Operand.Integer], Operand.Integer), // 83
        new("H Stat - Total Condoms Used", [Operand.Integer], Operand.Integer), // 84
        new("H Stat - Vaginal", [Operand.Integer, Operand.Integer], Operand.Integer), // 85
        new("H Stat - Total Vaginal", [Operand.Integer], Operand.Integer), // 86
        new("H Stat - Anal", [Operand.Integer, Operand.Integer], Operand.Integer), // 87
        new("H Stat - Total Anal", [Operand.Integer], Operand.Integer), // 88
        new("H Stat - All", [Operand.Integer, Operand.Integer], Operand.Integer), // 89
        new("H Stat - Total All", [Operand.Integer], Operand.Integer), // 90
        new("Cum Stat - Risky", [Operand.Integer, Operand.Integer], Operand.Integer), // 91
        new("Cum Stat - Total Risky", [Operand.Integer], Operand.Integer), // 92
        new("Locked state", [Operand.Integer], Operand.Integer), // 93
        new("FapState", [Operand.Integer], Operand.Integer), // 94
        new("Cherry Status", [Operand.Integer, Operand.Integer], Operand.Integer), // 95
        new("Line", [], Operand.Integer), // 96
        new("Current Room", [Operand.Integer], Operand.Integer), // 97
        new("Get PC TalkAbout", [], Operand.Integer), // 98
        new("INVALID", [], Operand.Integer), // 99
        new("Npc Original Response", [], Operand.Boolean), // 100
        new("Npc Current Response", [], Operand.Integer), // 101
        new("Key pressed", [], Operand.Integer), // 102
        new("Get Target", [Operand.Integer], Operand.Integer), // 103
        new("Current Conversation", [Operand.Integer], Operand.Integer), // 104
        new("H Position", [], Operand.Integer), // 105
        new("Get Height", [Operand.Integer], Operand.Integer), // 106
        new("Active actor", [], Operand.Integer), // 107
        new("Passive actor", [], Operand.Integer), // 108
        new("PC Effective Response", [], Operand.Integer), // 109
        new("Npc Effective Response Chance", [], Operand.Integer), // 110
        new("Get Figure", [Operand.Integer], Operand.Integer), // 111
        new("Get Opinion", [Operand.Integer, Operand.Integer, Operand.Integer], Operand.Integer), // 112
        new("Get Breast Size", [Operand.Integer], Operand.Integer), // 113
        new("Get Decals", [Operand.Integer, Operand.Integer], Operand.Integer), // 114
        new("Action About Room", [Operand.Integer], Operand.Integer), // 115
        new("Fighting Stance", [Operand.Integer], Operand.Integer), // 116
        new("Dominant actor", [], Operand.Integer), // 117
        new("Submissive actor", [], Operand.Integer), // 118
        new("Get Stamina", [Operand.Integer], Operand.Integer), // 119
        new("Get Period Timer", [], Operand.Integer), // 120
        new("Get Class Storage Int", [Operand.String, Operand.Integer], Operand.Integer), // 121
        new("Get PC Target", [], Operand.Integer), // 122
        new("Virtue Modifier", [Operand.Integer, Operand.String], Operand.Integer), // 123
        new("Real Virtue", [Operand.Integer], Operand.Integer), // 124
        new("Sociability Modifier", [Operand.Integer, Operand.String], Operand.Integer), // 125
        new("Real Sociability", [Operand.Integer], Operand.Integer), // 126
        new("Intelligence Modifier", [Operand.Integer, Operand.String], Operand.Integer), // 127
        new("Real Intelligence Value", [Operand.Integer], Operand.Integer), // 128
        new("Strength Modifier", [Operand.Integer, Operand.String], Operand.Integer), // 129
        new("Real Strength Value", [Operand.Integer], Operand.Integer), // 130
        new("Club Modifier", [Operand.Integer, Operand.String], Operand.Integer), // 131
        new("Real Club Value", [Operand.Integer], Operand.Integer), // 132
        new("Get LocationTarget", [Operand.Integer], Operand.Integer), // 133
        new("Npc Strong Response Modifier", [], Operand.Integer), // 134
        new("Npc Absolute Response Modifier", [], Operand.Integer), // 135
        new("Get PC Room Target", [], Operand.Integer), // 136
        new("Trait Modifier", [Operand.Integer, Operand.Integer, Operand.String], Operand.Integer), // 137
        new("Unbount Trait Value", [Operand.Integer, Operand.Integer], Operand.Integer), // 138
        new("Get Current Outfit", [Operand.Integer], Operand.Integer), // 139
        new("Get lover days", [Operand.Integer, Operand.Integer], Operand.Integer), // 140
        new("Get Sports Exam Grade", [Operand.Integer], Operand.Integer), // 141
        new("Get Academic Exam Grade", [Operand.Integer], Operand.Integer), // 142
        new("Get Club Exam Grade", [Operand.Integer], Operand.Integer), // 143
        new("Sexual Partner Count", [Operand.Integer], Operand.Integer), // 144
        new("Club Type", [Operand.Integer], Operand.Integer), // 145
        new("Get Love", [], Operand.Integer), // 146
        new("Get Like", [], Operand.Integer), // 147
        new("Get Dislike", [], Operand.Integer), // 148
        new("Get Hate", [], Operand.Integer), // 149
        new("Relationship Points Changed Towards", [], Operand.Integer), // 150
        new("Get Delayed Event's Period", [], Operand.Integer), // 151
        new("Call LUA Function", [Operand.String], Operand.Integer), // 152
        new("Get Skirt State", [Operand.Integer], Operand.Integer), // 153
    ];

    private static readonly AauOperationDefinition[] BooleanExpressions =
    [
        new("Constant", [], Operand.Boolean), // 1
        new("Variable", [], Operand.Boolean), // 2
        new("Enumeration", [], Operand.Boolean), // 3
        new("Logical And", [Operand.Boolean, Operand.Boolean], Operand.Boolean), // 4
        new("Logical Or", [Operand.Boolean, Operand.Boolean], Operand.Boolean), // 5
        new("Greater Than", [Operand.Integer, Operand.Integer], Operand.Boolean), // 6
        new("Greater Than or Equal", [Operand.Integer, Operand.Integer], Operand.Boolean), // 7
        new("Equal", [Operand.Integer, Operand.Integer], Operand.Boolean), // 8
        new("Less Than or Equal", [Operand.Integer, Operand.Integer], Operand.Boolean), // 9
        new("Less Than", [Operand.Integer, Operand.Integer], Operand.Boolean), // 10
        new("Not", [Operand.Boolean], Operand.Boolean), // 11
        new("String - Equal", [Operand.String, Operand.String], Operand.Boolean), // 12
        new("Not Equal", [Operand.Integer, Operand.Integer], Operand.Boolean), // 13
        new("Npc Original Response Success", [], Operand.Boolean), // 14
        new("Npc Normal Response Success", [], Operand.Boolean), // 15
        new("Is Seat Filled", [Operand.Integer], Operand.Boolean), // 16
        new("Is Lover", [Operand.Integer, Operand.Integer], Operand.Boolean), // 17
        new("Greater Than", [Operand.Float, Operand.Float], Operand.Boolean), // 18
        new("Greater Than or Equal", [Operand.Float, Operand.Float], Operand.Boolean), // 19
        new("Equal", [Operand.Float, Operand.Float], Operand.Boolean), // 20
        new("Less Than or Equal", [Operand.Float, Operand.Float], Operand.Boolean), // 21
        new("Less Than", [Operand.Float, Operand.Float], Operand.Boolean), // 22
        new("Not Equal", [Operand.Float, Operand.Float], Operand.Boolean), // 23
        new("Get Card Storage Bool", [Operand.Integer, Operand.String, Operand.Boolean], Operand.Boolean), // 24
        new("Trait", [Operand.Integer, Operand.Integer], Operand.Boolean), // 25
        new("Check Interruption Action", [Operand.Integer], Operand.Boolean), // 26
        new("Check Minna Action", [Operand.Integer], Operand.Boolean), // 27
        new("Check Force Action", [Operand.Integer], Operand.Boolean), // 28
        new("Check Sex Action", [Operand.Integer], Operand.Boolean), // 29
        new("Check NoPrompt Action", [Operand.Integer], Operand.Boolean), // 30
        new("Check Game Over Action", [Operand.Integer], Operand.Boolean), // 31
        new("Check No Target Action", [Operand.Integer], Operand.Boolean), // 32
        new("Roll Float", [Operand.Float], Operand.Boolean), // 33
        new("Roll Int", [Operand.Integer], Operand.Boolean), // 34
        new("Sex Experience: Vaginal", [Operand.Integer], Operand.Boolean), // 35
        new("Sex Experience: Anal", [Operand.Integer], Operand.Boolean), // 36
        new("Has Lovers", [Operand.Integer], Operand.Boolean), // 37
        new("Get Auto-PC", [], Operand.Boolean), // 38
        new("Get Cum", [Operand.Integer], Operand.Boolean), // 39
        new("Get Tears", [Operand.Integer], Operand.Boolean), // 40
        new("Get Highlight", [Operand.Integer], Operand.Boolean), // 41
        new("Get Glasses", [Operand.Integer], Operand.Boolean), // 42
        new("Pose exists", [Operand.String], Operand.Boolean), // 43
        new("Npc Effective Response Success", [], Operand.Boolean), // 44
        new("Get H Preference", [Operand.Integer, Operand.Integer], Operand.Boolean), // 45
        new("Get Class Storage Bool", [Operand.String, Operand.Boolean], Operand.Boolean), // 46
        new("Check Skip Action", [Operand.Integer], Operand.Boolean), // 47
        new("Check Private Room", [Operand.Integer], Operand.Boolean), // 48
        new("Has Date With", [Operand.Integer, Operand.Integer], Operand.Boolean), // 49
        new("Promised a Lewd Reward To", [Operand.Integer, Operand.Integer], Operand.Boolean), // 50
        new("Get Delayed Event Required", [], Operand.Boolean), // 51
        new("Call LUA Function", [Operand.String], Operand.Boolean), // 52
        new("Get Condom-Override", [], Operand.Boolean), // 53
        new("Get Condom-Value", [], Operand.Boolean), // 54
    ];

    private static readonly AauOperationDefinition[] FloatExpressions =
    [
        new("Constant", [], Operand.Float), // 1
        new("Variable", [], Operand.Float), // 2
        new("Enumeration", [], Operand.Float), // 3
        new("Random Float", [Operand.Float, Operand.Float], Operand.Float), // 4
        new("+", [Operand.Float, Operand.Float], Operand.Float), // 5
        new("-", [Operand.Float, Operand.Float], Operand.Float), // 6
        new("/", [Operand.Float, Operand.Float], Operand.Float), // 7
        new("*", [Operand.Float, Operand.Float], Operand.Float), // 8
        new("Int to Float", [Operand.Integer], Operand.Float), // 9
        new("Get Card Storage Float", [Operand.Integer, Operand.String, Operand.Float], Operand.Float), // 10
        new("String to Float", [Operand.String], Operand.Float), // 11
        new("Sex Orientation Multiplier", [Operand.Integer, Operand.Integer], Operand.Float), // 12
        new("Get Class Storage Float", [Operand.String, Operand.Float], Operand.Float), // 13
        new("Like Orientation Multiplier", [Operand.Integer, Operand.Integer], Operand.Float), // 14
        new("Call LUA Function", [Operand.String], Operand.Float), // 15
    ];

    private static readonly AauOperationDefinition[] StringExpressions =
    [
        new("Constant", [], Operand.String), // 1
        new("Variable", [], Operand.String), // 2
        new("Enumeration", [], Operand.String), // 3
        new("Substring", [Operand.String, Operand.Integer, Operand.Integer], Operand.String), // 4
        new("Last Name", [Operand.Integer], Operand.String), // 5
        new("First Name", [Operand.Integer], Operand.String), // 6
        new("Get Card Storage String", [Operand.Integer, Operand.String, Operand.String], Operand.String), // 7
        new("+", [Operand.String, Operand.String], Operand.String), // 8
        new("Int to String", [Operand.Integer], Operand.String), // 9
        new("Float to String", [Operand.Float], Operand.String), // 10
        new("Bool to String", [Operand.Boolean], Operand.String), // 11
        new("Description", [Operand.Integer], Operand.String), // 12
        new("Replace substring", [Operand.Integer, Operand.Integer, Operand.Integer, Operand.String], Operand.String), // 13
        new("Last Sex Partner", [Operand.Integer], Operand.String), // 14
        new("First Sex Partner", [Operand.Integer], Operand.String), // 15
        new("First Anal Partner", [Operand.Integer], Operand.String), // 16
        new("Item - Lover's", [Operand.Integer], Operand.String), // 17
        new("Item - Friend's", [Operand.Integer], Operand.String), // 18
        new("Item - Sexual", [Operand.Integer], Operand.String), // 19
        new("Full Name", [Operand.Integer], Operand.String), // 20
        new("LUA Add Parameter", [Operand.String, Operand.String], Operand.String), // 21
        new("Get Class Storage String", [Operand.String, Operand.String], Operand.String), // 22
        new("Get Delayed Event Label", [], Operand.String), // 23
        new("Get comma separated value by index", [Operand.String, Operand.Integer, Operand.String], Operand.String), // 24
        new("Call LUA Function", [Operand.String], Operand.String), // 25
    ];

    private static readonly AauNamedConstant[] IntegerNamedConstants =
    [
        new(1, new(0)), // Love Points
        new(2, new(1)), // Like Points
        new(3, new(2)), // Dislike Points
        new(4, new(3)), // Hate Points
        new(5, new(0)), // ENCOURAGE
        new(6, new(1)), // CALM
        new(7, new(2)), // PRAISE
        new(8, new(3)), // GRUMBLE
        new(9, new(4)), // APOLOGIZE
        new(10, new(5)), // ENCOURAGE_STUDY
        new(11, new(6)), // ENCOURAGE_EXERCISE
        new(12, new(7)), // ENCOURAGE_CLUB
        new(13, new(8)), // ENCOURAGE_GET_ALONG
        new(14, new(9)), // REPRIMAND_LEWD
        new(15, new(10)), // GOOD_RUMOR
        new(16, new(11)), // GET_ALONG_WITH
        new(17, new(12)), // I_WANNA_GET_ALONG_WITH
        new(18, new(13)), // BAD_RUMOR
        new(19, new(14)), // DO_YOU_LIKE
        new(20, new(15)), // TALK_LIFE
        new(21, new(16)), // TALK_HOBBIES
        new(22, new(17)), // TALK_FOOD
        new(23, new(18)), // TALK_LOVE
        new(24, new(19)), // TALK_LEWD
        new(25, new(20)), // STUDY_TOGETHER
        new(26, new(21)), // EXERCISE_TOGETHER
        new(27, new(22)), // CLUB_TOGETHER
        new(28, new(23)), // MASSAGE
        new(29, new(24)), // GOTO_CLASS
        new(30, new(25)), // LUNCH_TOGETHER
        new(31, new(26)), // TEA_TOGETHER
        new(32, new(27)), // GO_HOME_TOGETHER
        new(33, new(28)), // GO_PLAY_TOGETHER
        new(34, new(29)), // GO_EAT_TOGETHER
        new(35, new(30)), // GO_KARAOKE_TOGETHER
        new(36, new(31)), // STUDY_HOME
        new(37, new(32)), // STUDY_HOME_H
        new(38, new(33)), // INSULT
        new(39, new(34)), // FIGHT
        new(40, new(35)), // FORCE_IGNORE
        new(41, new(36)), // FORCE_SHOW_THAT
        new(42, new(37)), // FORCE_PUT_THIS_ON
        new(43, new(38)), // FORCE_H
        new(44, new(39)), // MAKE_JOIN_CLUB
        new(45, new(40)), // ASK_DATE
        new(46, new(41)), // CONFESS
        new(47, new(42)), // ASK_COUPLE
        new(48, new(43)), // ASK_BREAKUP
        new(49, new(44)), // HEADPAT
        new(50, new(45)), // HUG
        new(51, new(46)), // KISS
        new(52, new(47)), // TOUCH
        new(53, new(48)), // NORMAL_H
        new(54, new(49)), // FOLLOW_ME
        new(55, new(50)), // GO_AWAY
        new(56, new(51)), // COME_TO
        new(57, new(52)), // NEVERMIND
        new(58, new(53)), // MINNA_STUDY
        new(59, new(54)), // MINNA_SPORTS
        new(60, new(55)), // MINNA_CLUB
        new(61, new(56)), // MINNA_LUNCH
        new(62, new(57)), // MINNA_REST
        new(63, new(59)), // MINNA_EAT
        new(64, new(60)), // MINNA_KARAOKE
        new(65, new(61)), // MINNA_BE_FRIENDLY
        new(66, new(62)), // MINNA_COME
        new(67, new(63)), // INTERRUPT_COMPETE
        new(68, new(64)), // INTERRUPT_WHAT_ARE_YOU_DOING
        new(69, new(65)), // INTERRUPT_STOP_QUARREL
        new(70, new(66)), // H_END
        new(71, new(67)), // H_NOTE
        new(72, new(68)), // TRY_3P
        new(73, new(69)), // REQUEST_MASSAGE
        new(74, new(70)), // REQUEST_KISS
        new(75, new(71)), // REQUEST_HUG
        new(76, new(72)), // SKIP_CLASS
        new(77, new(73)), // SKIP_CLASS_H
        new(78, new(74)), // SKIP_CLASS_SURPRISE_H
        new(79, new(77)), // DID_YOU_HAVE_H
        new(80, new(76)), // SHOW_UNDERWEAR
        new(81, new(75)), // DID_YOU_HAVE_H_WITH
        new(82, new(78)), // EXCHANGE_ITEMS
        new(83, new(79)), // LEWD_PROMISE
        new(84, new(80)), // LEWD_REWARD
        new(85, new(81)), // TOGETHER_FOREVER
        new(86, new(82)), // MURDER
        new(87, new(83)), // SLAP
        new(88, new(84)), // GOOD_MORNING_KISS
        new(89, new(85)), // GOOD_BYE_KISS
        new(90, new(86)), // NO_PROMPT_KISS
        new(91, new(87)), // FORCE_BREAKUP
        new(92, new(88)), // REVEAL_PREGNANCY
        new(93, new(89)), // I_WILL_CHEAT
        new(94, new(90)), // EXPLOITABLE_LINE
        new(95, new(91)), // STOP_FOLLOWING
        new(96, new(92)), // MURDER_NOTICE
        new(97, new(93)), // SOMEONE_LIKES_YOU
        new(98, new(94)), // SOMEONE_GOT_CONFESSED_TO
        new(99, new(95)), // DID_YOU_DATE_SOMEONE
        new(100, new(96)), // I_SAW_SOMEONE_HAVE_H
        new(101, new(114)), // GUST_OF_WIND
        new(102, new(97)), // DO_NOT_GET_INVOLVED
        new(103, new(98)), // SHAMELESS
        new(104, new(99)), // NO_PROMPT_H
        new(105, new(101)), // AFTER_DATE_H
        new(106, new(102)), // FOLLOW_ME_H
        new(107, new(103)), // DATE_GREETING
        new(108, new(105)), // CHANGE_CLOTHES
        new(109, new(106)), // STALK
        new(110, new(107)), // STALK_FROM_AFAR
        new(111, new(108)), // DO_STUDY
        new(112, new(109)), // DO_EXERCISE
        new(113, new(110)), // DO_CLUB
        new(114, new(112)), // BREAK_CHAT
        new(115, new(113)), // BREAK_H
        new(116, new(115)), // TEST_3P
        new(117, new(117)), // MINNA_H
        new(118, new(0)), // EASYGOING
        new(119, new(1)), // AFFABLE
        new(120, new(2)), // BAD_WITH_GUYS
        new(121, new(3)), // BAD_WITH_GIRLS
        new(122, new(4)), // CHARMING
        new(123, new(5)), // TSUNDERE
        new(124, new(6)), // CHIVALROUS
        new(125, new(7)), // TRENDY
        new(126, new(8)), // OBEDIENT
        new(127, new(9)), // POSITIVE
        new(128, new(10)), // SHY
        new(129, new(11)), // JEALOUS
        new(130, new(12)), // MELANCHOLY
        new(131, new(13)), // PERVERTED
        new(132, new(14)), // SERIOUS
        new(133, new(15)), // CALM
        new(134, new(16)), // IMPULSIVE
        new(135, new(17)), // ABSENTMINDED
        new(136, new(18)), // VIOLENT
        new(137, new(19)), // PASSIVE
        new(138, new(20)), // MEDDLESOME
        new(139, new(21)), // CLASS_PREZ
        new(140, new(22)), // CHATTY
        new(141, new(23)), // ALWAYS_HUNGRY
        new(142, new(24)), // ROMANTIC
        new(143, new(25)), // SINGLEMINDED
        new(144, new(26)), // INDECISIVE
        new(145, new(27)), // COMPETITIVE
        new(146, new(28)), // SCHEMING
        new(147, new(29)), // DILIGENT
        new(148, new(30)), // WILD
        new(149, new(31)), // MASOCHIST
        new(150, new(32)), // SWEATY
        new(151, new(33)), // EVIL
        new(152, new(34)), // DEAF
        new(153, new(35)), // EXPLOITABLE
        new(154, new(36)), // ASEXUAL
        new(155, new(37)), // LUCKY
        new(156, new(38)), // RAINBOW
        new(157, new(0)), // MORNING_ROOM
        new(158, new(1)), // MORNING_SCHOOL
        new(159, new(3)), // FIRST_LESSON
        new(160, new(4)), // FIRST_BREAK
        new(161, new(5)), // SPORTS
        new(162, new(6)), // SECOND_BREAK
        new(163, new(7)), // CLUB
        new(164, new(8)), // EVENING_SCHOOL
        new(165, new(9)), // EVENING_ROOM
        new(166, new(10)), // SLEEP
        new(167, new(1)), // MONDAY
        new(168, new(2)), // TUESDAY
        new(169, new(3)), // WEDNESDAY
        new(170, new(4)), // THURSDAY
        new(171, new(5)), // FRIDAY
        new(172, new(6)), // SATURDAY
        new(173, new(0)), // SUNDAY
        new(174, new(0)), // NORMAL
        new(175, new(1)), // SAFE
        new(176, new(2)), // DANGEROUS
        new(177, new(0)), // INVALID
        new(178, new(1)), // Clothes Changed
        new(179, new(2)), // Card Initialized
        new(180, new(3)), // Card Destroyed
        new(181, new(4)), // Hi Poly Model Initialized
        new(182, new(5)), // Hi Poly Model Loaded
        new(183, new(6)), // Card Added to Class
        new(184, new(7)), // A Period Ends
        new(185, new(8)), // NPC Answers in Conversation
        new(186, new(9)), // Npc Starts Walking to a Room
        new(187, new(10)), // Npc Wants to do something with no Target
        new(188, new(11)), // Npc Wants to Talk With Someone
        new(189, new(12)), // Npc Wants to Talk With Someone About Someone
        new(190, new(13)), // PC conversation state updated
        new(298, new(14)), // Pc Answers in a Conversation
        new(299, new(15)), // PC conversation line updated
        new(300, new(16)), // Card Changes Room
        new(301, new(17)), // Key Press
        new(302, new(18)), // H Position Change
        new(303, new(19)), // After PC Response
        new(304, new(20)), // After NPC Response
        new(305, new(21)), // HI Poly Despawn
        new(306, new(21)), // HI Poly Despawn
        new(307, new(22)), // H End
        new(308, new(23)), // H Start
        new(191, new(0)), // ENERGETIC
        new(192, new(1)), // EMBARRASSED
        new(193, new(2)), // JEALOUS
        new(194, new(3)), // ANGRY
        new(195, new(4)), // SAD
        new(196, new(5)), // RELAXED
        new(197, new(6)), // AROUSED
        new(198, new(7)), // SERIOUS
        new(199, new(8)), // NORMAL
        new(200, new(0)), // Kissing
        new(201, new(1)), // Breast Caress
        new(202, new(2)), // Vagina Caress
        new(203, new(3)), // Penis Caress
        new(204, new(4)), // Cunningus
        new(205, new(5)), // Fellation
        new(206, new(6)), // Doggy Style
        new(207, new(7)), // Femdom
        new(208, new(8)), // Anal
        new(209, new(9)), // No Condom
        new(210, new(10)), // Swallow
        new(211, new(11)), // Creampies
        new(212, new(12)), // Bukkake
        new(213, new(4)), // Together Forever
        new(214, new(5)), // I'll get you
        new(215, new(6)), // Unforgivable
        new(216, new(7)), // Cheater
        new(217, new(8)), // I hate that I...
        new(218, new(9)), // The lowest trash...
        new(219, new(10)), // Gone too far...
        new(220, new(11)), // What shall I do next
        new(221, new(12)), // Haven't spoken to
        new(222, new(13)), // Don't know
        new(223, new(14)), // Who?
        new(224, new(15)), // No interest
        new(225, new(16)), // I'm curious!
        new(226, new(17)), // Wanna get back together
        new(227, new(18)), // Former GF/BF
        new(228, new(19)), // Let's get married
        new(229, new(20)), // Mai waifu
        new(230, new(21)), // Lover, for now
        new(231, new(22)), // I want to break up
        new(232, new(23)), // Overflowing love!
        new(233, new(24)), // Angel
        new(234, new(25)), // Like, but can't say it
        new(235, new(26)), // One-Sided Love
        new(236, new(27)), // No doubt it's love!
        new(237, new(28)), // I think I like them...
        new(238, new(29)), // Shameless!
        new(239, new(30)), // Hate but love
        new(240, new(31)), // Best Friend
        new(241, new(32)), // Good buddies
        new(242, new(33)), // Hole Brother/ Rod Sister
        new(243, new(34)), // Friend
        new(244, new(35)), // Sex Friend
        new(245, new(36)), // Closer than friends
        new(246, new(37)), // Normal Fags go die
        new(247, new(38)), // Love Rival
        new(248, new(39)), // Classmate
        new(249, new(40)), // Piece of shit...
        new(250, new(41)), // Fated Enemies
        new(251, new(42)), // You should die
        new(252, new(43)), // 1000 deaths not enough
        new(253, new(44)), // Love but hate
        new(254, new(45)), // Physically Impossible
        new(255, new(46)), // Don't want to get involved
        new(256, new(47)), // Not good with these types
        new(257, new(48)), // Homeroom Teacher
        new(258, new(49)), // Incompetent Teacher
        new(259, new(50)), // Ideal Teacher
        new(260, new(51)), // Teacher I've longed for
        new(261, new(52)), // Normal Student
        new(262, new(53)), // Problem Student
        new(263, new(54)), // Favorite Student
        new(264, new(55)), // Special Student
        new(265, new(56)), // Forbidden Relationship
        new(266, new(57)), // Secret Relationship
        new(267, new(58)), // Makes my heart throb
        new(268, new(59)), // Really pisses me off
        new(269, new(60)), // ( •᷄ὤ•᷅)
        new(270, new(61)), // Really wanna fuck
        new(271, new(62)), // Slut
        new(272, new(63)), // Lewd Promise
        new(273, new(64)), // Good Chemistry
        new(274, new(65)), // Death flag for lover cheating
        new(275, new(66)), // Inactive with > 600 love, active otherwise
        new(276, new(67)), // Seat number of the card their lover cheated with
        new(277, new(68)), // Opinion65
        new(278, new(69)), // Witnessed target card having public H
        new(279, new(70)), // Witnessed partner of target card having public H
        new(280, new(71)), // Active if insulted by target card at least once
        new(281, new(72)), // Active if lost fight to target card at least once
        new(282, new(73)), // Opinion70
        new(282, new(73)), // Opinion70
        new(283, new(74)), // Opinion71
        new(284, new(75)), // Opinion72
        new(285, new(76)), // Opinion73
        new(286, new(77)), // Opinion74
        new(287, new(78)), // Active if slapped by target card at least once
        new(288, new(79)), // 0 if this is a fresh class, 1 otherwise
        new(289, new(80)), // Opinion77
        new(290, new(81)), // Opinion78
        new(291, new(82)), // Opinion79
        new(292, new(83)), // Opinion80
        new(293, new(84)), // Opinion81
        new(294, new(85)), // Opinion82
        new(295, new(86)), // Opinion83
        new(296, new(87)), // Opinion84
        new(297, new(88)), // Opinion85
        new(298, new(0)), // School gates
        new(299, new(1)), // Back street
        new(300, new(2)), // Outside gymnasium
        new(301, new(3)), // School route
        new(302, new(4)), // Boys' changing room
        new(303, new(5)), // Girls' changing room
        new(304, new(6)), // Boys' shower
        new(305, new(7)), // Girls' shower
        new(306, new(8)), // Lockers
        new(307, new(9)), // Outside teachers lounge
        new(308, new(10)), // Outside toilets
        new(309, new(11)), // Outside classroom
        new(310, new(12)), // Rooftop access
        new(311, new(13)), // Old building 1st floor
        new(312, new(14)), // Old building 2nd floor
        new(313, new(15)), // Old building 3rd floor
        new(314, new(16)), // Teachers lounge
        new(315, new(17)), // Infirmary
        new(316, new(18)), // Library
        new(317, new(19)), // Classroom
        new(318, new(20)), // Boys' Toilets
        new(319, new(21)), // Girls' Toilets
        new(320, new(22)), // Rooftop
        new(321, new(23)), // Outside counsel
        new(322, new(24)), // Outside cafeteria
        new(323, new(25)), // Courtyard
        new(324, new(26)), // 2nd floor hallway
        new(325, new(27)), // 3rd floor passage
        new(326, new(28)), // Swimming pool
        new(327, new(29)), // Track
        new(328, new(30)), // Baseball field
        new(329, new(31)), // Dojo
        new(330, new(32)), // Gymnasium
        new(331, new(33)), // Arts room
        new(332, new(34)), // Multipurpose room
        new(333, new(35)), // Japanese room
        new(334, new(36)), // Behind Dojo
        new(335, new(37)), // Outside Dojo
        new(336, new(38)), // Cafeteria
        new(337, new(39)), // Outside Station
        new(338, new(40)), // Karaoke
        new(339, new(41)), // Boys' night room
        new(340, new(42)), // Girls' night room
        new(341, new(43)), // Boys' room
        new(342, new(44)), // Girls' room
        new(343, new(45)), // Boys' shower stall
        new(344, new(46)), // Girls' shower stall
        new(345, new(47)), // Boys' toilet stall
        new(346, new(48)), // Girls' toilet stall
        new(347, new(49)), // Counseling room
        new(348, new(50)), // Gym storeroom
        new(349, new(51)), // Love Hotel
        new(350, new(52)), // Machine room
        new(351, new(58)), // MINNA_PLAY
        new(352, new(2)), // HOMEROOM
        new(352, new(11)), // EXAM
    ];
}
