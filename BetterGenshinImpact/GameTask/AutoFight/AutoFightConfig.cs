using CommunityToolkit.Mvvm.ComponentModel;
using System;

namespace BetterGenshinImpact.GameTask.AutoFight;





/// <summary>
/// Automatic combat configuration
/// </summary>
[Serializable]
public partial class AutoFightConfig : ObservableObject
{
    [ObservableProperty] private string _strategyName = "Automatic selection based on team";

    /// <summary>
    /// Separate by commas to force the team role to be specified
    /// </summary>
    [ObservableProperty] private string _teamNames = "";

    /// <summary>
    /// Detection battle is over
    /// </summary>
    [ObservableProperty]
    private bool _fightFinishDetectEnabled = true;
    /// <summary>
    /// Optimize Casters by Skill CD
    /// According to the person or person and cd, it is decided to skip this person's move when the person's elemental combat skill cd is not over to optimize the combat process. You can fill in the person's name or the number of the person's name (separated by commas).
    /// Multiple types are separated by semicolons, for example: Baizhu; Zhongli, 12;. If the person's name is used, the built-in cd is used to check. If it is a person's name and a number, the number is treated as a move cd (seconds).
    /// </summary>
    [ObservableProperty] private string _actionSchedulerByCd = "";
    /// <summary>
    /// Only pick up drops from elites
    /// Closed: Close function
    /// AllowAutoPickupForNonElite: Non-elites are allowed to automatically pick up: items that fall under their feet during combat can be automatically picked up, but Wanyu pickup and pickup configuration logic will not be executed.
    /// DisableAutoPickupForNonElite: Disable pickup for non-elites: items that fall to your feet during combat will not be picked up automatically.
    /// </summary>
    [ObservableProperty] private string _onlyPickEliteDropsMode = "Closed";
    [Serializable]
    public partial class FightFinishDetectConfig : ObservableObject
    {
        /// <summary>
        /// Quick end-of-combat check (off by default): After completing a round of actions, if the conditions are met, an end-of-combat check is triggered.
        /// </summary>
        [ObservableProperty]
        private bool _fastCheckEnabled = false;
        
        /// <summary>
        /// Rotate to Find Enemies
        /// </summary>
        [ObservableProperty]
        private bool _rotateFindEnemyEnabled = false;
        
        /// <summary>
        /// Fast combat-end check parameters. A number (seconds) triggers a check if that time has passed since the last one; a character name triggers after that character's action. Separate multiple items with semicolons, e.g. 5 or 5;Baizhu;
        /// </summary>
        [ObservableProperty]
        private string _fastCheckParams = "";
        
        /// <summary>
        /// Perform the end-of-combat check after cutting someone: Adjust the timing of triggering the end-of-combat check to after cutting someone, so there is no need to wait for the previous action to pan back. Currently, it only takes effect under the JSON policy.
        /// </summary>
        [ObservableProperty]
        private bool _checkAfterSwitchAvatar = false;
        
        /// <summary>
        /// When triggering the end-of-combat check, wait for the delay to ensure that the character's backswing ends. You can also specify a delay for the character individually, in a format such as 0.4 or 0.4; Zhongli, 1.5
        /// </summary>
        [ObservableProperty]
        private string _checkEndDelay = "0.4;Zhongli,1.4;";

        /// <summary>
        /// Delay after switching parties before checking screen color blocks. Default: 0.45s. Increase it if combat cannot end (e.g. 0.75). Do not set it so high that the party setup screen actually opens.
        /// </summary>
        [ObservableProperty]
        private string _beforeDetectDelay = "0.4";
        
        /// <summary>
        /// The rotation factor used to rotate to find the enemy's position. The default is 12 (range 1-13). The larger the rotation, the faster it will be.
        /// </summary>
        [ObservableProperty]
        private int _rotaryFactor = 12;
        
        /// <summary>
        /// Whether it is the first time to inspect and face the enemy.
        /// </summary>
        [ObservableProperty]
        private bool _isFirstCheck = false;
        
        /// <summary>
        /// Is there an element to check before the battle is over?
        /// </summary>
        [ObservableProperty]
        private bool _checkBeforeBurst = false;

        /// <summary>
        /// Skip end-of-combat check when enemy is visible: Skip end-of-combat check when enemy health bar is detected. Mutually exclusive with spinning to find enemy locations.
        /// </summary>
        [ObservableProperty]
        private bool _skipFightEndCheckWhenEnemyVisible = false;

        /// <summary>
        /// Block the battle end check for a period of time after the start of the battle (seconds): the default is 0 and does not block; when it is greater than 0, the battle end check within this time after the start of the battle is directly regarded as the battle is not over.
        /// </summary>
        [ObservableProperty]
        private double _blockCheckBeforeBattleSeconds = 0;

        /// <summary>
        /// Paimon auxiliary detection: After pressing L, when Paimon's avatar is visible, the battle end detection will jump out in advance.
        /// </summary>
        [ObservableProperty]
        private bool _paimonEndCheckEnabled = false;

        /// <summary>
        /// Paimon auxiliary detection delay (seconds), the default is 0.2 seconds
        /// </summary>
        [ObservableProperty]
        private double _paimonEndCheckDelay = 0.2;

        /// <summary>
        /// Mutually exclusive with "Skip combat end check when enemy is visible": turn off skip check when turning on rotation to find enemies,
        /// Avoid skipping branches and not clearing the spin count, causing the battle to end by mistake.
        /// </summary>
        partial void OnRotateFindEnemyEnabledChanged(bool value)
        {
            if (value) SkipFightEndCheckWhenEnemyVisible = false;
        }

        /// <summary>
        /// Mutually exclusive with "Rotate to find enemy location": turn off Rotate to find enemy when skipping end-of-combat check is enabled.
        /// </summary>
        partial void OnSkipFightEndCheckWhenEnemyVisibleChanged(bool value)
        {
            if (value) RotateFindEnemyEnabled = false;
        }
    }
    /// <summary>
    /// Configuration related to the end of the battle
    /// </summary>   
    [ObservableProperty]
    private FightFinishDetectConfig _finishDetectConfig = new();
    
    /// <summary>
    /// After the battle, the light beam scans for dropped objects.
    /// </summary>
    [ObservableProperty]
    private bool _pickDropsAfterFightEnabled = true;

    /// <summary>
    /// The number of seconds for the light beam to scan for dropped items after the battle ends.
    /// </summary>
    [ObservableProperty]
    private int _pickDropsAfterFightSeconds = 15;

    /// <summary>
    /// The threshold for picking up the number of battles. When the number of battles is less than a certain number, the battle will end. Picking up dropped objects and picking up after Wanye has been picked up will not be triggered. It will only take effect when it is not less than 2.
    /// </summary>
    [ObservableProperty]
    private int? _battleThresholdForLoot;

    /// <summary>
    /// After the battle, if Maplehara Manyo exists, use this character to pick up materials.
    /// </summary>
    [ObservableProperty]
    private bool _kazuhaPickupEnabled = true;
    
    [ObservableProperty]
    private bool _qinDoublePickUp = false;
    
    [ObservableProperty]
    private string _guardianAvatar = string.Empty;
    
    [ObservableProperty]
    private bool _guardianCombatSkip = false;
    
    [ObservableProperty]
    private bool _guardianAvatarHold = false;
    
    [ObservableProperty]
    private bool _burstEnabled = false;
    
    /// <summary>
    /// After the battle, if there is no Wanyo, switch to the team where Wanyo exists (based on the situation where Wanyo pickup is turned on)
    /// </summary>
    [ObservableProperty]
    private string _kazuhaPartyName = "";
    
    [ObservableProperty]
    private bool _swimmingEnabled = true;

    /// <summary>
    /// Determine whether to perform post-battle pickup based on experience value (pick up only when the experience value icon of elite monsters is detected)
    /// </summary>
    [ObservableProperty]
    private bool _expBasedPickupEnabled = false;

    /// <summary>
    /// Combat timeout in seconds
    /// </summary>
    [ObservableProperty]
    private int _timeout = 120;

    /// <summary>
    /// Continuously look for the enemy during combat: Continue to try to face the enemy during combat when circumstances permit.
    /// </summary>
    [ObservableProperty]
    private bool _enableCombatTargeting = false;

    /// <summary>
    /// Unlock waiting time (seconds): When the enemy is invisible, wait for a certain period of time and then start spinning to search for the enemy.
    /// </summary>
    [ObservableProperty]
    private double _lockLostWaitTime = 0.5;

    /// <summary>
    /// Enemy Search Interval (ms)
    /// </summary>
    [ObservableProperty]
    private int _targetingDetectionInterval = 50;

    /// <summary>
    /// Damage Number Recognition Mode
    /// </summary>
    [ObservableProperty]
    private DamageNumberRecognitionMode _damageNumberRecognitionMode = DamageNumberRecognitionMode.Color;

    /// <summary>
    /// Draw the recognition result position: display the border of the recognition results such as health bars, damage numbers, etc. on the mask window
    /// </summary>
    [ObservableProperty]
    private bool _drawRecognitionResults = true;

}

/// <summary>
/// Damage Number Recognition Mode
/// </summary>
public enum DamageNumberRecognitionMode
{
    Disabled,
    Ocr,
    Color
}
