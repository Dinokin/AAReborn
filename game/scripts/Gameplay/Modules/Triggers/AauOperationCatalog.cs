using AAReborn.Formats.AA2U;
using Kind = AAReborn.Formats.AA2U.AauValueKind;

namespace AAReborn.Gameplay.Modules.Triggers;

internal enum AauOperationKind
{
    Event,
    Action,
    Expression
}

internal readonly record struct AauOperationKey(AauOperationKind Kind, Kind Type, int Id);

internal static partial class AauOperationCatalog
{
    private static readonly Signature[] actions =
    [
        new("Set Variable", [
            Kind.Invalid,
            Kind.Invalid
        ]),
        new("If", [Kind.Boolean]),
        new("Else If", [Kind.Boolean]),
        new("Else", []),
        new("Conditional Jump", [
            Kind.Integer,
            Kind.Boolean
        ]),
        new("Loop", []),
        new("Break If", [Kind.Boolean]),
        new("Continue If", [Kind.Boolean]),
        new("For Loop", [
            Kind.Invalid,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Switch Style", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("End Execution", []),
        new("Add Love Points", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Add Like Points", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Add Dislike Points", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Add Hate Points", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Add Points", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Conditional End Execution", [Kind.Boolean]),
        new("Set Npc Normal Response Success", [Kind.Boolean]),
        new("Set Npc Normal Response Percent", [Kind.Integer]),
        new("Make Npc Move to Room", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Make Npc do Action with no Target", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Make Npc Talk to Character", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Make Npc Talk to Character about someone", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Card Storage Integer", [
            Kind.Integer,
            Kind.String,
            Kind.Integer
        ]),
        new("Set Card Storage Float", [
            Kind.Integer,
            Kind.String,
            Kind.Float
        ]),
        new("Set Card Storage String", [
            Kind.Integer,
            Kind.String,
            Kind.String
        ]),
        new("Set Card Storage Bool", [
            Kind.Integer,
            Kind.String,
            Kind.Boolean
        ]),
        new("Remove Card Storage Integer", [
            Kind.Integer,
            Kind.String
        ]),
        new("Remove Card Storage Float", [
            Kind.Integer,
            Kind.String
        ]),
        new("Remove Card Storage String", [
            Kind.Integer,
            Kind.String
        ]),
        new("Remove Card Storage Bool", [
            Kind.Integer,
            Kind.String
        ]),
        new("Set Virtue", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Trait", [
            Kind.Integer,
            Kind.Integer,
            Kind.Boolean
        ]),
        new("Set Personality", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Voice Pitch", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Club", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Club Value", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Club Rank", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Intelligence", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Intelligence Value", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Intelligence Rank", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Strength", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Strength Value", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Strength Rank", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Sociability", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set First Name", [
            Kind.Integer,
            Kind.String
        ]),
        new("Set Last Name", [
            Kind.Integer,
            Kind.String
        ]),
        new("Set Sex Orientation", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Description", [
            Kind.Integer,
            Kind.String
        ]),
        new("Change Player Character", [Kind.Integer]),
        new("Start H scene", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Sex Experience: Vaginal", [
            Kind.Integer,
            Kind.Boolean
        ]),
        new("Set Sex Experience: Anal", [
            Kind.Integer,
            Kind.Boolean
        ]),
        new("Add Mood", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Replace Mood", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Item - Lover's", [
            Kind.Integer,
            Kind.String
        ]),
        new("Set Item - Friend's", [
            Kind.Integer,
            Kind.String
        ]),
        new("Set Item - Sexual", [
            Kind.Integer,
            Kind.String
        ]),
        new("Set H Compatibility", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set NPC status", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Restore Encounter Player", []),
        new("Set Points", [
            Kind.Integer,
            Kind.Integer,
            Kind.Float,
            Kind.Float,
            Kind.Float,
            Kind.Float,
            Kind.Float
        ]),
        new("Write Log", [Kind.String]),
        new("Cum Stat - Vaginal", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Cum Stat - Anal", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Cum Stat - Oral", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Cum Stat - All", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Climax Stat - Single", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Climax Stat - Simultaneous", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("H Stat - Condoms Used", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("H Stat - Vaginal", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("H Stat - Anal", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("H Stat - All", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Cum Stat - Risky", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Lover", [
            Kind.Integer,
            Kind.Integer,
            Kind.Boolean
        ]),
        new("Sex Consensual", [Kind.Integer]),
        new("Lock character", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Fap State", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Auto-PC state", [Kind.Boolean]),
        new("Set Normal PC Response", [Kind.Integer]),
        new("Set Clothing State", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Cherry Status", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Cum", [
            Kind.Integer,
            Kind.Boolean
        ]),
        new("Set Tears", [
            Kind.Integer,
            Kind.Boolean
        ]),
        new("Set Highlight", [
            Kind.Integer,
            Kind.Boolean
        ]),
        new("Set Glasses", [
            Kind.Integer,
            Kind.Boolean
        ]),
        new("Set Pose", [
            Kind.Integer,
            Kind.String
        ]),
        new("Cancel NPC's action", [Kind.Integer]),
        new("Set Npc Current Response Answer", [Kind.Integer]),
        new("Turn on H-AI", [Kind.Boolean]),
        new("Change PC Target", [Kind.Integer]),
        new("Set Strong PC Response", [Kind.Integer]),
        new("Set Absolute PC Response", [Kind.Integer]),
        new("Set Npc Strong Response Success", [Kind.Boolean]),
        new("Set Npc Strong Response Percent", [Kind.Integer]),
        new("Set Npc Absolute Response Percent", [Kind.Integer]),
        new("Set Npc Absolute Response Success", [Kind.Boolean]),
        new("Set H Preference", [
            Kind.Integer,
            Kind.Integer,
            Kind.Boolean
        ]),
        new("Set Opinion", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Decals", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Action About Room", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("H-AI Exit Lock", [Kind.Boolean]),
        new("Set Room Target", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Fighting Stance", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Swap Dominant", []),
        new("Set Stamina", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set period timer", [Kind.Integer]),
        new("Notification", [
            Kind.String,
            Kind.Boolean
        ]),
        new("Call LUA Procedure", [Kind.String]),
        new("Set Class Storage Integer", [
            Kind.String,
            Kind.Integer
        ]),
        new("Set Class Storage Float", [
            Kind.String,
            Kind.Float
        ]),
        new("Set Class Storage String", [
            Kind.String,
            Kind.String
        ]),
        new("Set Class Storage Bool", [
            Kind.String,
            Kind.Boolean
        ]),
        new("Add Stat Modifier: Virtue", [
            Kind.Integer,
            Kind.String,
            Kind.Integer
        ]),
        new("Add Stat Modifier: Sociability", [
            Kind.Integer,
            Kind.String,
            Kind.Integer
        ]),
        new("Add Stat Modifier: Strength", [
            Kind.Integer,
            Kind.String,
            Kind.Integer
        ]),
        new("Add Stat Modifier: Intelligence", [
            Kind.Integer,
            Kind.String,
            Kind.Integer
        ]),
        new("Add Stat Modifier: Club", [
            Kind.Integer,
            Kind.String,
            Kind.Integer
        ]),
        new("Kick out", [Kind.Integer]),
        new("Add card to class", [
            Kind.Integer,
            Kind.Integer,
            Kind.String
        ]),
        new("Change h position", [Kind.Integer]),
        new("Add Trait Modifier", [
            Kind.Integer,
            Kind.Integer,
            Kind.String,
            Kind.Integer
        ]),
        new("Set Gust of Wind", [Kind.Boolean]),
        new("Set First H Partner", [
            Kind.Integer,
            Kind.String
        ]),
        new("Set First Anal Partner", [
            Kind.Integer,
            Kind.String
        ]),
        new("Set Latest H Partner", [
            Kind.Integer,
            Kind.String
        ]),
        new("Set Partner Count", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set H Partner Count", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Victory Count", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Classes Skipped", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Winning Count", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Reject Count", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Academic Exam Grade", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Sports Exam Grade", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Club Exam Grade", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Applied Relationship Data", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Arrange Date", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Promise Lewd Reward", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Emit Delayed Optional Event", [
            Kind.Integer,
            Kind.String
        ]),
        new("Emit Delayed Required Event", [
            Kind.Integer,
            Kind.String
        ]),
        new("Set Condom-Override state", [Kind.Boolean]),
        new("Set Condom-Value state", [Kind.Boolean]),
        new("Set Skirt State", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Set Pregnancy Risk", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ])
    ];

    private static readonly Signature[] integers =
    [
        new("Constant", []),
        new("Variable", []),
        new("Enumeration", []),
        new("Random Int", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("+", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("-", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("/", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("*", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Triggering Card", []),
        new("This Card", []),
        new("Npc Answer - Target", []),
        new("Npc Answer - Conversation ID", []),
        new("Npc Room Target", []),
        new("Npc Action", []),
        new("Npc Talk Target", []),
        new("Npc Talk About", []),
        new("Period - Starting", []),
        new("Period - Ending", []),
        new("Love Points", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Like Points", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Dislike Points", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Hate Points", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Float to Int", [Kind.Float]),
        new("Get Card Storage Int", [
            Kind.Integer,
            Kind.String,
            Kind.Integer
        ]),
        new("Virtue", [Kind.Integer]),
        new("Personality", [Kind.Integer]),
        new("Voice Pitch", [Kind.Integer]),
        new("Club", [Kind.Integer]),
        new("Club Value", [Kind.Integer]),
        new("Club Rank", [Kind.Integer]),
        new("Intelligence", [Kind.Integer]),
        new("Intelligence Value", [Kind.Integer]),
        new("Intelligence Rank", [Kind.Integer]),
        new("Strength", [Kind.Integer]),
        new("Strength Value", [Kind.Integer]),
        new("Strength Rank", [Kind.Integer]),
        new("Sociability", [Kind.Integer]),
        new("Partner Count", [Kind.Integer]),
        new("Npc Original Response Chance", []),
        new("Npc Current Response Chance", []),
        new("Sex Orientation", [Kind.Integer]),
        new("String Length", [Kind.String]),
        new("First Index Of", [
            Kind.String,
            Kind.String
        ]),
        new("String to Int", [Kind.String]),
        new("First Index Of Starting At", [
            Kind.String,
            Kind.String,
            Kind.Integer
        ]),
        new("Gender", [Kind.Integer]),
        new("Days Passed", []),
        new("Current Day", []),
        new("Current Period", []),
        new("Pregnancy Risk", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Current Style", [Kind.Integer]),
        new("State", []),
        new("Actor", [Kind.Integer]),
        new("NPC Response", []),
        new("Player Character", []),
        new("Find Seat", [Kind.String]),
        new("Reject Count", [Kind.Integer]),
        new("Win Count", [Kind.Integer]),
        new("Victory Count", [Kind.Integer]),
        new("Skip Count", [Kind.Integer]),
        new("PC Original Response", []),
        new("Conversation ID", []),
        new("Event ID", []),
        new("Find Style", [
            Kind.Integer,
            Kind.String
        ]),
        new("Get Mood Strength", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Get Strongest Mood", [Kind.Integer]),
        new("Get H compatibility", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Get NPC Status", [Kind.Integer]),
        new("Answer Action", []),
        new("Is Answering", []),
        new("Cum Stat - Vaginal", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Cum Stat - Anal", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Cum Stat - Oral", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Cum Stat - Total Vaginal", [Kind.Integer]),
        new("Cum Stat - Total Anal", [Kind.Integer]),
        new("Cum Stat - Total Oral", [Kind.Integer]),
        new("Cum Stat - All", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Cum Stat - Total All", [Kind.Integer]),
        new("Climax Stat - Single", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Climax Stat - Total Single", [Kind.Integer]),
        new("Climax Stat - Simultaneous", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Climax Stat - Total Simultaneous", [Kind.Integer]),
        new("H Stat - Condoms Used", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("H Stat - Total Condoms Used", [Kind.Integer]),
        new("H Stat - Vaginal", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("H Stat - Total Vaginal", [Kind.Integer]),
        new("H Stat - Anal", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("H Stat - Total Anal", [Kind.Integer]),
        new("H Stat - All", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("H Stat - Total All", [Kind.Integer]),
        new("Cum Stat - Risky", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Cum Stat - Total Risky", [Kind.Integer]),
        new("Locked state", [Kind.Integer]),
        new("FapState", [Kind.Integer]),
        new("Cherry Status", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Line", []),
        new("Current Room", [Kind.Integer]),
        new("Get PC TalkAbout", []),
        new("INVALID", []),
        new("Npc Original Response", []),
        new("Npc Current Response", []),
        new("Key pressed", []),
        new("Get Target", [Kind.Integer]),
        new("Current Conversation", [Kind.Integer]),
        new("H Position", []),
        new("Get Height", [Kind.Integer]),
        new("Active actor", []),
        new("Passive actor", []),
        new("PC Effective Response", []),
        new("Npc Effective Response Chance", []),
        new("Get Figure", [Kind.Integer]),
        new("Get Opinion", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Get Breast Size", [Kind.Integer]),
        new("Get Decals", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Action About Room", [Kind.Integer]),
        new("Fighting Stance", [Kind.Integer]),
        new("Dominant actor", []),
        new("Submissive actor", []),
        new("Get Stamina", [Kind.Integer]),
        new("Get Period Timer", []),
        new("Get Class Storage Int", [
            Kind.String,
            Kind.Integer
        ]),
        new("Get PC Target", []),
        new("Virtue Modifier", [
            Kind.Integer,
            Kind.String
        ]),
        new("Real Virtue", [Kind.Integer]),
        new("Sociability Modifier", [
            Kind.Integer,
            Kind.String
        ]),
        new("Real Sociability", [Kind.Integer]),
        new("Intelligence Modifier", [
            Kind.Integer,
            Kind.String
        ]),
        new("Real Intelligence Value", [Kind.Integer]),
        new("Strength Modifier", [
            Kind.Integer,
            Kind.String
        ]),
        new("Real Strength Value", [Kind.Integer]),
        new("Club Modifier", [
            Kind.Integer,
            Kind.String
        ]),
        new("Real Club Value", [Kind.Integer]),
        new("Get LocationTarget", [Kind.Integer]),
        new("Npc Strong Response Modifier", []),
        new("Npc Absolute Response Modifier", []),
        new("Get PC Room Target", []),
        new("Trait Modifier", [
            Kind.Integer,
            Kind.Integer,
            Kind.String
        ]),
        new("Unbount Trait Value", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Get Current Outfit", [Kind.Integer]),
        new("Get lover days", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Get Sports Exam Grade", [Kind.Integer]),
        new("Get Academic Exam Grade", [Kind.Integer]),
        new("Get Club Exam Grade", [Kind.Integer]),
        new("Sexual Partner Count", [Kind.Integer]),
        new("Club Type", [Kind.Integer]),
        new("Get Love", []),
        new("Get Like", []),
        new("Get Dislike", []),
        new("Get Hate", []),
        new("Relationship Points Changed Towards", []),
        new("Get Delayed Event's Period", []),
        new("Call LUA Function", [Kind.String]),
        new("Get Skirt State", [Kind.Integer])
    ];

    private static readonly Signature[] booleans =
    [
        new("Constant", []),
        new("Variable", []),
        new("Enumeration", []),
        new("Logical And", [
            Kind.Boolean,
            Kind.Boolean
        ]),
        new("Logical Or", [
            Kind.Boolean,
            Kind.Boolean
        ]),
        new("Greater Than", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Greater Than or Equal", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Equal", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Less Than or Equal", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Less Than", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Not", [Kind.Boolean]),
        new("String - Equal", [
            Kind.String,
            Kind.String
        ]),
        new("Not Equal", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Npc Original Response Success", []),
        new("Npc Normal Response Success", []),
        new("Is Seat Filled", [Kind.Integer]),
        new("Is Lover", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Greater Than", [
            Kind.Float,
            Kind.Float
        ]),
        new("Greater Than or Equal", [
            Kind.Float,
            Kind.Float
        ]),
        new("Equal", [
            Kind.Float,
            Kind.Float
        ]),
        new("Less Than or Equal", [
            Kind.Float,
            Kind.Float
        ]),
        new("Less Than", [
            Kind.Float,
            Kind.Float
        ]),
        new("Not Equal", [
            Kind.Float,
            Kind.Float
        ]),
        new("Get Card Storage Bool", [
            Kind.Integer,
            Kind.String,
            Kind.Boolean
        ]),
        new("Trait", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Check Interruption Action", [Kind.Integer]),
        new("Check Minna Action", [Kind.Integer]),
        new("Check Force Action", [Kind.Integer]),
        new("Check Sex Action", [Kind.Integer]),
        new("Check NoPrompt Action", [Kind.Integer]),
        new("Check Game Over Action", [Kind.Integer]),
        new("Check No Target Action", [Kind.Integer]),
        new("Roll Float", [Kind.Float]),
        new("Roll Int", [Kind.Integer]),
        new("Sex Experience: Vaginal", [Kind.Integer]),
        new("Sex Experience: Anal", [Kind.Integer]),
        new("Has Lovers", [Kind.Integer]),
        new("Get Auto-PC", []),
        new("Get Cum", [Kind.Integer]),
        new("Get Tears", [Kind.Integer]),
        new("Get Highlight", [Kind.Integer]),
        new("Get Glasses", [Kind.Integer]),
        new("Pose exists", [Kind.String]),
        new("Npc Effective Response Success", []),
        new("Get H Preference", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Get Class Storage Bool", [
            Kind.String,
            Kind.Boolean
        ]),
        new("Check Skip Action", [Kind.Integer]),
        new("Check Private Room", [Kind.Integer]),
        new("Has Date With", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Promised a Lewd Reward To", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Get Delayed Event Required", []),
        new("Call LUA Function", [Kind.String]),
        new("Get Condom-Override", []),
        new("Get Condom-Value", [])
    ];

    private static readonly Signature[] floats =
    [
        new("Constant", []),
        new("Variable", []),
        new("Enumeration", []),
        new("Random Float", [
            Kind.Float,
            Kind.Float
        ]),
        new("+", [
            Kind.Float,
            Kind.Float
        ]),
        new("-", [
            Kind.Float,
            Kind.Float
        ]),
        new("/", [
            Kind.Float,
            Kind.Float
        ]),
        new("*", [
            Kind.Float,
            Kind.Float
        ]),
        new("Int to Float", [Kind.Integer]),
        new("Get Card Storage Float", [
            Kind.Integer,
            Kind.String,
            Kind.Float
        ]),
        new("String to Float", [Kind.String]),
        new("Sex Orientation Multiplier", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Get Class Storage Float", [
            Kind.String,
            Kind.Float
        ]),
        new("Like Orientation Multiplier", [
            Kind.Integer,
            Kind.Integer
        ]),
        new("Call LUA Function", [Kind.String])
    ];

    private static readonly Signature[] strings =
    [
        new("Constant", []),
        new("Variable", []),
        new("Enumeration", []),
        new("Substring", [
            Kind.String,
            Kind.Integer,
            Kind.Integer
        ]),
        new("Last Name", [Kind.Integer]),
        new("First Name", [Kind.Integer]),
        new("Get Card Storage String", [
            Kind.Integer,
            Kind.String,
            Kind.String
        ]),
        new("+", [
            Kind.String,
            Kind.String
        ]),
        new("Int to String", [Kind.Integer]),
        new("Float to String", [Kind.Float]),
        new("Bool to String", [Kind.Boolean]),
        new("Description", [Kind.Integer]),
        new("Replace substring", [
            Kind.Integer,
            Kind.Integer,
            Kind.Integer,
            Kind.String
        ]),
        new("Last Sex Partner", [Kind.Integer]),
        new("First Sex Partner", [Kind.Integer]),
        new("First Anal Partner", [Kind.Integer]),
        new("Item - Lover's", [Kind.Integer]),
        new("Item - Friend's", [Kind.Integer]),
        new("Item - Sexual", [Kind.Integer]),
        new("Full Name", [Kind.Integer]),
        new("LUA Add Parameter", [
            Kind.String,
            Kind.String
        ]),
        new("Get Class Storage String", [
            Kind.String,
            Kind.String
        ]),
        new("Get Delayed Event Label", []),
        new("Get comma separated value by index", [
            Kind.String,
            Kind.Integer,
            Kind.String
        ]),
        new("Call LUA Function", [Kind.String])
    ];

    private static readonly Signature[] events =
    [
        new("Clothes Changed", []),
        new("Card Initialized", []),
        new("Card Destroyed", []),
        new("Hi Poly Model Initialized", []),
        new("Hi Poly Model Loaded", []),
        new("Card Added to Class", []),
        new("A Period Ends", []),
        new("Npc Answers in a Conversation", []),
        new("Npc Starts Walking to a Room", []),
        new("Npc Wants to do something with no Target", []),
        new("Npc Wants to Talk With Someone", []),
        new("Npc Wants to Talk With Someone About Someone", []),
        new("PC conversation state updated", []),
        new("Pc Answers in a Conversation", []),
        new("PC conversation line updated", []),
        new("Card Changes Room", []),
        new("Key Press", []),
        new("H Position Change", []),
        new("After PC Response", []),
        new("After NPC Response", []),
        new("HI Poly Despawn", []),
        new("H End", []),
        new("H Start", []),
        new("Card Expelled", []),
        new("Conversation End", []),
        new("Relationship Points Changed", []),
        new("Delayed Execution", [])
    ];

    internal static string? OriginalEngineReason(AauOperationKey operation)
    {
        return operation switch
        {
            (AauOperationKind.Expression, Kind.String, (int)AauStringOpcode.StringReplace) => "Replace substring declares an integer and dereferences it as a native string pointer.",
            _ => null
        };
    }

    internal static Kind[]? Parameters(AauOperationKey operation) => Find(operation)?.Parameters;

    internal static string Name(AauOperationKey operation) => Find(operation)?.Name ?? operation.ToString();

    internal static Kind ResultType(AauExpression expression) =>
        // The integer table's OriginalResponse row declares a Boolean result.
        expression.Type == Kind.Integer && expression.Id == (int)AauIntegerOpcode.GetNpcResponseOriginalAnswer ? Kind.Boolean : expression.Type;

    private static Signature? Find(AauOperationKey operation)
    {
        Signature[] rows = Table(operation.Kind, operation.Type);

        return operation.Id >= 1 && operation.Id <= rows.Length ? rows[operation.Id - 1] : null;
    }

    private static Signature[] Table(AauOperationKind kind, AauValueKind type)
    {
        return (kind, type) switch
        {
            (AauOperationKind.Event, Kind.Invalid) => events,
            (AauOperationKind.Action, Kind.Invalid) => actions,
            (AauOperationKind.Expression, Kind.Integer) => integers,
            (AauOperationKind.Expression, Kind.Boolean) => booleans,
            (AauOperationKind.Expression, Kind.Float) => floats,
            (AauOperationKind.Expression, Kind.String) => strings,
            _ => []
        };
    }

    private sealed record Signature(string Name, AauValueKind[] Parameters);
}