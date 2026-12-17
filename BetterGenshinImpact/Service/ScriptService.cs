using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Script;
using BetterGenshinImpact.Core.Script.Dependence;
using BetterGenshinImpact.Core.Script.Group;
using BetterGenshinImpact.Core.Script.Project;
using BetterGenshinImpact.GameTask;
using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using BetterGenshinImpact.GameTask.Common.Job;
using BetterGenshinImpact.GameTask.Runtime;
using BetterGenshinImpact.Service.Interface;
using BetterGenshinImpact.Service.Notification;
using BetterGenshinImpact.Service.Notification.Model.Enum;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Service;

public partial class ScriptService : IScriptService
{
    private readonly ILogger<ScriptService> _logger = App.GetLogger<ScriptService>();
    private readonly TaskTriggerDispatcher _triggers;

    public ScriptService(TaskTriggerDispatcher triggers)
    {
        _triggers = triggers;
    }

    private static bool IsCurrentHourEqual(string input)
    {
        // Try converting input string to integer
        if (int.TryParse(input, out int hour))
        {
            // Verify that the hour is within the legal range (0-23)
            if (hour is >= 0 and <= 23)
            {
                // Get the current hour
                int currentHour = DateTime.Now.Hour;
                // Determine whether they are equal
                return currentHour == hour;
            }
        }

        // If the input is non-numeric or illegal, return false
        return false;
    }
    public bool ShouldSkipTask(ScriptGroupProject project)
    {

        if (project.GroupInfo is { Config.PathingConfig.Enabled: true } )
        {
            if (IsCurrentHourEqual(project.GroupInfo.Config.PathingConfig.SkipDuring))
            {
                _logger.LogInformation($"{project.Name}The task has reached the prohibited execution period and will be skipped!");
                return true;
            }

            var tcc = project.GroupInfo.Config.PathingConfig.TaskCycleConfig;
            if (tcc.Enable)
            {
                int index = tcc.GetExecutionOrder();
                if (index == -1)
                {
                    _logger.LogInformation($"{project.Name}The cycle configuration parameters are incorrect, the configuration will not take effect, and the task will be executed normally!");
                }
                else if (index != tcc.Index)
                {
                    _logger.LogInformation($"{project.Name}The task is no longer in the execution cycle (current value ${index}!=Configuration value${tcc.Index}), this task will be skipped!");
                    return true;
                }
               
            }
            
        }

        return false; // don't skip
    }
    
    
    
    
    /// <summary>
    /// Configuration group items are executed sequentially using the cancellation token provided by the caller.
    /// </summary>
    /// <param name="projectList">Configuration group items that need to be executed. </param>
    /// <param name="groupName">Configuration group name. </param>
    /// <param name="runtime">The running environment used by the top-level task to which <param name="runtime"> belongs. </param>
    /// The cancellation token of the top-level task to which <param name="ct"> belongs. </param>
    public async Task RunMulti(GameRuntime runtime, IEnumerable<ScriptGroupProject> projectList, string? groupName, CancellationToken ct)
    {
        groupName ??= "Default";
        ct.ThrowIfCancellationRequested();

        var list = ReloadScriptProjects(projectList);
        
        //Restore temporary skip flag
        foreach (var scriptGroupProject in projectList)
        {
            scriptGroupProject.SkipFlag = false;
        }



        // // For JS script, check whether it contains timer operation
        // var jsProjects = ExtractJsProjects(list);
        // if (!hasTimer && jsProjects.Count > 0)
        // {
        //     var codeList = await ReadCodeList(jsProjects);
        //     hasTimer = HasTimerOperation(codeList);
        // }

        if (!string.IsNullOrEmpty(groupName))
        {
            // if (hasTimer)
            // {
            //     _logger.LogInformation("Configuration group {Name} contains real-time task operation calls", groupName);
            // }

            _logger.LogInformation("Configuration group {Name} is loaded. A total of {Cnt} scripts are started.", groupName, list.Count);
        }

        // var timerOperation = hasTimer ? DispatcherTimerOperationEnum.UseCacheImageWithTriggerEmpty : DispatcherTimerOperationEnum.UseSelfCaptureImage;

        
        bool fisrt = true;
        var stopwatch = new Stopwatch();
        // Monthly card detection is bound to the running environment of this round
        var blessingOfTheWelkinMoonTask = new BlessingOfTheWelkinMoonTask(runtime);

        // Execute tasks in the order of configured groups, still checking temporary skip flags, disabled status, period and period rules.
        foreach (var project in list)
        {
            if (project is { SkipFlag: true } || ShouldSkipTask(project))
            {
                continue;
            }

            //Monthly card detection
            await blessingOfTheWelkinMoonTask.Start(ct);
            if (project.Status != "Enabled")
            {
                _logger.LogInformation("Script {Name} status is disabled and execution is skipped", project.Name);
                continue;
            }

            ct.ThrowIfCancellationRequested();

            if (fisrt)
            {
                fisrt = false;
                Notify.Event(NotificationEvent.GroupStart).Success($"Configuration group {groupName}start");
            }

            for (var i = 0; i < project.RunNum; i++)
            {
                try
                {
                    _triggers.ClearTriggers();
                    _logger.LogInformation("------------------------------");
                    stopwatch.Reset();
                    stopwatch.Start();

                    await ExecuteProject(runtime, project, ct);

                    //Timely interruption when executing multiple times
                    if (project.RunNum > 1 && ShouldSkipTask(project))
                    {
                        continue;
                    }
                }
                catch (NormalEndException)
                {
                    throw;
                }
                catch (OperationCanceledException e)
                {
                    _logger.LogInformation("Cancel execution configuration group: {Msg}", e.Message);
                    throw;
                }
                catch (Exception e)
                {
                    _logger.LogDebug(e, "An exception occurred while executing the script");
                    _logger.LogError("An exception occurred while executing the script: {Msg}", e.Message);
                }
                finally
                {
                    stopwatch.Stop();
                    var elapsedTime = TimeSpan.FromMilliseconds(stopwatch.ElapsedMilliseconds);
                    // _logger.LogDebug("→ Script execution ended: {Name}, time taken: {ElapsedMilliseconds} milliseconds", project.Name, stopwatch.ElapsedMilliseconds);
                    _logger.LogInformation("→ Script execution ended: {Name}, time taken: {Minutes}minutes{Seconds:0.000}seconds", project.Name,
                        elapsedTime.Hours * 60 + elapsedTime.Minutes, elapsedTime.TotalSeconds % 60);
                    _logger.LogInformation("------------------------------");
                }

                await Task.Delay(1000, ct);
            }
        }

        // Restore timer
        // TaskTriggerDispatcher.Instance().SetTriggers(GameTaskManager.LoadInitialTriggers());

        if (!string.IsNullOrEmpty(groupName))
        {
            _logger.LogInformation("Configuration group {Name} Execution ends", groupName);
        }

        if (!fisrt && !ct.IsCancellationRequested)
        {
            Notify.Event(NotificationEvent.GroupEnd).Success($"Configuration group {groupName} ends");
        }
    }

    private List<ScriptGroupProject> ReloadScriptProjects(IEnumerable<ScriptGroupProject> projectList)
    {
        var list = new List<ScriptGroupProject>();
        foreach (var project in projectList)
        {
            if (project.Type == "Javascript")
            {
                var newProject = new ScriptGroupProject(new ScriptProject(project.FolderName));
                CopyProjectProperties(project, newProject);
                list.Add(newProject);
            }
            else if (project.Type == "KeyMouse")
            {
                var newProject = ScriptGroupProject.BuildKeyMouseProject(project.Name);
                CopyProjectProperties(project, newProject);
                list.Add(newProject);
            }
            else if (project.Type == "Pathing")
            {
                var newProject = ScriptGroupProject.BuildPathingProject(project.Name, project.FolderName);
                CopyProjectProperties(project, newProject);
                list.Add(newProject);
                // hasTimer = true;
            }
            else if (project.Type == "Shell")
            {
                var newProject = ScriptGroupProject.BuildShellProject(project.Name);
                CopyProjectProperties(project, newProject);
                list.Add(newProject);
                // hasTimer = true;
            }
        }

        return list;
    }

    private void CopyProjectProperties(ScriptGroupProject source, ScriptGroupProject target)
    {
        target.Status = source.Status;
        target.Schedule = source.Schedule;
        target.RunNum = source.RunNum;
        target.JsScriptSettingsObject = source.JsScriptSettingsObject;
        target.GroupInfo = source.GroupInfo;
        target.AllowJsNotification = source.AllowJsNotification;
        target.AllowJsHTTPHash = source.AllowJsHTTPHash;
        target.SkipFlag = source.SkipFlag;
    }

    // private List<ScriptProject> ExtractJsProjects(List<ScriptGroupProject> list)
    // {
    //     var jsProjects = new List<ScriptProject>();
    //     foreach (var project in list)
    //     {
    //         if (project is { Type: "Javascript", Project: not null })
    //         {
    //             jsProjects.Add(project.Project);
    //         }
    //     }
    //
    //     return jsProjects;
    // }

    /// <summary>
    /// Execute a project using the token of the top-level task to which the configuration group belongs.
    /// </summary>
    private async Task ExecuteProject(GameRuntime runtime, ScriptGroupProject project, CancellationToken ct)
    {
        RunnerContext.Instance.CurrentScriptProject = project;
        if (project.Type == "Javascript")
        {
            if (project.Project == null)
            {
                throw new Exception("Project is empty");
            }

            _logger.LogInformation("→ Start executing JS script: {Name}", project.Name);
            var hasSettingsBeforeRun = project.JsScriptSettingsObject != null;
            try
            {
                await project.Run(runtime, ct);
            }
            finally
            {
                SaveScriptGroupAfterJsRun(project, hasSettingsBeforeRun);
            }
        }
        else if (project.Type == "KeyMouse")
        {
            _logger.LogInformation("→ Start executing keyboard and mouse script: {Name}", project.Name);
            await project.Run(runtime, ct);
        }
        else if (project.Type == "Pathing")
        {
            _logger.LogInformation("→ Start executing map tracking mission: {Name}", project.Name);
            await project.Run(runtime, ct);
        }
        else if (project.Type == "Shell")
        {
            _logger.LogInformation("→ Start executing shell: {Name}", project.Name);
            await project.Run(runtime, ct);
        }
    }

    private void SaveScriptGroupAfterJsRun(ScriptGroupProject project, bool hasSettingsBeforeRun)
    {
        if (!hasSettingsBeforeRun)
        {
            project.JsScriptSettingsObject = null;
            return;
        }

        var scriptGroup = project.GroupInfo!;
        try
        {
            var scriptGroupPath = Global.Absolute(@"User\ScriptGroup");
            if (!Directory.Exists(scriptGroupPath))
            {
                Directory.CreateDirectory(scriptGroupPath);
            }

            var file = Path.Combine(scriptGroupPath, $"{scriptGroup.Name}.json");
            scriptGroup.WriteToFileAtomically(file);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save JS script configuration group: {GroupName}", scriptGroup.Name);
        }
    }

    private async Task<List<string>> ReadCodeList(List<ScriptProject> list)
    {
        var codeList = new List<string>();
        foreach (var project in list)
        {
            var code = await project.LoadCode();
            codeList.Add(code);
        }

        return codeList;
    }

    private bool HasTimerOperation(IEnumerable<string> codeList)
    {
        return codeList.Any(code => DispatcherAddTimerRegex().IsMatch(code));
    }

    [GeneratedRegex(@"^(?!\s*\/\/)\s*dispatcher\.\s*addTimer", RegexOptions.Multiline)]
    private static partial Regex DispatcherAddTimerRegex();
}
