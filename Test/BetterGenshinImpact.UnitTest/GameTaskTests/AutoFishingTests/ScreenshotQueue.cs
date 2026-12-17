using BetterGenshinImpact.GameTask.Model.Area;
using CsTrees;
using CsTrees.Blackboard;

namespace BetterGenshinImpact.UnitTest.GameTaskTests.AutoFishingTests
{
    /// <summary>
    /// Only for testing: Dequeue from the preset ImageRegion queue one by one and write to the Screenshot key of Blackboard.
    /// Used to replace the TakeScreenshot behavior of the main project so that behavior tree testing does not rely on real screenshots.
    /// </summary>
    public partial class ScreenshotQueue : Behaviour
    {
        private readonly Queue<ImageRegion> _queue;

        [BlackboardKey(Access = Access.ExclusiveWrite)]
        public BehaviourKeyAccess<ImageRegion> Screenshot { get; private set; } = null!;

        private ScreenshotQueue(string name, IEnumerable<ImageRegion> screenshots) : base(name)
        {
            _queue = new Queue<ImageRegion>(screenshots);
        }

        protected override Task<Status> Update()
        {
            if (_queue.Count == 0)
            {
                throw new InvalidOperationException("截图队列已空，无法提供截图");
            }

            var screenshot = _queue.Dequeue();
            Screenshot.Set(screenshot);
            return Task.FromResult(Status.Success);
        }
    }
}
