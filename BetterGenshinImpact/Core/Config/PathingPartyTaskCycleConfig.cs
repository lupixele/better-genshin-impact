using System;
using BetterGenshinImpact.Helpers;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterGenshinImpact.Core.Config;

[Serializable]
public partial class PathingPartyTaskCycleConfig : ObservableObject
{
    //Enable execution cycle configuration
    [ObservableProperty]
    private bool _enable = false;
    
    //Cycle boundary time point (hour), if negative, it will not be enabled
    [ObservableProperty]
    private int _boundaryTime = 0;
    // Whether the demarcation time is based on server time (otherwise it is based on local time)
    [ObservableProperty]
    private bool _isBoundaryTimeBasedOnServerTime = false;

    
    //Different materials have different cycles, which can be configured as needed. For example, the ore type is 3, the breakthrough material is 2, or you can configure it once according to how many days you want.
    [ObservableProperty]
    private int _cycle = 1;
    
    
    
    //The execution cycle serial number is based on the number of days corresponding to the timestamp. Add 1 to the residual value of the cycle. If the obtained value is consistent with the configuration, it will be executed. Otherwise, the task will be skipped.
    [ObservableProperty]
    private int _index = 1;
    
    
    public int GetExecutionOrder(DateTimeOffset now)
    {
        try
        {
            if (_cycle <= 0 || _boundaryTime <0  || _boundaryTime > 24 )
                return -1;

            // Correction time: If the current time is less than the dividing time of the day, it is regarded as the previous day
            DateTime boundaryTimeToday = new DateTime(now.Year, now.Month, now.Day, _boundaryTime, 0, 0);
            if (now < boundaryTimeToday)
            {
                now = now.AddDays(-1); // Vested to the previous day
            }

            // Get the "corrected number of days" since a fixed point (such as the Unix epoch)
            // You can use DateTime.UnixEpoch (starting at 1970-01-01 00:00:00)
            DateTime baseDate = DateTime.UnixEpoch; // That is 1970-01-01
            TimeSpan daysSinceBase = now.Date - baseDate.Date;
            int totalDays = (int)daysSinceBase.TotalDays;

            // Execution number = (correction days % period) + 1
            int executionOrder = (totalDays % _cycle) + 1;
            return executionOrder;
        }
        catch (Exception e)
        {
            return -1;
        }

    }
    public int GetExecutionOrder()
    {
        return GetExecutionOrder(IsBoundaryTimeBasedOnServerTime
            ? ServerTimeHelper.GetServerTimeNow()
            : DateTimeOffset.Now);
    }
    
}