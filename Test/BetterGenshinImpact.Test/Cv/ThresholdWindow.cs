using OpenCvSharp;

namespace BetterGenshinImpact.Test.Cv;

public class ThresholdWindow
{
    private Mat? _originalImage;
    private Mat? _grayImage;
    private int _currentThreshold = 160;
    
    
    public static void Test()
    {
        var window = new ThresholdWindow();
        window.ShowThresholdAdjuster(@"E:\HuiTask\更好的原神\自动秘境\自动战斗\队伍识别\当前角色小三角\无法识别小三角2.png");
    }
    
    public static void Save()
    {
        var image = Cv2.ImRead(@"E:\HuiTask\更好的原神\自动秘境\自动战斗\队伍识别\22.png");
        var grayImage = new Mat();
        Cv2.CvtColor(image, grayImage, ColorConversionCodes.BGR2GRAY);
        var thresholdImage = new Mat();
        Cv2.Threshold(grayImage, thresholdImage, 200, 255, ThresholdTypes.Binary);
        Cv2.ImWrite(@"E:\HuiTask\更好的原神\自动秘境\自动战斗\队伍识别\22-threshold.png", thresholdImage);
    }
    
    /// <summary>
    /// Adjust the binarization threshold of the specified image
    /// </summary>
    /// <param name="imagePath">Picture path</param>
    public void ShowThresholdAdjuster(string imagePath)
    {
        // Load original image
        _originalImage = Cv2.ImRead(imagePath);
        if (_originalImage.Empty())
        {
            throw new ArgumentException("无法加载图像文件");
        }
        
        // Convert to grayscale image
        _grayImage = new Mat();
        Cv2.CvtColor(_originalImage, _grayImage, ColorConversionCodes.BGR2GRAY);
        
        // Create window
        const string windowName = "Threshold Adjuster";
        const string trackbarName = "Threshold";
        
        Cv2.NamedWindow(windowName, WindowFlags.AutoSize);
        
        // Create a pull bar with a range of 0-255
        Cv2.CreateTrackbar(trackbarName, windowName, ref _currentThreshold, 255, OnThresholdChanged);
        
        // initial display
        UpdateThresholdImage(windowName);
        
        // Wait for user keystroke
        Console.WriteLine("按任意键关闭窗口...");
        Cv2.WaitKey(0);
        
        // Clean up resources
        Cv2.DestroyAllWindows();
        _originalImage?.Dispose();
        _grayImage?.Dispose();
    }
    
    /// <summary>
    /// Threshold change callback function
    /// </summary>
    /// <param name="value">Threshold</param>
    /// <param name="userdata">User data pointer (unused) </param>
    private void OnThresholdChanged(int value, IntPtr userdata)
    {
        _currentThreshold = value;
        UpdateThresholdImage("Threshold Adjuster");
    }
    
    /// <summary>
    /// Update binarized image display
    /// </summary>
    /// <param name="windowName">Window name</param>
    private void UpdateThresholdImage(string windowName)
    {
        if (_grayImage == null) return;
        
        using var thresholdImage = new Mat();
        Cv2.Threshold(_grayImage, thresholdImage, _currentThreshold, 255, ThresholdTypes.Binary);
        
        Cv2.ImShow(windowName, thresholdImage);
    }
}