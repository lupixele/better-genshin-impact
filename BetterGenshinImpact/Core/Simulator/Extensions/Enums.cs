using System;
using System.Collections.Generic;
using System.Text;

namespace BetterGenshinImpact.Core.Simulator.Extensions;

/// <summary>
/// Analog key type
/// </summary>
public enum KeyType
{

    /// <summary>
    /// Click key (KeyPress)
    /// </summary>
    KeyPress,

    /// <summary>
    /// Hold down the key (KeyDown)
    /// </summary>
    KeyDown,

    /// <summary>
    /// Release the key (KeyUp)
    /// </summary>
    KeyUp,

    /// <summary>
    /// Press and hold for 1s
    /// </summary>
    Hold,

}

/// <summary>
/// Genshin Impact button actions
/// </summary>
public enum GIActions
{
    /// <summary>
    /// Move Forward
    /// </summary>
    MoveForward,

    /// <summary>
    /// Move Backward
    /// </summary>
    MoveBackward,

    /// <summary>
    /// Move Left
    /// </summary>
    MoveLeft,

    /// <summary>
    /// Move Right
    /// </summary>
    MoveRight,

    /// <summary>
    /// Switch Walk/Run; Move Down in Certain Modes
    /// </summary>
    SwitchToWalkOrRun,

    /// <summary>
    /// Normal Attack
    /// </summary>
    NormalAttack,

    /// <summary>
    /// Elemental Skill
    /// </summary>
    ElementalSkill,

    /// <summary>
    /// Elemental Burst
    /// </summary>
    ElementalBurst,

    /// <summary>
    /// Sprint (Keyboard)
    /// </summary>
    SprintKeyboard,

    /// <summary>
    /// Sprint (Mouse)
    /// </summary>
    SprintMouse,

    /// <summary>
    /// Switch Aiming Mode
    /// </summary>
    SwitchAimingMode,

    /// <summary>
    /// Jump; Move Up in Certain Modes
    /// </summary>
    Jump,

    /// <summary>
    /// Drop
    /// </summary>
    Drop,

    /// <summary>
    /// Pick Up/Interact (Auto Pickup is managed by the AutoPick module)
    /// </summary>
    PickUpOrInteract,

    /// <summary>
    /// Quick-use Gadget
    /// </summary>
    QuickUseGadget,

    /// <summary>
    /// Interaction in Certain Modes
    /// </summary>
    InteractionInSomeMode,

    /// <summary>
    /// Start Quest Tracking
    /// </summary>
    QuestNavigation,

    /// <summary>
    /// Abandon Challenge
    /// </summary>
    AbandonChallenge,

    /// <summary>
    /// Switch Party Member 1
    /// </summary>
    SwitchMember1,

    /// <summary>
    /// Switch Party Member 2
    /// </summary>
    SwitchMember2,

    /// <summary>
    /// Switch Party Member 3
    /// </summary>
    SwitchMember3,

    /// <summary>
    /// Switch Party Member 4
    /// </summary>
    SwitchMember4,

    /// <summary>
    /// Switch Party Member 5
    /// </summary>
    SwitchMember5,

    /// <summary>
    /// Open Shortcut Wheel
    /// </summary>
    ShortcutWheel,

    /// <summary>
    /// Open Inventory
    /// </summary>
    OpenInventory,

    /// <summary>
    /// Open Character Screen
    /// </summary>
    OpenCharacterScreen,

    /// <summary>
    /// Open Map
    /// </summary>
    OpenMap,

    /// <summary>
    /// Open Paimon Menu
    /// </summary>
    OpenPaimonMenu,

    /// <summary>
    /// Open Adventurer's Handbook
    /// </summary>
    OpenAdventurerHandbook,

    /// <summary>
    /// Open Co-Op Screen
    /// </summary>
    OpenCoOpScreen,

    /// <summary>
    /// Open Wish Screen
    /// </summary>
    OpenWishScreen,

    /// <summary>
    /// Open Battle Pass Screen
    /// </summary>
    OpenBattlePassScreen,

    /// <summary>
    /// Open Events Menu
    /// </summary>
    OpenTheEventsMenu,

    /// <summary>
    /// Open Gameplay Systems (Cat's Tail Tavern in the Serenitea Pot)
    /// </summary>
    OpenTheSettingsMenu,

    /// <summary>
    /// Open Furnishing Screen (Serenitea Pot)
    /// </summary>
    OpenTheFurnishingScreen,

    /// <summary>
    /// Open Stellar Reunion (While Eligible)
    /// </summary>
    OpenStellarReunion,

    /// <summary>
    /// Toggle Quest Menu
    /// </summary>
    OpenQuestMenu,

    /// <summary>
    /// Open Notification Details
    /// </summary>
    OpenNotificationDetails,

    /// <summary>
    /// Open Chat Screen
    /// </summary>
    OpenChatScreen,

    /// <summary>
    /// Open Special Environment Information
    /// </summary>
    OpenSpecialEnvironmentInformation,

    /// <summary>
    /// View Tutorial Details
    /// </summary>
    CheckTutorialDetails,

    /// <summary>
    /// Hold to Open Elemental Sight
    /// </summary>
    ElementalSight,

    /// <summary>
    /// Show Cursor
    /// </summary>
    ShowCursor,

    /// <summary>
    /// Open Party Setup Screen
    /// </summary>
    OpenPartySetupScreen,

    /// <summary>
    /// Open Friends Screen
    /// </summary>
    OpenFriendsScreen,

    /// <summary>
    /// Hide Main UI
    /// </summary>
    HideUI,

}
