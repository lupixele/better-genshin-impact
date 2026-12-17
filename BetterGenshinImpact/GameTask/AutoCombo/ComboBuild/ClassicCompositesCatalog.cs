using CsTrees;
using CsTrees.Composites;
using CsTrees.FluentBuilder;
using System.Collections.Generic;
using System.ComponentModel;

namespace BetterGenshinImpact.GameTask.AutoCombo.ComboBuild
{
    /// <summary>
    /// Classic Composite Node Catalog
    /// The factory method will be converted into an LLM tool call method by the CsTrees.MEAI source generator.
    /// [Description] is the semantic description of the combined node visible to LLM
    /// </summary>
    internal class ClassicCompositesCatalog : IBehaviourCatalog
    {
        [Description("Opens a Sequence scope. The sequence executes the child nodes in order, succeeding when all succeed, and failing if any one fails. Used for the process of 'do A first and then do B'. The child node that was RUNNING in the last tick will be used as the starting point, skipping the previous child nodes.")]
        public Sequence Sequence([Description("Node name")] string name, IEnumerable<Behaviour> children) => new Sequence(name, true, children);

        [Description("Opens a Selector scope. The selector tries child nodes in order, succeeding if the first succeeds and failing if all fail. Alternative logic for 'try A, if that fails, try B'. The child node that was RUNNING in the last tick will be used as the starting point, skipping the previous child nodes.")]
        public Selector Selector([Description("Node name")] string name, IEnumerable<Behaviour> children) => new Selector(name, true, children);

        [Description("Opens a ParallelAll (parallel) scope. Execute all child nodes in parallel at the same time until all succeed.")]
        public Parallel ParallelAll([Description("Node name")] string name, IEnumerable<Behaviour> children) => new Parallel(name, new ParallelPolicy.SuccessOnAll(), children);

        [Description("Opens a ParallelOne (parallel) scope. Execute all child nodes in parallel at the same time, and any success is considered a success.")]
        public Parallel ParallelOne([Description("Node name")] string name, IEnumerable<Behaviour> children) => new Parallel(name, new ParallelPolicy.SuccessOnOne(), children);
    }
}
