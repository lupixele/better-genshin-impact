using System.Text.Json.Serialization;

namespace BetterGenshinImpact.GameTask.AutoTrackPath.Model;

/// <summary>
/// Genshin Impact world coordinates
/// https://github.com/babalae/better-genshin-impact/issues/318
/// </summary>
public class GiWorldPosition
{
    /// <summary>
    /// The three coordinates x, y, and z represent longitudinal, height, and transverse directions respectively, using the actual coordinate system of Genshin Impact.
    /// Since this coordinate system is different from the general coordinate system, for the convenience of understanding, let these three values ​​​​be a, b, c
    ///     ▲
    ///     │a
    /// ◄───┼────
    ///   c │
    ///
    /// The scaling level of the values ​​is consistent with the scaling of the 1024 block coordinate system
    /// </summary>
    public decimal[] Position { get; set; } = new decimal[3];

    public double X => (double)Position[2]; // c
    public double Y => (double)Position[0]; // a
}

public class GiTpPosition: GiWorldPosition
{
    /// <summary>
    /// Basic properties
    /// </summary>
    public required string Id { get; set; } // tp id
    public string? Name { get; set; } // tp name
    public string? Type { get; set; } // tp type
    public string? Country { get; set; }  // Country
    
    [JsonIgnore]
    public string[] Areas { get; set; } = []; // area
    [JsonIgnore]
    public string[] Rewards { get; set; } = [];
    [JsonIgnore]
    public string Level1Area => Areas[0]; // First level area
    // The actual coordinates transmitted
    public decimal[] TranPosition { get; set; } = new decimal[3];
    public double TranX => (double)TranPosition[2];
    public double TranY => (double)TranPosition[0];
    
}
