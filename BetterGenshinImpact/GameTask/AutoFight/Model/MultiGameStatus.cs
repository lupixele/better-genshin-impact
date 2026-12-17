using System;
using System.Threading;
using OpenCvSharp;

namespace BetterGenshinImpact.GameTask.AutoFight.Model;

public class MultiGameStatus
{
    /// <summary>
    /// Are you online?
    /// </summary>
    public bool IsInMultiGame { get; set; } = false;
    
    /// <summary>
    /// Are you the homeowner?
    /// If I am the homeowner
    /// 1 player online: control up to 4 characters
    /// 2-player online: control up to 2 characters
    /// 3-player online: control up to 2 characters
    /// 4-player online: control up to 1 character
    /// If I am not the homeowner
    /// 2-player online: control up to 2 characters
    /// 3-player online: control up to 1 character
    /// 4-player online: control up to 1 character
    /// </summary>
    public bool IsHost { get; set; } = false;
    
    /// <summary>
    /// Number of players, minimum 1 (myself)
    /// </summary>
    public int PlayerCount { get; set; } = 1;
    
    /// <summary>
    /// Maximum number of characters I can control
    /// </summary>
    public int MaxControlAvatarCount 
    {
        get
        {
            if (!IsInMultiGame)
            {
                return 4;
            }

            if (IsHost)
            {
                return PlayerCount switch
                {
                    1 => 4,
                    2 => 2,
                    3 => 2,
                    4 => 1,
                    _ => throw new ArgumentOutOfRangeException(nameof(PlayerCount), "When you are the host, the total number of people online is abnormal.")
                };
            }
            else
            {
                return PlayerCount switch
                {
                    2 => 2,
                    3 => 1,
                    4 => 1,
                    _ => throw new ArgumentOutOfRangeException(nameof(PlayerCount), "When entering someone else's world, the total number of people online is abnormal.")
                };
            }
        }
    }
}