using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Helpers;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.GameTask.LogParse;

public class TravelsDiaryDetailManager
{
    public static List<(int year, int month)> GetInvolvedMonths(List<LogParse.ConfigGroupEntity> configGroups)
    {
        // HashSet is used to store unique years and months
        HashSet<(int year, int month)> involvedMonths = new HashSet<(int year, int month)>();

        foreach (var group in configGroups)
        {
            // If StartDate has a value, add the corresponding year and month
            if (group.StartDate.HasValue)
            {
                involvedMonths.Add((group.StartDate.Value.Year, group.StartDate.Value.Month));
            }

            // If EndDate has a value, add the corresponding year and month
            if (group.EndDate.HasValue)
            {
                involvedMonths.Add((group.EndDate.Value.Year, group.EndDate.Value.Month));
            }
        }

        // Returns a list sorted by year and month
        return involvedMonths.OrderBy(m => m.year).ThenBy(m => m.month).ToList();
    }

    public static string basePath = Global.Absolute(@"log\logparse");

    public static List<ActionItem> loadAllActionItems(GameInfo gameInfo, List<LogParse.ConfigGroupEntity> configGroups)
    {
      return loadAllActionItems(gameInfo,GetInvolvedMonths(configGroups));
    }

    public static List<ActionItem> loadAllActionItems(GameInfo gameInfo,List<(int year, int month)> ms)
    {
        //List<(int year, int month)> ms = GetInvolvedMonths(configGroups);
        string tddPath = Global.Absolute(@$"{basePath}\{gameInfo.GameUid}\travelsdiarydetail");
        List<ActionItem> actionItems = new List<ActionItem>();
        foreach (var m in ms)
        {
            string tddfile = Global.Absolute($@"{tddPath}\{m.year}_{m.month}.json");
            if (File.Exists(tddfile))
            {
                var _temp = JsonSerializer.Deserialize<ApiResponse<ActionItem>>(File.ReadAllText(tddfile));
                if (_temp != null)
                {
                    //Statistical rewards for killing monsters or emergencies
                    actionItems.AddRange(_temp.Data.List.Where(item => item.ActionId == 37 || item.ActionId == 28 || item.ActionId == 39));
                }
            }
        }

        return actionItems.OrderBy(m => DateTime.Parse(m.Time)).ToList();
    }

    /*
     * Incremental update, Miyoushe Notes and Mora Records
     */
    public static async Task<GameInfo> UpdateTravelsDiaryDetailManager(string cookie)
    {
        List<(int year, int month)> months = GetCurrentAndPreviousTwoMonths();
        months.Reverse();

        YsClient ys = new YsClient();
        ApiResponse<GameInfo> apiResponse;
        try
        {
            apiResponse = await ys.GetGenshinGameRolesAsync(cookie);
        }
        catch (NoLoginException)
        {
            Toast.Warning("The cookie is not logged in or has expired. Please obtain it again and try again.");

            throw;
        }

        if (apiResponse.Data?.List == null || apiResponse.Data.List.Count == 0)
        {
            throw new InvalidOperationException("The cookie is available, but the bound Genshin Impact character is not found.");
        }

        GameInfo gameInfo = apiResponse.Data.List[0];
        string tddPath = Global.Absolute(@$"{basePath}\{gameInfo.GameUid}\travelsdiarydetail");

        try
        {
            for (int i = 0; i < months.Count; i++)
            {
                var month = months[i];
                string tddfile = Global.Absolute($@"{tddPath}\{month.year}_{month.month}.json");
                var fileExists = File.Exists(tddfile);

                //File exists, perform incremental update
                if (i > 0 && fileExists)
                {
                    bool canUpdate = true;
                    //If it was updated last month this month, it will no longer be updated.
                    if (i == 1 && IsFileModifiedThisMonth(tddfile))
                    {
                        canUpdate = false;
                    }

                    if (canUpdate)
                    {
                        // Read file contents
                        string jsonString2 = File.ReadAllText(tddfile);
                        //File content
                        var _temp = JsonSerializer.Deserialize<ApiResponse<ActionItem>>(jsonString2);
                        ActionItem? lastItem = _temp?.Data?.List is { Count: > 0 } ? _temp.Data.List[0] : null;
                        var _temp2 = await ys.GetTravelsDiaryDetailAsync(gameInfo, cookie, month.month, 2, 100, default,
                            lastItem);
                        if (_temp2.Data?.List == null)
                        {
                            continue;
                        }

                        if (_temp?.Data?.List != null)
                        {
                            _temp2.Data.List.AddRange(_temp.Data.List);
                        }
                        writeFile(tddfile, _temp2);
                    }
                }

                //File does not exist, full update
                if (!fileExists)
                {
                    var _temp2 = await ys.GetTravelsDiaryDetailAsync(gameInfo, cookie, month.month, 2);
                    writeFile(tddfile, _temp2);
                    Toast.Information($"{month.year}_{month.month}Data acquisition successful!");

                }
                /*else
                {
                    var _temp = JsonSerializer.Deserialize<ApiResponse<ActionItem>>(File.ReadAllText(tddfile));

                }*/
            }
        }
        catch (NoLoginException e)
        {
            Toast.Warning("Token is not logged in, please log in again to obtain it. The latest data will not be updated this time!");


        }

        return gameInfo;
    }

    static void writeFile(string path, ApiResponse<ActionItem> apiResponse)
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true // Enable formatting (indentation)
        };
        string jsonString = JsonSerializer.Serialize(apiResponse, options);
        string directory = Path.GetDirectoryName(path);

        // If the directory does not exist, create it
        if (!Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // Write formatted JSON to file
        File.WriteAllText(path, jsonString);
    }

    static bool IsFileModifiedThisMonth(string filePath)
    {
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException("file not found", filePath);
        }

        // File.GetLastWriteTime returns a DateTime of type DateTimeKind.Local
        DateTimeOffset lastModified =
            new DateTimeOffset(File.GetLastWriteTime(filePath)).ToOffset(ServerTimeHelper.GetServerTimeOffset());
        
        // Get the start and end dates of the current month
        DateTimeOffset now = ServerTimeHelper.GetServerTimeNow();
        DateTimeOffset startOfMonth = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, now.Offset);
        DateTimeOffset endOfMonth = startOfMonth.AddMonths(1).AddDays(-1);

        // Determine whether the file was last modified in this month
        return lastModified >= startOfMonth && lastModified <= endOfMonth;
    }

    static List<(int year, int month)> GetCurrentAndPreviousTwoMonths()
    {
        List<(int year, int month)> months = new List<(int year, int month)>();
        DateTimeOffset now = ServerTimeHelper.GetServerTimeNow();

        for (int i = 0; i < 3; i++)
        {
            int year = now.Year;
            int month = now.Month - i;

            // If month is less than 1, move forward one year and adjust the month
            if (month < 1)
            {
                month += 12;
                year -= 1;
            }

            months.Add((year, month));
        }

        return months;
    }

    public static string generHtmlMessage()
    {
        string htmlContent = @"
                        <!DOCTYPE html>
                        <html lang='zh'>
                        <head>
                            <meta charset='UTF-8'>
                            <meta name='viewport' content='width=device-width, initial-scale=1.0'>
                            <title>锄地统计说明</title>
                            <style>
                                body { font-family: Arial, sans-serif; margin: 20px; }
                                .content { padding: 20px; border-radius: 8px; box-shadow: 0 2px 8px rgba(0, 0, 0, 0.1); }
                                h1 { font-size: 24px; color: #333; }
                                p { font-size: 16px; color: #555; line-height: 1.6; }
                                a { color: #007bff; text-decoration: none; }
                                a:hover { text-decoration: underline; }
                                .cookie-input { margin-top: 15px; padding: 8px; width: 100%; max-width: 300px; border: 1px solid #ccc; border-radius: 4px; }
                            </style>
                        </head>
                        <body>
                            <div class='content'>
                                <h1>锄地统计说明</h1>
                                <p>锄地统计基于米游社旅行札记（不实时，有误差但不大），需要获取米游社cookie，参照下面地址获取：</p>
                                <p><a href='https://www.bilibili.com/video/BV1Cr4y1e7wJ' target='_blank'>点此查看如何获取米游社Cookie</a></p>
                                <p>PC端获取一样，登录后，按F12，输入上面页面中的代码(javascript:(function(){prompt('', document.cookie)})();)，能更快的拿到。</p>
                                <p>按步骤获取cookie，填入前面文本框。一次可管好多天，如果提示未登录，再次获取即可。</p>
                                <p>首次获取是全量获取最近3个月的数据，会比较慢，后续增量更新会快。</p>
                            </div>
                        </body>
                        </html>";
        return htmlContent;
    }
}