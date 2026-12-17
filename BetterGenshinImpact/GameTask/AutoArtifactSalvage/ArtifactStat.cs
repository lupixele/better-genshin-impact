using System.Text;

namespace BetterGenshinImpact.GameTask.AutoArtifactSalvage
{
    /// <summary>
    /// Holy relic numerical panel information
    /// </summary>
    public class ArtifactStat
    {
        public ArtifactStat(string name, ArtifactAffix mainAffix, ArtifactAffix[] minorAffix, int level)
        {
            Name = name;
            MainAffix = mainAffix;
            MinorAffixes = minorAffix;
            Level = level;
        }

        /// <summary>
        /// Name
        /// </summary>
        public string Name { get; private set; }

        /// <summary>
        /// Main entry
        /// </summary>
        public ArtifactAffix MainAffix { get; private set; }

        /// <summary>
        /// Array of adverb entries
        /// </summary>
        public ArtifactAffix[] MinorAffixes { get; private set; }

        /// <summary>
        /// grade
        /// </summary>
        public int Level { get; private set; }

        // PS: The type and quality of the holy relic can be known through the identification icon before clicking to view, so there is no need to obtain it in this model class.

        /// <summary>
        /// Generate a manually spliced ​​member structure representation string
        /// </summary>
        /// <returns></returns>
        public string ToStructuredString()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("Properties").Append('\n');
            sb.Append("├─").Append("Name: ").Append(this.Name).Append('\n');
            sb.Append("├─").Append("MainAffix: ").Append(this.MainAffix.Type).Append(", ").Append(this.MainAffix.Value).Append('\n');
            sb.Append("├─").Append("MinorAffixes: ").Append('\n');
            for (int i = 0; i < this.MinorAffixes.Length; i++)
            {
                sb.Append('│').Append('\t').Append(i == this.MinorAffixes.Length - 1 ? "└─" : "├─").Append($"[{i}]: ").Append(this.MinorAffixes[i].Type).Append(", ").Append(this.MinorAffixes[i].Value);
                if (this.MinorAffixes[i].IsUnactivated) {
                    sb.Append(", Unactivated");
                }
                sb.Append('\n');
            }
            sb.Append("└─").Append("Level: ").Append(this.Level);
            return sb.ToString();
        }
    }
}
