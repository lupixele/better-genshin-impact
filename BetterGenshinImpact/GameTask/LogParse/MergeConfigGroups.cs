using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterGenshinImpact.GameTask.LogParse;

public class ConfigGroupMerger
{
    // Define the start time of the day as 4 am
    private static readonly TimeSpan DayStartOffset = new TimeSpan(4, 0, 0);

    public List<LogParse.ConfigGroupEntity> MergeConfigGroups(List<LogParse.ConfigGroupEntity> groups)
    {
        if (groups == null || groups.Count == 0)
            return new List<LogParse.ConfigGroupEntity>();

        // Reverse the list into positive order (oldest first)
        var reversedGroups = new List<LogParse.ConfigGroupEntity>(groups);
        reversedGroups.Reverse();

        List<LogParse.ConfigGroupEntity> result = new List<LogParse.ConfigGroupEntity>();
        LogParse.ConfigGroupEntity current = CloneGroup(reversedGroups[0]);

        for (int i = 1; i < reversedGroups.Count; i++)
        {
            LogParse.ConfigGroupEntity next = reversedGroups[i];

            // Checks with the same name and start dates within the same day
            if (current.Name == next.Name && 
                AreDatesInSameDay(current.StartDate, next.StartDate))
            {
                // Create a new merge group object
                current = new LogParse.ConfigGroupEntity
                {
                    Name = current.Name,
                    StartDate = MinDateTime(current.StartDate, next.StartDate),
                    EndDate = MaxDateTime(current.EndDate, next.EndDate),
                    ConfigTaskList = MergeTaskLists(current.ConfigTaskList, next.ConfigTaskList)
                };
            }
            else
            {
                // Save current group and start a new group
                result.Add(current);
                current = CloneGroup(next);
            }
        }

        result.Add(current);
        return result;
    }

    // Merge two task lists
    private List<LogParse.ConfigGroupEntity.ConfigTask> MergeTaskLists(
        List<LogParse.ConfigGroupEntity.ConfigTask> list1, 
        List<LogParse.ConfigGroupEntity.ConfigTask> list2)
    {
        if (list1.Count == 0) return CloneTaskList(list2);
        if (list2.Count == 0) return CloneTaskList(list1);

        var mergedList = new List<LogParse.ConfigGroupEntity.ConfigTask>(list1.Select(CloneTask));
        var clonedList2 = CloneTaskList(list2);

        // Get the task of the connection
        var lastTask = mergedList.Last();
        var firstTask = clonedList2.First();

        if (lastTask.Name == firstTask.Name)
        {
            // Create a new merge task
            var mergedTask = new LogParse.ConfigGroupEntity.ConfigTask
            {
                IsMerger = true,
                Name = lastTask.Name,
                StartDate = MinDateTime(lastTask.StartDate, firstTask.StartDate),
                EndDate = MaxDateTime(lastTask.EndDate, firstTask.EndDate),
                Picks = MergePickDictionaries(lastTask.Picks, firstTask.Picks),
                Fault = (lastTask.StartDate ?? DateTime.MinValue) >= (firstTask.StartDate ?? DateTime.MinValue)
                    ? lastTask.Fault : firstTask.Fault
            };

            // Replace and concatenate lists
            mergedList[mergedList.Count - 1] = mergedTask;
            mergedList.AddRange(clonedList2.Skip(1));
        }
        else
        {
            mergedList.AddRange(clonedList2);
        }

        return mergedList;
    }

    // Merge picking dictionaries
    private Dictionary<string, int> MergePickDictionaries(
        Dictionary<string, int> dict1, 
        Dictionary<string, int> dict2)
    {
        var result = new Dictionary<string, int>();
        foreach (var kvp in dict1.Concat(dict2))
        {
            result[kvp.Key] = result.TryGetValue(kvp.Key, out int count) 
                ? count + kvp.Value 
                : kvp.Value;
        }
        return result;
    }

    // Determine whether two dates are on the same day (divided at 4 a.m.)
    private bool AreDatesInSameDay(DateTime? date1, DateTime? date2)
    {
        if (date1 == null || date2 == null) return false;
        return (date1.Value - DayStartOffset).Date == (date2.Value - DayStartOffset).Date;
    }

    // Helper method: get the minimum date
    private DateTime? MinDateTime(DateTime? d1, DateTime? d2)
    {
        if (d1 == null) return d2;
        if (d2 == null) return d1;
        return d1 < d2 ? d1 : d2;
    }

    // Auxiliary method: get the maximum date
    private DateTime? MaxDateTime(DateTime? d1, DateTime? d2)
    {
        if (d1 == null) return d2;
        if (d2 == null) return d1;
        return d1 > d2 ? d1 : d2;
    }

    // Clone configuration group
    private LogParse.ConfigGroupEntity CloneGroup(LogParse.ConfigGroupEntity group)
    {
        return new LogParse.ConfigGroupEntity
        {
            Name = group.Name,
            StartDate = group.StartDate,
            EndDate = group.EndDate,
            ConfigTaskList = CloneTaskList(group.ConfigTaskList)
        };
    }

    // Clone task list
    private List<LogParse.ConfigGroupEntity.ConfigTask> CloneTaskList(List<LogParse.ConfigGroupEntity.ConfigTask> tasks)
    {
        return tasks.Select(CloneTask).ToList();
    }

    // Clone a single task
    private LogParse.ConfigGroupEntity.ConfigTask CloneTask(LogParse.ConfigGroupEntity.ConfigTask task)
    {
        return new LogParse.ConfigGroupEntity.ConfigTask
        {
            IsMerger = task.IsMerger,
            Name = task.Name,
            StartDate = task.StartDate,
            EndDate = task.EndDate,
            Picks = new Dictionary<string, int>(task.Picks),
            Fault = task.Fault // Direct reference, no cloning (upon request)
        };
    }
}

