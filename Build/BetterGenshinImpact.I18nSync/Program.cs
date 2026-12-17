using System.Text;

namespace BetterGenshinImpact.I18nSync;

internal static class Program
{
    private const int SuccessExitCode = 0;
    private const int OutOfSyncExitCode = 1;
    private const int ErrorExitCode = 2;

    public static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        try
        {
            var options = CliOptions.Parse(args);
            if (options.ShowHelp)
            {
                PrintHelp();
                return SuccessExitCode;
            }

            var projectDirectory = ResolveProjectDirectory(options.ProjectDirectory);
            var scanResult = I18nScanner.Scan(projectDirectory);
            var plans = I18nJsonSynchronizer.CreatePlans(projectDirectory, options.ExtraI18nDirectories, scanResult.Keys, options.AddOnly);

            Console.WriteLine($"Scanned {scanResult.XamlFileCount} XAML files and {scanResult.CodeFileCount} C# files and found {scanResult.Keys.Count} i18n Keys.");
            Console.WriteLine(options.AddOnly ? "Mode: Supplement only, keep obsolete Key." : "Mode: Supplement and delete obsolete keys." );

            foreach (var plan in plans)
            {
                var obsoleteAction = options.AddOnly ? "reserve" : "Delete";
                Console.WriteLine(
                    $"{Path.GetRelativePath(Environment.CurrentDirectory, plan.FilePath)}: Supplementary {plan.MissingKeys.Count}, {obsoleteAction} {plan.ObsoleteKeys.Count}" +
                    (plan.RequiresWrite ? "。" : ", no need to modify."));
            }

            var changedPlans = plans.Where(plan => plan.RequiresWrite).ToArray();
            if (options.Check)
            {
                if (changedPlans.Length == 0)
                {
                    Console.WriteLine("Multilingual files are synced.");
                    return SuccessExitCode;
                }

                Console.Error.WriteLine("Multi-language files are not synchronized. Please run the synchronization command and submit the changes.");
                return OutOfSyncExitCode;
            }

            foreach (var plan in changedPlans)
            {
                I18nJsonSynchronizer.Write(plan);
            }

            Console.WriteLine(changedPlans.Length == 0
                ? "Multilingual files do not need to be modified."
                : $"{changedPlans.Length} multilingual files updated.");
            return SuccessExitCode;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"i18n sync failed: {exception.Message}");
            return ErrorExitCode;
        }
    }

    private static string ResolveProjectDirectory(string? configuredPath)
    {
        var path = configuredPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            path = File.Exists(Path.Combine(Environment.CurrentDirectory, "BetterGenshinImpact.csproj"))
                ? Environment.CurrentDirectory
                : Path.Combine(Environment.CurrentDirectory, "BetterGenshinImpact");
        }

        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(Path.Combine(fullPath, "BetterGenshinImpact.csproj")))
        {
            throw new DirectoryNotFoundException($"Not a valid BetterGenshinImpact project directory: {fullPath}");
        }

        return fullPath;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
                          BetterGenshinImpact.I18nSync

                          用法：
                            dotnet run --project Build/BetterGenshinImpact.I18nSync -- [选项]

                          选项：
                            --project <目录>  BetterGenshinImpact 项目目录
                            --extra-i18n-dir <目录>
                                             额外同步的语言目录（如语言插件的 I18n 目录），可重复
                            --add-only       只补充缺少的 Key，不删除废弃 Key
                            --check          只检查，不写入文件；不同步时返回退出码 1
                            -h, --help       显示帮助

                          默认行为：补充缺少的 Key，并删除废弃 Key。
                          """);
    }

    private sealed record CliOptions(
        string? ProjectDirectory,
        IReadOnlyList<string> ExtraI18nDirectories,
        bool AddOnly,
        bool Check,
        bool ShowHelp)
    {
        public static CliOptions Parse(IReadOnlyList<string> args)
        {
            string? projectDirectory = null;
            var extraI18nDirectories = new List<string>();
            var addOnly = false;
            var check = false;
            var showHelp = false;

            for (var index = 0; index < args.Count; index++)
            {
                switch (args[index])
                {
                    case "--project":
                        if (++index >= args.Count)
                        {
                            throw new ArgumentException("The project directory must be provided after --project.");
                        }

                        projectDirectory = args[index];
                        break;
                    case "--extra-i18n-dir":
                        if (++index >= args.Count)
                        {
                            throw new ArgumentException("The language directory must be provided after --extra-i18n-dir.");
                        }

                        extraI18nDirectories.Add(args[index]);
                        break;
                    case "--add-only":
                        addOnly = true;
                        break;
                    case "--check":
                        check = true;
                        break;
                    case "-h":
                    case "--help":
                        showHelp = true;
                        break;
                    default:
                        throw new ArgumentException($"Unknown parameters:{args[index]}");
                }
            }

            return new CliOptions(projectDirectory, extraI18nDirectories, addOnly, check, showHelp);
        }
    }
}
