using SQLite;

namespace HoliestFluffiness;

// What one of our characters has given one other person. Key is "giver>target" from the first time and stays that way
// when they rename, only Target follows. The counts and their content id come from the base
[Table("emotes_given")]
public class EmoteGivenRecord : EmoteCountRecord
{
    [Indexed, Column("giver")]
    public string Giver { get; set; } = "";

    // Name@World, or just the name for an NPC. Yes, you can pat those
    [Column("target")]
    public string Target { get; set; } = "";

    public static string KeyOf(string giver, string target) => $"{giver}>{target}";
}
