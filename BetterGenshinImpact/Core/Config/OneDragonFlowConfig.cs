using System;
using System.Collections.Generic;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoLeyLineOutcrop;
using BetterGenshinImpact.Helpers;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.Core.Config;

[Serializable]
public partial class OneDragonFlowConfig : ObservableObject
{
    // Configuration name
    [ObservableProperty]
    private string _name = string.Empty;

    // The ID of the task to be executed next time (empty means starting from the beginning)
    [ObservableProperty]
    private string _nextTaskId = string.Empty;

    /// <summary>
    /// The switch status of all tasks (the key is the task ID)
    /// </summary>
    public Dictionary<string, bool> TaskEnabledList { get; set; } = new();

    /// <summary>
    /// Task execution order (list of task IDs), used to explicitly restore the TaskList order
    /// </summary>
    public List<string> TaskOrder { get; set; } = new();

    /// <summary>
    /// Task definition (Id → task name), used to support repeated addition of tasks with the same name
    /// </summary>
    public Dictionary<string, string> TaskDefinitions { get; set; } = new();
    // synthetic resin country
    [ObservableProperty]
    private string _craftingBenchCountry = "Fontaine";

    // adventurer guild country
    [ObservableProperty]
    private string _adventurersGuildCountry = "Fontaine";

    // Team name for automatic combat configuration
    [ObservableProperty]
    private string _partyName = string.Empty;

    // Strategy name for automatic combat configuration
    [ObservableProperty]
    private string _domainName = string.Empty;

    [ObservableProperty]
    private bool _weeklyDomainEnabled = false;

    #region 自动首领讨伐配置

    [ObservableProperty]
    private string _autoBossName = string.Empty;

    [ObservableProperty]
    private string _autoBossStrategyName = "Automatic selection based on team";

    [ObservableProperty]
    private string _autoBossTeamName = string.Empty;

    [ObservableProperty]
    private bool _autoBossSpecifyRunCount = false;

    [ObservableProperty]
    private int _autoBossRunCount = 1;

    [ObservableProperty]
    private int _autoBossTotalRunCountLimit = 0;

    [ObservableProperty]
    private int _autoBossCompletedRunCount = 0;

    [ObservableProperty]
    private bool _autoBossUseTransientResin = false;

    [ObservableProperty]
    private bool _autoBossUseFragileResin = false;

    [ObservableProperty]
    private int _autoBossReviveRetryCount = 3;

    [ObservableProperty]
    private bool _autoBossReturnToStatueAfterEachRound = false;

    [ObservableProperty]
    private bool _autoBossRewardRecognitionEnabled = false;
    
    [ObservableProperty]
    private int _autoBossTimeout = 240;
    partial void OnAutoBossSpecifyRunCountChanged(bool value)
    {
        if (value)
        {
            return;
        }

        AutoBossUseTransientResin = false;
        AutoBossUseFragileResin = false;
    }

    partial void OnAutoBossRunCountChanged(int value)
    {
        if (value < 1)
        {
            AutoBossRunCount = 1;
        }
    }

    partial void OnAutoBossTotalRunCountLimitChanged(int value)
    {
        if (value < 0)
        {
            AutoBossTotalRunCountLimit = 0;
        }
    }

    partial void OnAutoBossCompletedRunCountChanged(int value)
    {
        if (value < 0)
        {
            AutoBossCompletedRunCount = 0;
        }
    }

    partial void OnAutoBossReviveRetryCountChanged(int value)
    {
        if (value < 0)
        {
            AutoBossReviveRetryCount = 0;
        }
    }

    #endregion
    
    // The name of the favored team that receives daily rewards
    [ObservableProperty]
    private string _dailyRewardPartyName = string.Empty;
    
    // The amount of original resin retained after synthesis and concentration
    [ObservableProperty]
    private int _minResinToKeep = 0;
    
    // Regular Sunday or limited time bonus options
    [ObservableProperty]
    private string _sundayEverySelectedValue = "0";

    // All time-limited reward options for weekly secrets, used when a single day is left empty
    [ObservableProperty]
    private string _sundayWeeklySelectedValue = "0";
    
    // Chensong Pot transmission method: 1. Map transmission 2. Chensong Pot props
    [ObservableProperty]
    private string _sereniteaPotTpType = "map transfer";
    
    // Purchase goods at Chenge Hudongtian
    [ObservableProperty]
    private List<string> _secretTreasureObjects = new();

    // Leyline Flower one-stop mode (skipping part of the preparation process)
    [ObservableProperty]
    private bool _leyLineOneDragonMode = false;

    // Leyline flower running date setting
    [ObservableProperty]
    private bool _leyLineRunMonday = true;

    [ObservableProperty]
    private bool _leyLineRunTuesday = true;

    [ObservableProperty]
    private bool _leyLineRunWednesday = true;

    [ObservableProperty]
    private bool _leyLineRunThursday = true;

    [ObservableProperty]
    private bool _leyLineRunFriday = true;

    [ObservableProperty]
    private bool _leyLineRunSaturday = true;

    [ObservableProperty]
    private bool _leyLineRunSunday = true;

    // Leyline flower daily type and country configuration (if empty, use independent task configuration)
    [ObservableProperty]
    private string _leyLineMondayType = string.Empty;

    [ObservableProperty]
    private string _leyLineMondayCountry = string.Empty;

    [ObservableProperty]
    private string _leyLineTuesdayType = string.Empty;

    [ObservableProperty]
    private string _leyLineTuesdayCountry = string.Empty;

    [ObservableProperty]
    private string _leyLineWednesdayType = string.Empty;

    [ObservableProperty]
    private string _leyLineWednesdayCountry = string.Empty;

    [ObservableProperty]
    private string _leyLineThursdayType = string.Empty;

    [ObservableProperty]
    private string _leyLineThursdayCountry = string.Empty;

    [ObservableProperty]
    private string _leyLineFridayType = string.Empty;

    [ObservableProperty]
    private string _leyLineFridayCountry = string.Empty;

    [ObservableProperty]
    private string _leyLineSaturdayType = string.Empty;

    [ObservableProperty]
    private string _leyLineSaturdayCountry = string.Empty;

    [ObservableProperty]
    private string _leyLineSundayType = string.Empty;

    [ObservableProperty]
    private string _leyLineSundayCountry = string.Empty;

    // The number of times the Leyline Flower is harvested (0 means using independent mission configuration)
    [ObservableProperty]
    private int _leyLineRunCount = 0;

    // Leyline flower resin depletion mode
    [ObservableProperty]
    private bool _leyLineResinExhaustionMode = false;

    // The number of times the Leyline Flower is harvested is the smallest value (only effective in depletion mode)
    [ObservableProperty]
    private bool _leyLineOpenModeCountMin = false;

    #region 每周秘境配置

    //Monday
    [ObservableProperty]
    private string _mondayPartyName = string.Empty;
    
    [ObservableProperty]
    private string _mondayDomainName = string.Empty;

    [ObservableProperty]
    private string _mondaySelectedValue = "0";
    
    
    //Tuesday
    [ObservableProperty]
    private string _tuesdayPartyName = string.Empty;
    
    [ObservableProperty]
    private string _tuesdayDomainName = string.Empty;

    [ObservableProperty]
    private string _tuesdaySelectedValue = "0";
    
    //Wednesday
    [ObservableProperty]
    private string _wednesdayPartyName = string.Empty;
    
    [ObservableProperty]
    private string _wednesdayDomainName = string.Empty;

    [ObservableProperty]
    private string _wednesdaySelectedValue = "0";
    
    //Thursday
    [ObservableProperty]
    private string _thursdayPartyName = string.Empty;
    
    [ObservableProperty]
    private string _thursdayDomainName = string.Empty;

    [ObservableProperty]
    private string _thursdaySelectedValue = "0";
    
    //Friday
    [ObservableProperty]
    private string _fridayPartyName = string.Empty;
    
    [ObservableProperty]
    private string _fridayDomainName = string.Empty;

    [ObservableProperty]
    private string _fridaySelectedValue = "0";
    
    //Saturday
    [ObservableProperty]
    private string _saturdayPartyName = string.Empty;
    
    [ObservableProperty]
    private string _saturdayDomainName = string.Empty;

    [ObservableProperty]
    private string _saturdaySelectedValue = "0";
    
    //Sunday
    [ObservableProperty]
    private string _sundayPartyName = string.Empty;

    [ObservableProperty]
    private string _sundayDomainName = string.Empty;

    [ObservableProperty]
    private string _sundaySelectedValue = "0";

    // After Completion
    [ObservableProperty]
    private string _completionAction = string.Empty;
    
    // Return the configuration by which day it is (starting at 4 o'clock)
    public (string partyName, string domainName, string sundaySelectedValue) GetDomainConfig()
    {
        if (WeeklyDomainEnabled)
        {
            var serverTime = ServerTimeHelper.GetServerTimeNow();
            var dayOfWeek = (serverTime.Hour >= 4 ? serverTime : serverTime.AddDays(-1)).DayOfWeek;
            return dayOfWeek switch
            {
                DayOfWeek.Monday => (GetWeeklyPartyName(MondayPartyName), GetWeeklyDomainName(MondayDomainName), GetWeeklySelectedValue(MondaySelectedValue)),
                DayOfWeek.Tuesday => (GetWeeklyPartyName(TuesdayPartyName), GetWeeklyDomainName(TuesdayDomainName), GetWeeklySelectedValue(TuesdaySelectedValue)),
                DayOfWeek.Wednesday => (GetWeeklyPartyName(WednesdayPartyName), GetWeeklyDomainName(WednesdayDomainName), GetWeeklySelectedValue(WednesdaySelectedValue)),
                DayOfWeek.Thursday => (GetWeeklyPartyName(ThursdayPartyName), GetWeeklyDomainName(ThursdayDomainName), GetWeeklySelectedValue(ThursdaySelectedValue)),
                DayOfWeek.Friday => (GetWeeklyPartyName(FridayPartyName), GetWeeklyDomainName(FridayDomainName), GetWeeklySelectedValue(FridaySelectedValue)),
                DayOfWeek.Saturday => (GetWeeklyPartyName(SaturdayPartyName), GetWeeklyDomainName(SaturdayDomainName), GetWeeklySelectedValue(SaturdaySelectedValue)),
                DayOfWeek.Sunday => (GetWeeklyPartyName(SundayPartyName), GetWeeklyDomainName(SundayDomainName), GetWeeklySelectedValue(SundaySelectedValue)),
                _ => (PartyName, DomainName, SundayWeeklySelectedValue)
            };
        }
        else
        {
            return (PartyName, DomainName, SundayEverySelectedValue);
        }
    }

    private string GetWeeklyPartyName(string partyName)
    {
        return string.IsNullOrWhiteSpace(partyName) ? PartyName : partyName;
    }

    private string GetWeeklyDomainName(string domainName)
    {
        return string.IsNullOrWhiteSpace(domainName) ? DomainName : domainName;
    }

    private string GetWeeklySelectedValue(string selectedValue)
    {
        return string.IsNullOrWhiteSpace(selectedValue) || selectedValue == "0" ? SundayWeeklySelectedValue : selectedValue;
    }

    public bool ShouldRunLeyLineToday()
    {
        if (!LeyLineRunMonday
            && !LeyLineRunTuesday
            && !LeyLineRunWednesday
            && !LeyLineRunThursday
            && !LeyLineRunFriday
            && !LeyLineRunSaturday
            && !LeyLineRunSunday)
        {
            return true;
        }

        var serverTime = ServerTimeHelper.GetServerTimeNow();
        var dayOfWeek = (serverTime.Hour >= 4 ? serverTime : serverTime.AddDays(-1)).DayOfWeek;
        return dayOfWeek switch
        {
            DayOfWeek.Monday => LeyLineRunMonday,
            DayOfWeek.Tuesday => LeyLineRunTuesday,
            DayOfWeek.Wednesday => LeyLineRunWednesday,
            DayOfWeek.Thursday => LeyLineRunThursday,
            DayOfWeek.Friday => LeyLineRunFriday,
            DayOfWeek.Saturday => LeyLineRunSaturday,
            DayOfWeek.Sunday => LeyLineRunSunday,
            _ => true
        };
    }

    public (string type, string country) GetLeyLineConfigForToday(AutoLeyLineOutcropConfig fallback)
    {
        var serverTime = ServerTimeHelper.GetServerTimeNow();
        var dayOfWeek = (serverTime.Hour >= 4 ? serverTime : serverTime.AddDays(-1)).DayOfWeek;
        var (type, country) = dayOfWeek switch
        {
            DayOfWeek.Monday => (LeyLineMondayType, LeyLineMondayCountry),
            DayOfWeek.Tuesday => (LeyLineTuesdayType, LeyLineTuesdayCountry),
            DayOfWeek.Wednesday => (LeyLineWednesdayType, LeyLineWednesdayCountry),
            DayOfWeek.Thursday => (LeyLineThursdayType, LeyLineThursdayCountry),
            DayOfWeek.Friday => (LeyLineFridayType, LeyLineFridayCountry),
            DayOfWeek.Saturday => (LeyLineSaturdayType, LeyLineSaturdayCountry),
            DayOfWeek.Sunday => (LeyLineSundayType, LeyLineSundayCountry),
            _ => (string.Empty, string.Empty)
        };

        if (string.IsNullOrWhiteSpace(type))
        {
            type = fallback.LeyLineOutcropType;
        }

        if (string.IsNullOrWhiteSpace(country))
        {
            country = fallback.Country;
        }

        return (type, country);
    }

    #endregion
}
