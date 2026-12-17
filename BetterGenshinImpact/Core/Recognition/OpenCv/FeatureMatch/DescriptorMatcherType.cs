namespace BetterGenshinImpact.Core.Recognition.OpenCv.FeatureMatch;

/// <summary>
/// FlannMatch
/// advantage:
/// 1. Fast: FlannMatch uses an approximate nearest neighbor search algorithm, which is suitable for processing large-scale data sets and is much faster than brute force matchers.
/// 2. Good scalability: suitable for high-dimensional feature space and capable of processing a large number of feature points.
/// shortcoming:
/// 1. Low accuracy: Since it is an approximate search, the matching accuracy may not be as high as that of the brute force matcher.
/// 2. High complexity: parameters need to be tuned to obtain optimal performance.
/// BfMatch
/// advantage:
/// 1. High accuracy: BfMatch performs exact matching and can find the optimal matching pair.
/// 2. Easy to use: No complex parameter tuning is required, suitable for beginners and simple applications.
/// shortcoming:
/// 1. Slow speed: For large-scale data sets, the brute force matcher is slow because it needs to calculate the distance between all feature points.
/// 2. Not suitable for high-dimensional data: In high-dimensional feature space, the amount of calculation will increase significantly and the performance will decrease significantly.
/// Select suggestions
/// • Large-scale data sets: If you need to process a large number of feature points and have high speed requirements, FlannMatch is a better choice.
/// • High accuracy requirements: If your application requires high matching accuracy and the data size is small, BfMatch will be more suitable.
/// </summary>
public enum DescriptorMatcherType
{
    // Fast approximate nearest neighbor search library
    BruteForce,

    // Brute force matcher
    FlannBased

    // For more type naming, see DescriptorMatcher.Create
}
