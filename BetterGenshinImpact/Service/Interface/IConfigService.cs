using BetterGenshinImpact.Core.Config;

namespace BetterGenshinImpact.Service.Interface
{
    public interface IConfigService
    {
        AllConfig Get();

        /// <summary>
        /// Synchronize disk writing immediately
        /// </summary>
        void Save();

        /// <summary>
        /// Immediately synchronize disk writing when there are unsaved changes (called before exiting, restarting, or starting other instances)
        /// </summary>
        void Flush();

        AllConfig Read();

        void Write(AllConfig config);
    }
}
