using System.Collections.Generic;

namespace BetterGenshinImpact.GameTask.AutoTrackPath.Model;

public class GiWorldScene
{
    /// <summary>
    /// Map name
    /// MapTypes
    /// </summary>
    public string MapName { get; set; } = string.Empty;

    /// <summary>
    /// Scene ID
    /// </summary>
    public int SceneId { get; set; }

    /// <summary>
    /// scene description
    /// </summary>
    public string Description { get; set; } = string.Empty;
    
    /// <summary>
    /// A collection of coordinate points in the scene
    /// </summary>
    public List<GiTpPosition> Points { get; set; } = new();
}