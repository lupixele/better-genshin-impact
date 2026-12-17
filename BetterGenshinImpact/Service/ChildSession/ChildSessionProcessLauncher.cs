using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading.Tasks;
using BetterGenshinImpact.Helpers;
using BetterGenshinImpact.Service.Instance;
using BetterGenshinImpact.Service.Interface;

namespace BetterGenshinImpact.Service.ChildSession;

internal static class ChildSessionProcessLauncher
{
    private const int TaskActionExecute = 0;
    private const int TaskCreate = 2;
    private const int TaskLogonInteractiveToken = 3;
    private const int TaskRunLevelHighest = 1;
    private const int TaskRunUseSessionId = 0x4;

    internal static Task LaunchBetterGiAsync(
        uint childSessionId)
    {
        // The clone instances share the same config.json. Before starting, the configuration changes that have not yet been placed in the anti-shake window are written.
        App.GetService<IConfigService>()?.Flush();

        var startInfo = CreateBetterGiStartInfo();
        return LaunchElevatedAsync(
            childSessionId,
            startInfo.ExecutablePath,
            startInfo.Arguments,
            startInfo.WorkingDirectory);
    }

    internal static Task LaunchElevatedAsync(uint childSessionId, string executablePath)
    {
        var fullPath = ValidateExecutablePath(executablePath);
        return LaunchElevatedAsync(
            childSessionId,
            fullPath,
            string.Empty,
            Path.GetDirectoryName(fullPath) ?? AppContext.BaseDirectory);
    }

    private static Task LaunchElevatedAsync(
        uint childSessionId,
        string executablePath,
        string arguments,
        string workingDirectory)
    {
        return Task.Run(() =>
            LaunchWithTemporaryTask(
                childSessionId,
                executablePath,
                arguments,
                workingDirectory));
    }

    private static ProcessLaunchInfo CreateBetterGiStartInfo()
    {
        var currentProcessPath = Environment.ProcessPath
            ?? throw new InvalidOperationException("Unable to get BetterGI program path.");
        var fullProcessPath = Path.GetFullPath(currentProcessPath);

        // When started through dotnet BetterGI.dll, scheduled tasks also need to use dotnet as the entry point.
        if (string.Equals(
                Path.GetFileNameWithoutExtension(fullProcessPath),
                "dotnet",
                StringComparison.OrdinalIgnoreCase))
        {
            var entryAssemblyPath = Assembly.GetEntryAssembly()?.Location;
            if (string.IsNullOrWhiteSpace(entryAssemblyPath))
            {
                throw new InvalidOperationException("Unable to obtain BetterGI entry assembly path.");
            }

            return new ProcessLaunchInfo(
                fullProcessPath,
                $"{QuoteArgument(Path.GetFullPath(entryAssemblyPath))} "
                + $"{CommandLineOptions.InstanceArgument} childSession",
                AppContext.BaseDirectory);
        }

        return new ProcessLaunchInfo(
            ValidateExecutablePath(fullProcessPath),
            $"{CommandLineOptions.InstanceArgument} childSession",
            AppContext.BaseDirectory);
    }

    private static void LaunchWithTemporaryTask(
        uint childSessionId,
        string executablePath,
        string arguments,
        string workingDirectory)
    {
        var actualChildSessionId = ChildSessionNativeMethods.TryGetChildSessionId();
        if (actualChildSessionId != childSessionId)
        {
            throw new InvalidOperationException(
                $"The target Child Session has changed. The request session is {childSessionId} and the current session is"
                + (actualChildSessionId?.ToString(CultureInfo.InvariantCulture) ?? "none")
                + "。");
        }

        var schedulerType = Type.GetTypeFromProgID("Schedule.Service")
            ?? throw new InvalidOperationException("Currently Windows does not provide a Task Scheduler COM service.");
        var taskName = $"BetterGI-ChildSession-ElevatedLaunch-{Guid.NewGuid():N}";
        string accountName;
        using (var currentIdentity = WindowsIdentity.GetCurrent())
        {
            accountName = currentIdentity.Name;
        }

        object? schedulerObject = null;
        object? rootFolderObject = null;
        object? taskDefinitionObject = null;
        object? actionObject = null;
        object? registeredTaskObject = null;
        object? runningTaskObject = null;
        var taskRegistered = false;

        try
        {
            schedulerObject = Activator.CreateInstance(schedulerType)
                ?? throw new InvalidOperationException("Unable to create Task Scheduler COM object.");
            dynamic scheduler = schedulerObject;
            scheduler.Connect();

            rootFolderObject = scheduler.GetFolder("\\");
            dynamic rootFolder = rootFolderObject;
            taskDefinitionObject = scheduler.NewTask(0);
            dynamic taskDefinition = taskDefinitionObject;

            taskDefinition.RegistrationInfo.Author = "BetterGI";
            taskDefinition.RegistrationInfo.Description =
                $"Temporarily start {Path.GetFileName(executablePath)} to Child Session {childSessionId}";

            taskDefinition.Settings.Enabled = true;
            taskDefinition.Settings.Hidden = true;
            taskDefinition.Settings.AllowDemandStart = true;
            taskDefinition.Settings.DisallowStartIfOnBatteries = false;
            taskDefinition.Settings.StopIfGoingOnBatteries = false;
            taskDefinition.Settings.ExecutionTimeLimit = "PT0S";

            taskDefinition.Principal.UserId = accountName;
            taskDefinition.Principal.LogonType = TaskLogonInteractiveToken;
            taskDefinition.Principal.RunLevel = TaskRunLevelHighest;

            actionObject = taskDefinition.Actions.Create(TaskActionExecute);
            dynamic action = actionObject;
            action.Path = executablePath;
            action.Arguments = arguments;
            action.WorkingDirectory = workingDirectory;

            registeredTaskObject = rootFolder.RegisterTaskDefinition(
                taskName,
                taskDefinition,
                TaskCreate,
                accountName,
                null,
                TaskLogonInteractiveToken,
                null);
            taskRegistered = true;

            dynamic registeredTask = registeredTaskObject;
            runningTaskObject = registeredTask.RunEx(
                null,
                TaskRunUseSessionId,
                checked((int)childSessionId),
                null);

            if (runningTaskObject is null)
            {
                throw new InvalidOperationException("Task Scheduler did not return a running instance.");
            }
        }
        finally
        {
            if (taskRegistered && rootFolderObject is not null)
            {
                try
                {
                    dynamic rootFolder = rootFolderObject;
                    rootFolder.DeleteTask(taskName, 0);
                }
                catch (COMException)
                {
                    // After the temporary task is successfully started, cleanup failure should not interrupt the already started target program.
                }
            }

            ReleaseComObject(runningTaskObject);
            ReleaseComObject(registeredTaskObject);
            ReleaseComObject(actionObject);
            ReleaseComObject(taskDefinitionObject);
            ReleaseComObject(rootFolderObject);
            ReleaseComObject(schedulerObject);
        }
    }

    private static string ValidateExecutablePath(string executablePath)
    {
        var fullPath = Path.GetFullPath(executablePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("The program to be started does not exist.", fullPath);
        }

        if (!string.Equals(Path.GetExtension(fullPath), ".exe", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Currently only .exe programs are allowed to be selected.", nameof(executablePath));
        }

        return fullPath;
    }

    private static string QuoteArgument(string argument)
    {
        return $"\"{argument.Replace("\"", "\\\"", StringComparison.Ordinal)}\"";
    }

    private static void ReleaseComObject(object? value)
    {
        if (value is not null && Marshal.IsComObject(value))
        {
            Marshal.FinalReleaseComObject(value);
        }
    }

    private sealed record ProcessLaunchInfo(
        string ExecutablePath,
        string Arguments,
        string WorkingDirectory);
}
