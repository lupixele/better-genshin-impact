using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.Core.Input;
using BetterGenshinImpact.Service;
using System.Threading;

namespace BetterGenshinImpact.GameTask.Macro
{
    public class TurnAroundMacro
    {
        /// <summary>
        /// Configure root. Static methods that have no creator can pass parameters and temporarily read the configuration root (see section 5 of task-context-removal.md)
        /// </summary>
        private static AllConfig Config => ConfigService.Config!;

        public static void Done()
        {
            if (Config.MacroConfig.RunaroundMouseXInterval == 0)
            {
                Config.MacroConfig.RunaroundMouseXInterval = 1;
            }

            InputHub.Foreground.Mouse.MoveMouseBy(Config.MacroConfig.RunaroundMouseXInterval, 0);
            Thread.Sleep(Config.MacroConfig.RunaroundInterval);
        }
    }
}
