using System;
using OpenCvSharp;

namespace BetterGenshinImpact.Core.Recognition.OpenCv.FeatureMatch;

/// <summary>Query the characteristics of the graph. After being extracted once, it can be matched with multiple sets of training features. </summary>
internal sealed class QueryFeatures : IDisposable
{
    /// <summary>8-bit descriptor, used to match training features also stored in 8 bits, converted on demand. </summary>
    private Mat? _byteDescriptors;

    /// <summary>Take over the ownership of the descriptor and release it together with this object. </summary>
    public QueryFeatures(KeyPoint[] keyPoints, Mat descriptors, Size imageSize)
    {
        KeyPoints = keyPoints;
        Descriptors = descriptors;
        ImageSize = imageSize;
    }

    /// <summary>Feature point, coordinates are query image pixels. </summary>
    public KeyPoint[] KeyPoints { get; }

    /// <summary>32-bit floating point descriptor. </summary>
    public Mat Descriptors { get; }

    /// <summary>Query the picture size. </summary>
    public Size ImageSize { get; }

    /// <summary>No features were extracted. An empty descriptor will cause knnMatch to throw an exception, and it needs to be judged before matching. </summary>
    public bool IsEmpty => KeyPoints.Length == 0 || Descriptors.Empty();

    /// <summary>Returns a descriptor of the same type as the training descriptor. The SIFT descriptor itself is an integer from 0 to 255, and it can be converted to 8 bits without losing accuracy. </summary>
    public Mat GetDescriptors(MatType trainType)
    {
        if (trainType != MatType.CV_8UC1)
        {
            return Descriptors;
        }

        if (_byteDescriptors == null)
        {
            _byteDescriptors = new Mat();
            Descriptors.ConvertTo(_byteDescriptors, MatType.CV_8UC1);
        }

        return _byteDescriptors;
    }

    /// <summary>Release the descriptor. </summary>
    public void Dispose()
    {
        Descriptors.Dispose();
        _byteDescriptors?.Dispose();
    }
}
