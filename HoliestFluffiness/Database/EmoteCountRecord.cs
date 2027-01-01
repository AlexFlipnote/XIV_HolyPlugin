using SQLite;

namespace HoliestFluffiness;

// Lifetime pats, dotes and hugs received. Its own table, as the login snapshot replaces whole character rows
[Table("emote_counts")]
public class EmoteCountRecord
{
    [PrimaryKey, Column("key")]
    public string Key { get; set; } = "";

    [Column("pats")]
    public int Pats { get; set; }

    [Column("dotes")]
    public int Dotes { get; set; }

    [Column("hugs")]
    public int Hugs { get; set; }

    // For saving on another thread while this one keeps counting
    public EmoteCountRecord Copy() => (EmoteCountRecord)MemberwiseClone();
}
