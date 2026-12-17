using System.ComponentModel;

namespace BetterGenshinImpact.GameTask.AutoArtifactSalvage
{
    public enum RecognitionFailurePolicy
    {
        [Description("jump over")]
        Skip,
        [Description("termination")]
        Abort
    }
}
