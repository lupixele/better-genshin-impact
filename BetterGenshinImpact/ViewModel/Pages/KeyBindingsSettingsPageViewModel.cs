using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Model;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.ViewModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using BetterGenshinImpact.Core.Simulator.Extensions;
using BetterGenshinImpact.GameTask;
using Wpf.Ui.Controls;
using BetterGenshinImpact.Genshin.Settings;
using CommunityToolkit.Mvvm.Input;
using static Vanara.PInvoke.User32;

namespace BetterGenshinImpact.ViewModel.Pages;

public partial class KeyBindingsSettingsPageViewModel : ViewModel
{
    private readonly ILogger<KeyBindingsSettingsPageViewModel> _logger;

    /// <summary>
    /// Configuration file
    /// </summary>
    private readonly KeyBindingsConfig _config;
    private readonly GenshinStartConfig _genshinStartConfig;

    public sealed record GenshinRegistrySourceOption(GenshinRegistryType RegistryType, string DisplayName);

    public IReadOnlyList<GenshinRegistrySourceOption> RegistrySourceOptions { get; } =
    [
        new(GenshinRegistryType.Auto, "Automatic judgment"),
        new(GenshinRegistryType.Chinese, "China Server"),
        new(GenshinRegistryType.Global, "Global Server")
    ];

    [ObservableProperty]
    private GenshinRegistrySourceOption _selectedRegistrySource;

    [ObservableProperty]
    private ObservableCollection<KeyBindingSettingModel> _keyBindingSettingModels = [];

    public KeyBindingsSettingsPageViewModel(IConfigService configService, ILogger<KeyBindingsSettingsPageViewModel> logger)
    {
        _logger = logger;
        _selectedRegistrySource = RegistrySourceOptions[0];

        // Get the configuration file of this module
        var config = configService.Get();
        _config = config.KeyBindingsConfig;
        _genshinStartConfig = config.GenshinStartConfig;

        BuildKeyBindingsList();

        var list = GetAllNonDirectoryKeyBinding(KeyBindingSettingModels);
        foreach (var keyConfig in list)
        {
            keyConfig.PropertyChanged += (sender, e) =>
            {
                if (sender is KeyBindingSettingModel model)
                {
                    // Update configuration files using reflection
                    if (e.PropertyName == nameof(model.KeyValue))
                    {
                        Debug.WriteLine($"Key binding \'{model.ActionName}\' changed to {model.KeyValue}");

                        var pi = _config.GetType().GetProperty(model.ConfigPropertyName, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                        if (pi != null && pi.CanWrite)
                        {
                            pi.SetValue(_config, model.KeyValue, null);
                        }
                    }
                }
            };
        }
    }


    public static List<KeyBindingSettingModel> GetAllNonDirectoryKeyBinding(IEnumerable<KeyBindingSettingModel> modelList)
    {
        var list = new List<KeyBindingSettingModel>();
        foreach (var keyBindingSettingModel in modelList)
        {
            if (!keyBindingSettingModel.IsDirectory)
            {
                list.Add(keyBindingSettingModel);
            }

            list.AddRange(GetAllNonDirectoryChildren(keyBindingSettingModel));
        }

        return list;
    }

    public static List<KeyBindingSettingModel> GetAllNonDirectoryChildren(KeyBindingSettingModel model)
    {
        var result = new List<KeyBindingSettingModel>();

        if (model.Children.Count == 0)
        {
            return result;
        }

        foreach (var child in model.Children)
        {
            if (!child.IsDirectory)
            {
                result.Add(child);
            }

            // Recursive call to get non-directory objects in child nodes
            result.AddRange(GetAllNonDirectoryChildren(child));
        }

        return result;
    }

    /// <summary>
    /// Construct a list of key bindings
    /// </summary>
    private void BuildKeyBindingsList()
    {
        // action button
        var actionDirectory = new KeyBindingSettingModel("Action");

        // Menu button
        var menuDirectory = new KeyBindingSettingModel("menu");

        // Add a secondary menu for action buttons
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "Move Forward",
                    nameof(_config.MoveForward),
                    _config.MoveForward
                ));
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "Move Backward",
                    nameof(_config.MoveBackward),
                    _config.MoveBackward
                ));
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "Move Left",
                    nameof(_config.MoveLeft),
                    _config.MoveLeft
                ));
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "Move Right",
                    nameof(_config.MoveRight),
                    _config.MoveRight
                ));
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "切换走/跑；特定操作模式下向下移动",
                    nameof(_config.SwitchToWalkOrRun),
                    _config.SwitchToWalkOrRun
                ));
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "Normal Attack",
                    nameof(_config.NormalAttack),
                    _config.NormalAttack
                ));
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "Elemental Skill",
                    nameof(_config.ElementalSkill),
                    _config.ElementalSkill
                ));
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "Elemental Burst",
                    nameof(_config.ElementalBurst),
                    _config.ElementalBurst
                ));
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "Sprint (Keyboard)",
                    nameof(_config.SprintKeyboard),
                    _config.SprintKeyboard
                ));
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "Sprint (Mouse)",
                    nameof(_config.SprintMouse),
                    _config.SprintMouse
                ));
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "Switch Aiming Mode",
                    nameof(_config.SwitchAimingMode),
                    _config.SwitchAimingMode
                ));
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "Jump; Move Up in Certain Modes",
                    nameof(_config.Jump),
                    _config.Jump
                ));
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "Drop",
                    nameof(_config.Drop),
                    _config.Drop
                ));
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "拾取/交互（自动拾取由AutoPick模块管理）",
                    nameof(_config.PickUpOrInteract),
                    _config.PickUpOrInteract
                ));
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "Quick-use Gadget",
                    nameof(_config.QuickUseGadget),
                    _config.QuickUseGadget
                ));
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "Interaction in Certain Modes",
                    nameof(_config.InteractionInSomeMode),
                    _config.InteractionInSomeMode
                ));
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "Start Quest Tracking",
                    nameof(_config.QuestNavigation),
                    _config.QuestNavigation
                ));
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "Abandon Challenge",
                    nameof(_config.AbandonChallenge),
                    _config.AbandonChallenge
                ));
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "Switch Party Member 1",
                    nameof(_config.SwitchMember1),
                    _config.SwitchMember1
                ));
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "Switch Party Member 2",
                    nameof(_config.SwitchMember2),
                    _config.SwitchMember2
                ));
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "Switch Party Member 3",
                    nameof(_config.SwitchMember3),
                    _config.SwitchMember3
                ));
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "Switch Party Member 4",
                    nameof(_config.SwitchMember4),
                    _config.SwitchMember4
                ));
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "Switch Party Member 5",
                    nameof(_config.SwitchMember5),
                    _config.SwitchMember5
                ));
        actionDirectory.Children.Add(new KeyBindingSettingModel(
                    "Open Shortcut Wheel",
                    nameof(_config.ShortcutWheel),
                    _config.ShortcutWheel
                ));

        // Add secondary menu of menu button
        menuDirectory.Children.Add(new KeyBindingSettingModel(
                    "Open Inventory",
                    nameof(_config.OpenInventory),
                    _config.OpenInventory
                ));
        menuDirectory.Children.Add(new KeyBindingSettingModel(
                    "Open Character Screen",
                    nameof(_config.OpenCharacterScreen),
                    _config.OpenCharacterScreen
                ));
        menuDirectory.Children.Add(new KeyBindingSettingModel(
                    "Open Map",
                    nameof(_config.OpenMap),
                    _config.OpenMap
                ));
        menuDirectory.Children.Add(new KeyBindingSettingModel(
                    "Open Paimon Menu",
                    nameof(_config.OpenPaimonMenu),
                    _config.OpenPaimonMenu
                ));
        menuDirectory.Children.Add(new KeyBindingSettingModel(
                    "Open Adventurer's Handbook",
                    nameof(_config.OpenAdventurerHandbook),
                    _config.OpenAdventurerHandbook
                ));
        menuDirectory.Children.Add(new KeyBindingSettingModel(
                    "Open Co-Op Screen",
                    nameof(_config.OpenCoOpScreen),
                    _config.OpenCoOpScreen
                ));
        menuDirectory.Children.Add(new KeyBindingSettingModel(
                    "Open Wish Screen",
                    nameof(_config.OpenWishScreen),
                    _config.OpenWishScreen
                ));
        menuDirectory.Children.Add(new KeyBindingSettingModel(
                    "Open Battle Pass Screen",
                    nameof(_config.OpenBattlePassScreen),
                    _config.OpenBattlePassScreen
                ));
        menuDirectory.Children.Add(new KeyBindingSettingModel(
                    "Open Events Menu",
                    nameof(_config.OpenTheEventsMenu),
                    _config.OpenTheEventsMenu
                ));
        menuDirectory.Children.Add(new KeyBindingSettingModel(
                    "Open Gameplay Systems (Cat's Tail Tavern in the Serenitea Pot)",
                    nameof(_config.OpenTheSettingsMenu),
                    _config.OpenTheSettingsMenu
                ));
        menuDirectory.Children.Add(new KeyBindingSettingModel(
                    "Open Furnishing Screen (Serenitea Pot)",
                    nameof(_config.OpenTheFurnishingScreen),
                    _config.OpenTheFurnishingScreen
                ));
        menuDirectory.Children.Add(new KeyBindingSettingModel(
                    "Open Stellar Reunion (While Eligible)",
                    nameof(_config.OpenStellarReunion),
                    _config.OpenStellarReunion
                ));
        menuDirectory.Children.Add(new KeyBindingSettingModel(
                    "Toggle Quest Menu",
                    nameof(_config.OpenQuestMenu),
                    _config.OpenQuestMenu
                ));
        menuDirectory.Children.Add(new KeyBindingSettingModel(
                    "Open Notification Details",
                    nameof(_config.OpenNotificationDetails),
                    _config.OpenNotificationDetails
                ));
        menuDirectory.Children.Add(new KeyBindingSettingModel(
                    "Open Chat Screen",
                    nameof(_config.OpenChatScreen),
                    _config.OpenChatScreen
                ));
        menuDirectory.Children.Add(new KeyBindingSettingModel(
                    "Open Special Environment Information",
                    nameof(_config.OpenSpecialEnvironmentInformation),
                    _config.OpenSpecialEnvironmentInformation
                ));
        menuDirectory.Children.Add(new KeyBindingSettingModel(
                    "View Tutorial Details",
                    nameof(_config.CheckTutorialDetails),
                    _config.CheckTutorialDetails
                ));
        menuDirectory.Children.Add(new KeyBindingSettingModel(
                    "Hold to Open Elemental Sight",
                    nameof(_config.ElementalSight),
                    _config.ElementalSight
                ));
        menuDirectory.Children.Add(new KeyBindingSettingModel(
                    "Show Cursor",
                    nameof(_config.ShowCursor),
                    _config.ShowCursor
                ));
        menuDirectory.Children.Add(new KeyBindingSettingModel(
                    "Open Party Setup Screen",
                    nameof(_config.OpenPartySetupScreen),
                    _config.OpenPartySetupScreen
                ));
        menuDirectory.Children.Add(new KeyBindingSettingModel(
                    "Open Friends Screen",
                    nameof(_config.OpenFriendsScreen),
                    _config.OpenFriendsScreen
                ));
        menuDirectory.Children.Add(new KeyBindingSettingModel(
                    "Hide Main UI",
                    nameof(_config.HideUI),
                    _config.HideUI
                ));

        KeyBindingSettingModels.Add(actionDirectory);
        KeyBindingSettingModels.Add(menuDirectory);
    }

    /// <summary>
    /// Read keys from registry
    /// </summary>
    [RelayCommand]
    private void FetchFromRegistry()
    {
        // Read the registry
        SettingsContainer settings = new(SelectedRegistrySource.RegistryType, _genshinStartConfig.InstallPath);
        settings.FromReg();

        var keySetting = settings.OverrideController?.KeyboardMap?.ActionElementMap;
        if (keySetting != null)
        {
            foreach (var item in keySetting)
            {
                if (item.ElementIdentifierId is { } keyId)
                {
                    // Skip unrecognized keystrokes
                    if (keyId.ToName() == "Unknown" || keyId.ToName() == "None")
                    {
                        continue;
                    }
                    var key = KeyIdConverter.FromVK(keyId.ToVK());
                    switch (item.ActionId)
                    {
                        case ActionId.MoveForwardShow:
                            _config.MoveForward = key;
                            break;
                        case ActionId.MoveBackShow:
                            _config.MoveBackward = key;
                            break;
                        case ActionId.MoveLeftShow:
                            _config.MoveLeft = key;
                            break;
                        case ActionId.MoveRightShow:
                            _config.MoveRight = key;
                            break;
                        case ActionId.WalkRun:
                            _config.SwitchToWalkOrRun = key;
                            break;
                        case ActionId.Attack:
                            _config.NormalAttack = key;
                            break;
                        case ActionId.ElementalSkill:
                            _config.ElementalSkill = key;
                            break;
                        case ActionId.ElementalBurst:
                            _config.ElementalBurst = key;
                            break;
                        case ActionId.Sprint:
                            if (key >= KeyId.MouseLeftButton && key <= KeyId.MouseSideButton2)
                            {
                                _config.SprintMouse = key;
                            }
                            else
                            {
                                _config.SprintKeyboard = key;
                            }
                            break;
                        case ActionId.AimMode:
                            _config.SwitchAimingMode = key;
                            break;
                        case ActionId.Jump:
                            _config.Jump = key;
                            break;
                        case ActionId.CancelClimb:
                            _config.Drop = key;
                            break;
                        // TODO: Pickup & interaction may be incorrect
                        case ActionId.UseTalk:
                            _config.PickUpOrInteract = key;
                            break;
                        case ActionId.Gadget:
                            _config.QuickUseGadget = key;
                            break;
                        case ActionId.InteractionSomeModes:
                            _config.InteractionInSomeMode = key;
                            break;
                        case ActionId.Navigation:
                            _config.QuestNavigation = key;
                            break;
                        case ActionId.AbandonChallenge:
                            _config.AbandonChallenge = key;
                            break;
                        case ActionId.Char1:
                            _config.SwitchMember1 = key;
                            break;
                        case ActionId.Char2:
                            _config.SwitchMember2 = key;
                            break;
                        case ActionId.Char3:
                            _config.SwitchMember3 = key;
                            break;
                        case ActionId.Char4:
                            _config.SwitchMember4 = key;
                            break;
                        case ActionId.Char5:
                            _config.SwitchMember5 = key;
                            break;
                        case ActionId.QuickWheel:
                            _config.ShortcutWheel = key;
                            break;
                        case ActionId.Inventory:
                            _config.OpenInventory = key;
                            break;
                        case ActionId.CharacterList:
                            _config.OpenCharacterScreen = key;
                            break;
                        case ActionId.Map:
                            _config.OpenMap = key;
                            break;
                        // TODO: Paimon interface may be incorrect
                        case ActionId.MenuGamepad:
                            _config.OpenPaimonMenu = key;
                            break;
                        case ActionId.AdventurerHandbook:
                            _config.OpenAdventurerHandbook = key;
                            break;
                        case ActionId.CoOp:
                            _config.OpenCoOpScreen = key;
                            break;
                        case ActionId.Wish:
                            _config.OpenWishScreen = key;
                            break;
                        case ActionId.BattlePass:
                            _config.OpenBattlePassScreen = key;
                            break;
                        case ActionId.Events:
                            _config.OpenTheEventsMenu = key;
                            break;
                        case ActionId.PotTasks:
                            _config.OpenTheSettingsMenu = key;
                            break;
                        case ActionId.PotEdit:
                            _config.OpenTheFurnishingScreen = key;
                            break;
                        // TODO: Return of the Star has not been found
                        case ActionId.QuestList:
                            _config.OpenQuestMenu = key;
                            break;
                        case ActionId.NotificationDetails:
                            _config.OpenNotificationDetails = key;
                            break;
                        case ActionId.Chat:
                            _config.OpenChatScreen = key;
                            break;
                        case ActionId.EnvironmentInfo:
                            _config.OpenSpecialEnvironmentInformation = key;
                            break;
                        case ActionId.Tutorial:
                            _config.CheckTutorialDetails = key;
                            break;
                        case ActionId.ElementalSight:
                            _config.ElementalSight = key;
                            break;
                        case ActionId.ShowCursor:
                            _config.ShowCursor = key;
                            break;
                        case ActionId.PartySetup:
                            _config.OpenPartySetupScreen = key;
                            break;
                        case ActionId.Friends:
                            _config.OpenFriendsScreen = key;
                            break;
                         // TODO: Hide main interface not found
                        default:
                            break;
                    }
                }
            }

            // Reload key binding list
            KeyBindingSettingModels.Clear();
            BuildKeyBindingsList();
            var list = GetAllNonDirectoryKeyBinding(KeyBindingSettingModels);
            foreach (var keyConfig in list)
            {
                keyConfig.PropertyChanged += (sender, e) =>
                {
                    if (sender is KeyBindingSettingModel model)
                    {
                        // Update configuration files using reflection
                        if (e.PropertyName == nameof(model.KeyValue))
                        {
                            Debug.WriteLine($"Key binding \'{model.ActionName}\' changed to {model.KeyValue}");

                            var pi = _config.GetType().GetProperty(model.ConfigPropertyName, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                            if (pi != null && pi.CanWrite)
                            {
                                pi.SetValue(_config, model.KeyValue, null);
                            }
                        }
                    }
                };
            }
        }
    }
    
    
     /// <summary>
    /// Map the hard-coded keys in the script to actual keys according to the default key positions.
    /// </summary>
    /// <param name="source"></param>
    /// <returns></returns>
    public static VK MappingKey(VK source)
    {
        // Static methods that have no creator can pass configuration and temporarily read the configuration root (see section 5 of task-context-removal.md)
        if (BetterGenshinImpact.Service.ConfigService.Config!.KeyBindingsConfig.GlobalKeyMappingEnabled)
        {
            // NOTE: Basic attack, mouse sprint, elemental vision, perspective centering and Paimon menu do not support key changes and will not be mapped here.
            return source switch
            {
                VK.VK_W => GIActions.MoveForward.ToActionKey().ToVK(),
                VK.VK_S => GIActions.MoveBackward.ToActionKey().ToVK(),
                VK.VK_A => GIActions.MoveLeft.ToActionKey().ToVK(),
                VK.VK_D => GIActions.MoveRight.ToActionKey().ToVK(),
                VK.VK_LCONTROL => GIActions.SwitchToWalkOrRun.ToActionKey().ToVK(),
                VK.VK_E => GIActions.ElementalSkill.ToActionKey().ToVK(),
                VK.VK_Q => GIActions.ElementalBurst.ToActionKey().ToVK(),
                VK.VK_LSHIFT => GIActions.SprintKeyboard.ToActionKey().ToVK(),
                VK.VK_R => GIActions.SwitchAimingMode.ToActionKey().ToVK(),
                VK.VK_SPACE => GIActions.Jump.ToActionKey().ToVK(),
                VK.VK_X => GIActions.Drop.ToActionKey().ToVK(),
                VK.VK_F => GIActions.PickUpOrInteract.ToActionKey().ToVK(),
                VK.VK_Z => GIActions.QuickUseGadget.ToActionKey().ToVK(),
                VK.VK_T => GIActions.InteractionInSomeMode.ToActionKey().ToVK(),
                VK.VK_V => GIActions.QuestNavigation.ToActionKey().ToVK(),
                VK.VK_P => GIActions.AbandonChallenge.ToActionKey().ToVK(),
                VK.VK_1 => GIActions.SwitchMember1.ToActionKey().ToVK(),
                VK.VK_2 => GIActions.SwitchMember2.ToActionKey().ToVK(),
                VK.VK_3 => GIActions.SwitchMember3.ToActionKey().ToVK(),
                VK.VK_4 => GIActions.SwitchMember4.ToActionKey().ToVK(),
                VK.VK_5 => GIActions.SwitchMember5.ToActionKey().ToVK(),
                VK.VK_TAB => GIActions.ShortcutWheel.ToActionKey().ToVK(),
                VK.VK_B => GIActions.OpenInventory.ToActionKey().ToVK(),
                VK.VK_C => GIActions.OpenCharacterScreen.ToActionKey().ToVK(),
                VK.VK_M => GIActions.OpenMap.ToActionKey().ToVK(),
                VK.VK_F1 => GIActions.OpenAdventurerHandbook.ToActionKey().ToVK(),
                VK.VK_F2 => GIActions.OpenCoOpScreen.ToActionKey().ToVK(),
                VK.VK_F3 => GIActions.OpenWishScreen.ToActionKey().ToVK(),
                VK.VK_F4 => GIActions.OpenBattlePassScreen.ToActionKey().ToVK(),
                VK.VK_F5 => GIActions.OpenTheEventsMenu.ToActionKey().ToVK(),
                VK.VK_F6 => GIActions.OpenTheSettingsMenu.ToActionKey().ToVK(),
                VK.VK_F7 => GIActions.OpenTheFurnishingScreen.ToActionKey().ToVK(),
                VK.VK_F8 => GIActions.OpenStellarReunion.ToActionKey().ToVK(),
                VK.VK_J => GIActions.OpenQuestMenu.ToActionKey().ToVK(),
                VK.VK_Y => GIActions.OpenNotificationDetails.ToActionKey().ToVK(),
                VK.VK_RETURN => GIActions.OpenChatScreen.ToActionKey().ToVK(),
                VK.VK_U => GIActions.OpenSpecialEnvironmentInformation.ToActionKey().ToVK(),
                VK.VK_G => GIActions.CheckTutorialDetails.ToActionKey().ToVK(),
                VK.VK_LMENU => GIActions.ShowCursor.ToActionKey().ToVK(),
                VK.VK_L => GIActions.OpenPartySetupScreen.ToActionKey().ToVK(),
                VK.VK_O => GIActions.OpenFriendsScreen.ToActionKey().ToVK(),
                VK.VK_OEM_2 => GIActions.HideUI.ToActionKey().ToVK(),
                // Other keys (reserved?) are not converted
                _ => source,
            };
        }
        return source;
    }


}
