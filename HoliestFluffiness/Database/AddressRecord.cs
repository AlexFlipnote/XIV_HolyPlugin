using System;
using SQLite;

namespace HoliestFluffiness;

// A saved housing plot that /ht can teleport to by name
[Table("addresses")]
public class AddressRecord
{
    [PrimaryKey, AutoIncrement, Column("id")]
    public int Id { get; set; }

    [Column("name")]
    public string Name { get; set; } = "";

    [Column("district")]
    public string District { get; set; } = "";

    [Column("ward")]
    public int Ward { get; set; }

    [Column("plot")]
    public int Plot { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; }

    [Ignore]
    public string Label => $"{District}, Ward {Ward}, Plot {Plot}";

    // What /li is handed; Lifestream fills in the current world
    [Ignore]
    public string LifestreamArgs => $"{District}, ward {Ward}, plot {Plot}";
}
