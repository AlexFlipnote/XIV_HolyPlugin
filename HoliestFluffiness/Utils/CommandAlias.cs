using System;
using System.Collections.Generic;

namespace HoliestFluffiness;

// Saved in the config, so property names are here to stay
[Serializable]
public class CommandAlias
{
    public string       Name     { get; set; } = "";
    public List<string> Commands { get; set; } = [];
    public bool         Enabled  { get; set; } = true;
}
