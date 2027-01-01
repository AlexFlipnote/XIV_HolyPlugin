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

    // Survives renames and world transfers, unlike the key. 0 when we don't know it
    [Column("content_id")]
    public long ContentId { get; set; }

    public void Add(EmoteCountRecord other)
    {
        Pats  += other.Pats;
        Dotes += other.Dotes;
        Hugs  += other.Hugs;
    }

    // For saving on another thread while this one keeps counting
    public EmoteCountRecord Copy() => (EmoteCountRecord)MemberwiseClone();
}
