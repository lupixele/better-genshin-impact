using System.Collections.Generic;
using System.Linq;
using BetterGenshinImpact.GameTask.AutoFight.Config;

namespace BetterGenshinImpact.Model;

public class ConditionDefinition
{
    public string? Subject { get; set; } // option body

    public string? Description { get; set; } // Option description

    // Predicate options
    public List<string> PredicateOptions { get; set; } = ["Include"];

    public IEnumerable<string>? ObjectOptions { get; set; } // Object options

    public List<string>? ResultOptions { get; set; } // Result Options Use textbox if empty
}

// Condition definition
public class ConditionDefinitions
{
    public static Dictionary<string, ConditionDefinition> Definitions { get; set; } = new()
    {
        {
            "Collection", new ConditionDefinition
            {
                Subject = "Collection",
                Description = "The team name used when tracking this collection on the map. The team name is the team name text you set manually in the game. It is recommended to check all and configure a team of characters with shields and increased health.",
                ObjectOptions = new List<string> { "all",
                    "Wanxiang stone",
                    "The source of first revelation",
                    "Jie Bolian",
                    "cabbage",
                    "Dudulian",
                    "Holy Gold Bug",
                    "violet melon",
                    "cecilia",
                    "Dunduntao",
                    "night park stone",
                    "Tianyuncaoshi",
                    "sub-detection unit",
                    "Little lamp grass",
                    "Patti Saran",
                    "dim stars",
                    "Amangosteen",
                    "mourning flower",
                    "Mu Feng Mushroom",
                    "Sunset fruit",
                    "star snail",
                    "Star Silver Ore",
                    "crystallized bone marrow",
                    "Moon Lotus",
                    "pinecone",
                    "Matsutake",
                    "Soft light bell",
                    "Tree King Holy Mushroom",
                    "raspberry",
                    "dates",
                    "crystal block",
                    "Shen Yuxian Ming",
                    "Shazhi pupa",
                    "Bubble Orange",
                    "Langmo feather gills",
                    "Ganoderma lucidum",
                    "seaweed",
                    "sea ​​dew flower",
                    "pure heart",
                    "clear water jade",
                    "Lake lily of the valley",
                    "crystal stone",
                    "Zhuo Zhuo Cai Ju",
                    "Zhuo Zhuo Cai Ju",
                    "coral pearls",
                    "Glazed Lily",
                    "glass bag",
                    "sweet flower",
                    "Electric crystal",
                    "white radish",
                    "piece of tinplate",
                    "stone amber",
                    "mystery meat",
                    "bamboo shoots",
                    "amethyst block",
                    "Jueyunjiaojiao",
                    "Scarlet Sakura Hydrangea",
                    "Flesh dragon palm",
                    "carrot",
                    "Cangjingsnail",
                    "bitter seed",
                    "moss grass",
                    "Lotus pod",
                    "Crystallization",
                    "Fallberry",
                    "dandelion",
                    "Mint",
                    "mushroom",
                    "iridescent rose",
                    "Dendrobium",
                    "Chi Nian Guo",
                    "snapdragon",
                    "Geckocarp",
                    "iron block",
                    "neon flowers",
                    "Green Honey Berry",
                    "Sumeru Rose",
                    "Windmill Daisy",
                    "Spicy fruit",
                    "ponytail",
                    "Ghost Douchong",
                    "Magic crystal block",
                    "bird eggs",
                    "Mingcao" },
            }
        },
        {
            "Action", new ConditionDefinition
            {
                Subject = "Action",
                Description = "The team name used when the route contains special actions has a higher priority than the collection item configuration. The team name is the team name text you set manually in the game. In the team, there must be roles related to the action. The program will automatically identify and use the corresponding role to perform the action. See the documentation for details.",
                ObjectOptions = new List<string> { "Collection of Nasida", "Water element collection", "Thunder element collection", "Wind element collection", "Fire element collection" },
            }
        },
        {
            "Role in the team", new ConditionDefinition
            {
                Subject = "Role in the team",
                Description = "When there is a role configured in the team, the role will execute the strategy cyclically. When configuring multiple roles, priority is from left to right. See the documentation for the behavior generated by specific strategies.",
                ObjectOptions = DefaultAutoFightConfig.CombatAvatarNames,
                ResultOptions = AvatarResultList
            }
        },
    };

    public static List<string> PartySubjects { get; } = ["Collection", "Action"];

    public static List<string> AvatarSubjects { get; } = ["Role in the team"];

    public static List<string> AvatarResultList { get; } = ["loop short E", "Loop length E", "as main walking character"];

    public static Dictionary<string, string> ActionCnDic { get; } = new()
    {
        { "nahida_collect", "Collection of Nasida" },
        { "hydro_collect", "Water element collection" },
        { "electro_collect", "Thunder element collection" },
        { "anemo_collect", "Wind element collection" },
        { "pyro_collect", "Fire element collection" },
    };
}
