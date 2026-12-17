using BetterGenshinImpact.GameTask.Model;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace BetterGenshinImpact.GameTask.AutoArtifactSalvage
{
    /// <summary>
    /// Relic decomposition task parameters. JSON round-trip is available; the game language is provided by the base class and does not participate in JSON.
    /// </summary>
    public class AutoArtifactSalvageTaskParam : BaseTaskParam
    {
        /// <summary>
        /// Use default values ​​to create parameters: decompose 4 stars and below, only do quick decomposition, do not filter one by one. Used for JSON deserialization and task scheduling.
        /// </summary>
        public AutoArtifactSalvageTaskParam() : this(4, null, null, null, null)
        {
        }

        public AutoArtifactSalvageTaskParam(int star, string? javaScript, string? artifactSetFilter, int? maxNumToCheck, RecognitionFailurePolicy? recognitionFailurePolicy, CultureInfo? cultureInfo = null) : base(cultureInfo)
        {
            Star = star;
            JavaScript = javaScript;
            ArtifactSetFilter = artifactSetFilter;
            MaxNumToCheck = maxNumToCheck;
            RecognitionFailurePolicy = recognitionFailurePolicy;
        }

        /// <summary>
        /// Maximum star rating for quick decomposition: options above this star rating are canceled after quick selection (quick selection itself can contain up to 4 stars).
        /// </summary>
        public int Star { get; set; }

        /// <summary>
        /// JavaScript used to filter 5-star holy relics one by one; only do quick decomposition when empty.
        /// </summary>
        public string? JavaScript { get; set; }

        /// <summary>
        /// For package filtering conditions, check the package names included before filtering one by one.
        /// </summary>
        public string? ArtifactSetFilter { get; set; }

        /// <summary>
        /// The maximum number of relics to check when filtering one by one; required when JavaScript is set.
        /// </summary>
        public int? MaxNumToCheck { get; set; }

        /// <summary>
        /// Identifies the failed handling policy when filtering by filter; required when JavaScript is set.
        /// </summary>
        public RecognitionFailurePolicy? RecognitionFailurePolicy { get; set; }
    }
}
