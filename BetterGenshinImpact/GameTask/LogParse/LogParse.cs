using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BetterGenshinImpact.Core.Config;
using Wpf.Ui.Violeta.Controls;
using static BetterGenshinImpact.GameTask.LogParse.LogParse.ConfigGroupEntity;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace BetterGenshinImpact.GameTask.LogParse
{
    public class LogParse
    {
        private static readonly string _configPath = Global.Absolute(@"log\logparse\config.json");
        private static readonly string _assets_dir = Global.Absolute($@"GameTask\LogParse\Assets");
        private static readonly Regex LogHeaderRegex = new(
            @"^\[\d{2}:\d{2}:\d{2}\.\d+\] \[[^\]]+\](?: \[(?<Instance>[A-Za-z][A-Za-z0-9]*:S\d+:P\d+:T\d+)\])?",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        // Add a static event to notify the log generation status
        public static event Action<string> HtmlGenerationStatusChanged = delegate { };
        private static void NotifyHtmlGenerationStatus(string status)
        {
            HtmlGenerationStatusChanged.Invoke(status);
        }

        private static List<string> SafeReadAllLines(string filePath)
        {
            var lines = new List<string>();
            try
            {
                // Use FileStream and StreamReader to allow shared reading
                using var fileStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(fileStream);
                while (reader.ReadLine() is { } line)
                {
                    lines.Add(line);
                }
            }
            catch (IOException ex)
            {
                Console.WriteLine($"Unable to read file {filePath}: {ex.Message}");
            }

            return lines;
        }

        public static List<ConfigGroupEntity> ParseFile(List<(string, string)> logFiles)
        {
            Dictionary<string, List<(string, string)>> instanceLogLines = new(StringComparer.Ordinal);
            foreach (var logFile in logFiles)
            {
                var currentInstance = string.Empty;
                foreach (var logLine in SafeReadAllLines(logFile.Item1))
                {
                    var headerMatch = LogHeaderRegex.Match(logLine);
                    if (headerMatch.Success)
                    {
                        var instanceGroup = headerMatch.Groups["Instance"];
                        // Empty Instance is treated as old format log/fake line (no [BgiInstance] field), continues the previous instance, does not reset currentInstance
                        if (instanceGroup.Success)
                        {
                            currentInstance = instanceGroup.Value;
                        }
                    }

                    if (!instanceLogLines.TryGetValue(currentInstance, out var logLines))
                    {
                        logLines = [];
                        instanceLogLines[currentInstance] = logLines;
                    }

                    logLines.Add((logLine, logFile.Item2));
                }
            }

            return instanceLogLines.Values
                .SelectMany(Parse)
                .OrderBy(entity => entity.StartDate)
                .ToList();
        }

        public static List<ConfigGroupEntity> Parse(List<(string, string)> logLines)
        {
            // var logstrs = log.Item1;
            List<ConfigGroupEntity> configGroupEntities = new();
            ConfigGroupEntity? configGroupEntity = null;
            ConfigTask? configTask = null;
            for (int i = 0; i < logLines.Count; i++)
            {
                var logstr = logLines[i].Item1;
                var logrq = logLines[i].Item2;
                //if("Configuration group \"${}\" is loaded, a total of 25 scripts, start execution")


                // Define regular expression

                var result = ParseBgiLine(@"配置组 ""(.+?)"" 加载完成，共(\d+)个脚本", logstr);
                if (result.Item1)
                {
                    configGroupEntity = new()
                    {
                        Name = result.Item2[1],
                        StartDate = ParsePreDataTime(logLines, i - 1, logrq)
                    };
                    configGroupEntities.Add(configGroupEntity);
                }

                if (configGroupEntity != null)
                {
                    //Execution of configuration group "battle" ends
                    result = ParseBgiLine($"Configuration group \'{configGroupEntity.Name}\' Execution completed", logstr);
                    if (result.Item1)
                    {
                        configGroupEntity.EndDate = ParsePreDataTime(logLines, i - 1, logrq);
                        configGroupEntity = null;
                    }
                }


                if (configGroupEntity != null)
                {
                    result = ParseBgiLine(@"→ 开始执行(?:地图追踪任务|JS脚本): ""(.+?)""", logstr);
                    if (result.Item1)
                    {
                        configTask = new();
                        configTask.Name = result.Item2[1];
                        configTask.StartDate = ParsePreDataTime(logLines, i - 1, logrq);
                        configGroupEntity.ConfigTaskList.Add(configTask);
                    }

                    if (configTask != null)
                    {
                        
                        if (logstr.Contains("This tracking script did not complete normally!"))
                        {
                            configTask.Fault.PathingSuccessEnd = false;
                        }
                        
                        //Go to the Seven Heavens Statue to Resurrection
                        if (logstr.EndsWith("Go to the Seven Heavens Statue to Resurrection"))
                        {
                            configTask.Fault.ReviveCount++;
                        }

                        //Transmission failed, retry n times
                        result = ParseBgiLine(@"传送失败，重试 (\d+) 次", logstr);
                        if (result.Item1)
                        {
                            configTask.Fault.TeleportFailCount = int.Parse(result.Item2[1]);

                        }

                        //The battle ends after timeout
                        if (logstr == "The battle ends after timeout")
                        {
                            configTask.Fault.BattleTimeoutCount++;
                        }

                        //Try the route again or abandon the route!
                        if (logstr.EndsWith("Try the route again or abandon the route!"))
                        {
                            configTask.Fault.RetryCount++;
                        }

                        //Suspected to be stuck, try to get out...
                        if (logstr == "Suspected to be stuck, try to get out...")
                        {
                            configTask.Fault.StuckCount++;
                        }

                        //One or more errors occurred
                        result = ParseBgiLine(@"执行脚本时发生异常: ""(.+?)""", logstr);
                        if (result.Item1)
                        {
                            configTask.Fault.ErrCount++;
                        }

                        if (logstr.StartsWith("→ Script execution ends: \'" + configTask.Name + "\""))
                        {
                            configTask.EndDate = ParsePreDataTime(logLines, i - 1, logrq);
                            configTask = null;
                        }

                        result = ParseBgiLine(@"交互或拾取：""(.+?)""", logstr);
                        if (result.Item1)
                        {
                            configTask.AddPick(result.Item2[1]);
                        }
                        
                    }
                }


            }
            foreach (var groupEntity in configGroupEntities)
            {
                //No matter what, give an end time
                if (groupEntity is { EndDate: null })
                {
                    if (groupEntity.ConfigTaskList.Count > 0)
                    {
                        ConfigTask ct = groupEntity.ConfigTaskList[^1];
                        if (ct != null)
                        {
                            groupEntity.EndDate = ct.EndDate ?? ct.StartDate;
                        }
                    }

                }
            }


            return configGroupEntities;
        }

        private static (bool, List<string>) ParseBgiLine(string pattern, string str)
        {
            Match match = Regex.Match(str, pattern);
            if (match.Success)
            {
                return (true, match.Groups.Cast<Group>().Select(g => g.Value).ToList());
            }

            return (false, []);
        }

        private static DateTime? ParsePreDataTime(List<(string, string)> list, int index, string logrq)
        {
            if (index < 0)
            {
                return null;
            }

            (bool, List<string>) result = ParseBgiLine(@"\[(\d{2}:\d{2}:\d{2})\.\d+\]", list[index].Item1);
            if (result.Item1)
            {
                DateTime dateTime = DateTime.ParseExact(logrq + " " + result.Item2[1], "yyyy-MM-dd HH:mm:ss", null);
                return dateTime;
            }

            return null;
        }

        public class ConfigGroupEntity
        {
            //Configuration group name
            public string Name { get; set; }

            //start date
            public DateTime? StartDate { get; set; }

            //end date
            public DateTime? EndDate { get; set; }

            //Configure character list xxx.json
            public List<ConfigTask> ConfigTaskList { get; set; } = new();
            
            public class ConfigTask
            {
                public bool IsMerger { get; set; } = false;
                public string Name { get; set; }

                //start date
                public DateTime? StartDate { get; set; }

                //end date
                public DateTime? EndDate { get; set; }

                //pick up dictionary
                public Dictionary<string, int> Picks { get; set; } = new();

                

                public void AddPick(string val)
                {
                    if (!Picks.ContainsKey(val))
                    {
                        Picks.Add(val, 0);
                    }

                    Picks[val] = Picks[val] + 1;
                }

                public FaultScenario Fault { get; set; } = new();

                public class FaultScenario
                {
                    public bool PathingSuccessEnd { get; set; } = true;
                    //Number of resurrections
                    public int ReviveCount { get; set; } = 0;

                    //Number of failed transmissions
                    public int TeleportFailCount { get; set; } = 0;

                    //Number of suspected stucks
                    public int StuckCount { get; set; } = 0;

                    //Number of retries
                    public int RetryCount { get; set; } = 0;

                    //Combat timeout
                    public int BattleTimeoutCount { get; set; } = 0;

                    //Number of exception occurrences
                    public int ErrCount { get; set; } = 0;
                }

            }
        }

        public static List<(string FileName, string Date)> GetLogFiles(string folderPath)
        {
            // Define the returned list of tuples
            var result = new List<(string FileName, string Date)>();

            // Check if the folder exists
            if (!Directory.Exists(folderPath))
            {
                Console.WriteLine("The specified folder does not exist.");
                return result;
            }

            // Define regular expressions for file name matching
            string pattern = @"^better-genshin-impact(\d{8})(_\d{3})*\.log$";
            Regex regex = new Regex(pattern);

            // Iterate through all files in a folder
            var files = Directory.GetFiles(folderPath);
            foreach (var file in files)
            {
                string fileName = Path.GetFileName(file);

                // Check if filename matches pattern
                var match = regex.Match(fileName);
                if (match.Success)
                {
                    string dateString = match.Groups[1].Value;

                    // Try formatting the date string as yyyy-MM-dd
                    if (DateTime.TryParseExact(dateString, "yyyyMMdd", null, DateTimeStyles.None,
                            out DateTime parsedDate))
                    {
                        result.Add((folderPath + "\\" + fileName, parsedDate.ToString("yyyy-MM-dd")));
                    }
                }
            }

            // Sort by date
            result = result.OrderBy(r => r.Date).ToList();

            return result;
        }

        public static string TaskNameRender (string taskName, bool enable , bool success)
        {
            if (enable && !success)
            {
                return $"<span style='color:red;'>{taskName}</span>";
            }
            return taskName;
        }

        public static string ConvertSecondsToTime(double totalSeconds)
        {
            if (totalSeconds < 0)
                throw new ArgumentException("Seconds cannot be negative.");

            int hours = (int)(totalSeconds / 3600);
            int minutes = (int)((totalSeconds % 3600) / 60);
            double seconds = totalSeconds % 60;

            string result = "";
            if (hours > 0)
            {
                result += $"{hours}Hours";
            }

            if (minutes > 0 || hours > 0)
            {
                result += $"{minutes}min";
            }

            if (seconds > 0 || (hours == 0 && minutes == 0))
            {
                // Determine whether to retain decimals based on whether there is 0 after the decimal point
                if (seconds % 1 == 0)
                {
                    result += $"{(int)seconds} seconds";
                }
                else
                {
                    result += $"{seconds:F2} seconds"; // Keep to two decimal places
                }
            }

            return result;
        }

        // Get the corresponding "custom day" based on the time, that is, starting at 4 a.m.
        static DateTime GetCustomDay(string timeStr)
        {
            // Parse string into DateTime object
            DateTime time = DateTime.ParseExact(timeStr, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

            // Get the midnight 00:00 time of the current day
            DateTime midnight = time.Date;

            // Calculate the starting time of a custom "day" (midnight time + 4 hours)
            DateTime customDayStart = midnight.AddHours(4);

            // If the current time is earlier than the start time of the custom day, it belongs to the previous day
            if (time < customDayStart)
            {
                customDayStart = customDayStart.AddDays(-1);
            }

            return customDayStart;
        }

        public static string FormatNumberWithStyle(int a, int b = 3)
        {
            if (a == 0)
            {
                return "";
            }

            // Determine the style based on the condition
            string colorStyle = a >= b ? "color:red;" : string.Empty;

            // Return the formatted HTML string
            return $"<span style=\"font-weight:bold;{colorStyle}\">{a}</span>";
        }

        public static string GetNumberOrEmptyString(int number)
        {
            // If the number is 0, returns an empty string, otherwise returns the string form of the number
            return number == 0 ? string.Empty : number.ToString();
        }

        public static string SubtractFiveSeconds(string inputTime, int seconds)
        {
            try
            {
                // Parse the input string into a DateTime
                DateTime parsedTime = DateTime.ParseExact(inputTime, "yyyy-MM-dd HH:mm:ss", null);

                // subtract 5 seconds
                DateTime resultTime = parsedTime.AddSeconds(-seconds);

                // Convert back to a string in the specified format and return
                return resultTime.ToString("yyyy-MM-dd HH:mm:ss");
            }
            catch (FormatException)
            {
                return "Invalid input time format. Please use 'yyyy-MM-dd HH:mm:ss'.";
            }
        }

        public static string GenerHtmlByConfigGroupEntity(
            List<ConfigGroupEntity> configGroups,
            GameInfo? gameInfo,
            LogParseConfig.ScriptGroupLogParseConfig scriptGroupLogParseConfig)
        {
            //Remove empty records
            configGroups.RemoveAll(group => group.ConfigTaskList == null || group.ConfigTaskList.Count == 0);
            if (scriptGroupLogParseConfig.MergerStatsSwitch)
            {
                configGroups = new ConfigGroupMerger().MergeConfigGroups(configGroups);
                configGroups.Reverse();
            }
            
            (string name, Func<ConfigTask, string> value, string sortType)[] colConfigs =
            [
                (name: "Task name", value: task => TaskNameRender(Path.GetFileNameWithoutExtension(task.Name),scriptGroupLogParseConfig.FaultStatsSwitch,task.Fault.PathingSuccessEnd), sortType: "string"),
                (name: "start time", value: task => (task.IsMerger?"<span style='color:blue'>":"")+ (task.StartDate?.ToString("yyyy-MM-dd HH:mm:ss") ?? "")+(task.IsMerger?"</span>":""), sortType: "date"),
                (name: "end time", value: task => task.EndDate?.ToString("yyyy-MM-dd HH:mm:ss") ?? "", sortType: "date"),
                (name: "Task time", value: task => ConvertSecondsToTime((task.EndDate - task.StartDate)?.TotalSeconds ?? 0),
                    sortType: "number")
            ];
            List<(string name, Func<ConfigTask, string> value, string sortType)>
                colConfigList = new();
            colConfigList.AddRange(colConfigs);
            if (scriptGroupLogParseConfig.FaultStatsSwitch)
            {
                colConfigList.Add((name: "Number of resurrections", value: task => FormatNumberWithStyle(task.Fault.ReviveCount),
                    sortType: "number"));
                colConfigList.Add((name: "Number of retries", value: task => FormatNumberWithStyle(task.Fault.RetryCount),
                    sortType: "number"));
                colConfigList.Add((name: "Number of suspected stucks", value: task => FormatNumberWithStyle(task.Fault.StuckCount),
                    sortType: "number"));
                colConfigList.Add((name: "Number of combat timeouts", value: task => FormatNumberWithStyle(task.Fault.BattleTimeoutCount),
                    sortType: "number"));
                colConfigList.Add((name: "Number of failed transmissions", value: task => FormatNumberWithStyle(task.Fault.TeleportFailCount),
                    sortType: "number"));
                colConfigList.Add((name: "Number of exception occurrences", value: task => FormatNumberWithStyle(task.Fault.ErrCount),
                    sortType: "number"));
            }


            var msColConfigs = new (string name, Func<MoraStatistics, string> value, string sortType)[]
            {
                ("Date", ms => ms.Name, "date"),
                ("Number of mobs", ms => GetNumberOrEmptyString(ms.SmallMonsterStatistics), "number"),
                ("小怪详细(摩拉/10)", ms => ms.SmallMonsterDetails, "string"),
                ("Last mob time", ms => ms.LastSmallTime, "date"),
                ("Number of elites", ms => GetNumberOrEmptyString(ms.EliteGameStatistics), "number"),
                ("Elite details", ms => ms.EliteDetails, "string"),
                ("Last elite time", ms => ms.LastEliteTime, "date"),
                ("Total Hoedemora", ms => ms.TotalMoraKillingMonstersMora.ToString(), "number"),
                ("Emergency Get Mora", ms => ms.EmergencyBonus, "number"),
                ("Treasure chest reward (included with dog food)", ms => ms.ChestReward, "number")
            };

            //Hoeing part of new Zeng field
            var col2Configs = new (string name, Func<MoraStatistics, string> value, string sortType)[]
            {
                ("mobs", ms => GetNumberOrEmptyString(ms.SmallMonsterStatistics), "number"),
                ("小怪详细(摩拉/10)", ms => ms.SmallMonsterDetails, "string"),
                ("Elite", ms => GetNumberOrEmptyString(ms.EliteGameStatistics), "number"),
                ("Elite details", ms => ms.EliteDetails, "string"),
                ("hoe demora", ms => ms.TotalMoraKillingMonstersMora.ToString(), "number"),
                (
                    name: "Moras (per second)",
                    value: ms => (ms.TotalMoraKillingMonstersMora /
                            (ms.StatisticsEnd - ms.StatisticsStart)?.TotalSeconds ?? 0)
                        .ToString("F2"),
                    sortType: "number"
                )
            };
            
            
            
            StringBuilder html = new StringBuilder();
            //Parse note data from file
            NotifyHtmlGenerationStatus("Parsing note data...");
            List<ActionItem> actionItems = new();
            if (gameInfo != null)
            {
                actionItems = TravelsDiaryDetailManager.loadAllActionItems(gameInfo, configGroups);
                int hoeingDelay;
                if (int.TryParse(scriptGroupLogParseConfig.HoeingDelay, out hoeingDelay))
                {
                    foreach (var actionItem in actionItems)
                    {
                        actionItem.Time = SubtractFiveSeconds(actionItem.Time, hoeingDelay);
                    }
                }
                
                
            }
            NotifyHtmlGenerationStatus("Generating log analysis content...");
            string htmlContent = GenerHtmlByConfigGroupEntity(configGroups, "Log Analysis", colConfigList.ToArray(),
                col2Configs, actionItems,
                msColConfigs,scriptGroupLogParseConfig);

            // Check HTML content size and save to file if exceeds threshold
            const int maxHtmlSize = 1 * 1024 * 1024; // 1MB threshold, can be adjusted according to actual situation
            if (htmlContent.Length > maxHtmlSize)
            {
                NotifyHtmlGenerationStatus($"Log analysis is larger ({htmlContent.Length / 1024}KB), saving as file...");
                return SaveHtmlToTempFile(htmlContent);
            }
            NotifyHtmlGenerationStatus("Log analysis generation is completed!");
            return htmlContent;
        }

        private static string SaveHtmlToTempFile(string htmlContent)
        {
            try
            {
                // Create temporary folder if it does not exist
                string tempFolder = Global.Absolute(@"log\logparse\");
                if (!Directory.Exists(tempFolder))
                {
                    Directory.CreateDirectory(tempFolder);
                }

                // Create unique filename
                string fileName = $"LogAnalysis_{DateTime.Now:yyyyMMdd_HHmmss}.html";
                string filePath = Path.Combine(tempFolder, fileName);

                // Write HTML content
                File.WriteAllText(filePath, htmlContent, Encoding.UTF8);
                NotifyHtmlGenerationStatus($"The log analysis file has been saved to: .\\log\\logparse\\{fileName}");
                // Returns the URI of the file
                return new Uri(filePath).AbsoluteUri;
            }
            catch (Exception ex)
            {
                NotifyHtmlGenerationStatus($"Error while saving log analysis to temporary file: {ex.Message}");
                Console.WriteLine($"Error while saving log analysis to temporary file: {ex.Message}");
                return htmlContent; // If saving fails, return the original HTML content
            }
        }

        public static string ConcatenateStrings(string a, string b)
        {
            if (string.IsNullOrEmpty(b) || b == "0")
            {
                return "";
            }

            return a + b;
        }

        public static string LogAssertsFileContent(string fileName)
        {
            string filepath = Path.Combine(_assets_dir, fileName);
            return File.ReadAllText(filepath);
        }

        public static string GenerHtmlByConfigGroupEntity(
            List<ConfigGroupEntity> configGroups,
            string title,
            (string name, Func<ConfigTask, string> value, string sortType)[] colConfigs,
            (string name, Func<MoraStatistics, string> value, string sortType)[] col2Configs,
            List<ActionItem> actionItems,
            (string name, Func<MoraStatistics, string> value, string sortType)[] msColConfigs
            ,LogParseConfig.ScriptGroupLogParseConfig scriptGroupLogParseConfig
            )
        {
            StringBuilder html = new StringBuilder();

            // HTML header
            html.AppendLine("<!DOCTYPE html>");
            html.AppendLine("<html lang=\"en\">");
            html.AppendLine("<head>");
            html.AppendLine("    <meta charset=\"UTF-8\">");
            html.AppendLine("    <meta name=\"viewport\" content=\"width=device-width, initial-scale=1.0\">");
            html.AppendLine($"    <title>{title}</title>");
            html.AppendLine("    <style>");
            html.AppendLine(LogAssertsFileContent("log.css"));
            html.AppendLine("    </style>");
            html.AppendLine("    <script>");
            html.AppendLine(LogAssertsFileContent("log.js"));
            html.AppendLine("    </script>");
            html.AppendLine("</head>");
            html.AppendLine("<body>");
            // Modify colspan calculation logic
            int colspan = colConfigs.Length;

            if (actionItems.Count > 0)
            {
                colspan = colspan + col2Configs.Length;
                // Group by time, consider 4am every day as the new day
                var groupedByCustomDay = actionItems.GroupBy(item => GetCustomDay(item.Time))
                    .OrderBy(group => group.Key)
                    .Reverse().ToList();

                html.AppendLine("<h2>按日摩拉收益统计</h2>");
                html.AppendLine("<div class=\"sticky-table\">");
                html.AppendLine("<table>");
                html.AppendLine("    <thead>");
                html.AppendLine("    <tr class=\"sticky-header\">");
                foreach (var item in msColConfigs)
                {
                    html.AppendLine($"        <th data-sort-type=\"{item.sortType}\">{item.name}</th>");
                }
                html.AppendLine("    </tr>");
                html.AppendLine("    </tr>");
                html.AppendLine("</thead>");
                html.AppendLine("<tbody>");

                foreach (var group in groupedByCustomDay)
                {
                    //Statistics by day
                    MoraStatistics ms = new MoraStatistics();
                    ms.Name = group.Key.ToString("yyyy-MM-dd");
                    ms.ActionItems.AddRange(group.ToList());
                    html.AppendLine("    <tr>");
                    foreach (var item in msColConfigs)
                    {
                        html.AppendLine($"        <td >{item.value.Invoke(ms)}</td>");
                    }

                    html.AppendLine("    </tr>");
                }

                html.AppendLine("</tbody>");
                html.AppendLine("</table>");
                html.AppendLine("</div>");
            }

            MoraStatistics allms = new MoraStatistics();
            allms.ActionItems.AddRange(actionItems);

            
            // Traverse each configuration group to generate a table
            foreach (var group in configGroups)
            {
                TimeSpan? timeDiff = group.EndDate - group.StartDate;
                double totalSeconds = timeDiff?.TotalSeconds ?? 0;
                MoraStatistics groupms = allms.GetFilterMoraStatistics(item =>
                    {
                        DateTime dt = DateTime.Parse(item.Time);
                        if (dt >= group.StartDate && dt <= group.EndDate)
                        {
                            return true;
                        }

                        return false;
                    }
                );
                groupms.StatisticsStart = group.StartDate;
                groupms.StatisticsEnd = group.EndDate;
                html.AppendLine($"<h2>Configuration group:{group.Name}</h2>");
                html.AppendLine(
                    $"<h3>{group.StartDate?.ToString("yyyy-MM-dd HH:mm:ss")}-{group.EndDate?.ToString("yyyy-MM-dd HH:mm:ss")}</h3>");
                html.AppendLine($"<h3>Time consuming{ConvertSecondsToTime(totalSeconds)}</h3>");
                html.AppendLine("<div class=\"sticky-table\">");
                html.AppendLine("<table>");
                html.AppendLine("    <thead>");
                html.AppendLine("    <tr class=\"sticky-header\">");
                foreach (var col in colConfigs)
                {
                    html.AppendLine($"        <th data-sort-type=\"{col.sortType}\">{col.name}</th>");
                }
                if (actionItems.Count > 0)
                {
                    foreach (var col in col2Configs)
                    {
                        html.AppendLine($"        <th data-sort-type=\"{col.sortType}\">{col.name}</th>");
                    }
                }
                html.AppendLine("    </tr>");
                html.AppendLine("    </thead>");
                html.AppendLine("    <tbody>");

                // Merge Picks from all tasks
                Dictionary<string, int> mergedPicks = new Dictionary<string, int>();
                foreach (var task in group.ConfigTaskList)
                {
                    foreach (var pick in task.Picks)
                    {
                        if (!mergedPicks.ContainsKey(pick.Key))
                        {
                            mergedPicks[pick.Key] = 0;
                        }

                        mergedPicks[pick.Key] += pick.Value;
                    }

                    // task line
                    timeDiff = task.EndDate - task.StartDate;
                    totalSeconds = timeDiff?.TotalSeconds ?? 0;
                    html.AppendLine("    <tr>");

                    // Modify the style of the first column (name column)
                    for (int i = 0; i < colConfigs.Length; i++)
                    {
                        var item = colConfigs[i];
                        if (i == 0) // name column
                        {
                            html.AppendLine(
                                $"        <td class=\"main-row-name\" rowspan=\"2\">{item.value.Invoke(task)}</td>");
                        }
                        else
                        {
                            html.AppendLine($"        <td>{item.value.Invoke(task)}</td>");
                        }
                    }

                    if (actionItems.Count > 0)
                    {
                        MoraStatistics configTaskMs = groupms.GetFilterMoraStatistics(item =>
                            {
                                DateTime dt = DateTime.Parse(item.Time);
                                if (dt >= task.StartDate && dt <= task.EndDate)
                                {
                                    return true;
                                }

                                return false;
                            }
                        );
                        configTaskMs.StatisticsStart = task.StartDate;
                        configTaskMs.StatisticsEnd = task.EndDate;

                        foreach (var item in col2Configs)
                        {
                            html.AppendLine($"        <td>{item.value.Invoke(configTaskMs)}</td>");
                        }
                    }

                    html.AppendLine("    </tr>");

                    // Add a subsidiary row to display the pickups for this quest
                    var taskSortedPicks = task.Picks.OrderByDescending(p => p.Value)
                        .Select(p => $"{p.Key} ({p.Value})");

                    html.AppendLine("    <tr class=\"sub-row\">");
                    // The first column is skipped because rowspan="2" is already used in the main row
                    // Calculate the actual colspan value
                    int actualColspan = colConfigs.Length - 1;
                    if (actionItems.Count > 0)
                    {
                        actualColspan += col2Configs.Length;
                    }

                    html.AppendLine(
                        $"        <td colspan=\"{actualColspan}\">Pick-ups:{string.Join(", ", taskSortedPicks)}</td>");
                    html.AppendLine("    </tr>");
                }

                // Sort Picks in descending order by Value
                var sortedPicks = mergedPicks.OrderByDescending(p => p.Value)
                    .Select(p => $"{p.Key} ({p.Value})");

                // Modify the pickup line to add the ignore-sort class
                html.AppendLine("    <tr class=\"ignore-sort\">");
                html.AppendLine($"        <td colspan=\"{colspan}\">Pick-ups:{string.Join(", ", sortedPicks)}</td>");
                html.AppendLine("    </tr>");

                if (actionItems.Count > 0)
                {
                    html.AppendLine("    <tr class=\"ignore-sort\">");
                    html.AppendLine(
                        $"        <td colspan=\"{colspan}\">Total hoeing:{ConcatenateStrings("Monster:", groupms.SmallMonsterStatistics.ToString()) +
                                                                  /*ConcatenateStrings(",The last mob hangs on ", groupms.LastSmallTime) +*/
                                                                  ConcatenateStrings(",The number of elite monsters:", groupms.EliteGameStatistics.ToString()) +
                                                                  ConcatenateStrings(", elite details:", groupms.EliteDetails) +
                                                                  /*ConcatenateStrings(",The last elite hangs on", groupms.LastEliteTime) +*/
                                                                  ConcatenateStrings(",Total hoe demoras:", groupms.TotalMoraKillingMonstersMora.ToString()) +
                                                                  ConcatenateStrings(", molas per second", (groupms.TotalMoraKillingMonstersMora / (groupms.StatisticsEnd - groupms.StatisticsStart)?.TotalSeconds ?? 0).ToString("F2"))}");
                    html.AppendLine("    </tr>");

                }
                html.AppendLine("</table>");
                html.AppendLine("</div>"); // Close sticky-table div
            }

            // HTML tail
            html.AppendLine("</body>");
            html.AppendLine("</html>");

            return html.ToString();
        }



        public static void WriteConfigFile(LogParseConfig config)
        {
            var options = new JsonSerializerOptions
            {
                WriteIndented = true // Enable formatting (indentation)
            };
            var content = JsonSerializer.Serialize(config, options);
            string directoryPath = Path.GetDirectoryName(_configPath);

            if (!Directory.Exists(directoryPath))
            {
                // If the folder does not exist, create the folder
                Directory.CreateDirectory(directoryPath);
            }

            File.WriteAllText(_configPath, content);
        }

        public static LogParseConfig LoadConfig()
        {
            LogParseConfig? config = null;
            if (File.Exists(_configPath))
            {
                try
                {
                    config = JsonSerializer.Deserialize<LogParseConfig>(File.ReadAllText(_configPath)) ??
                             throw new NullReferenceException();
                }
                catch (NullReferenceException)
                {
                    Toast.Warning("Failed to read log analysis configuration file!");
                    config = new LogParseConfig();
                }
            }
            else
            {
                config = new LogParseConfig();
            }

            return config;
        }
    }
}
