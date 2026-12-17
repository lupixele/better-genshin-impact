using System;
using System.IO;
using OpenCvSharp;

namespace BetterGenshinImpact.Test.Simple.AllMap;

public static class ImageSplitter
{
    // Hard-coded image file path
    private static readonly string ImagePath = @"E:\HuiTask\更好的原神\地图匹配\拼图结果\5.8\map_1024.jpg";
    
    /// <summary>
    /// Cut the picture according to the size of 1024x1024
    /// </summary>
    public static void SplitImage()
    {
        if (!File.Exists(ImagePath))
        {
            Console.WriteLine($"图片文件不存在: {ImagePath}");
            return;
        }

        try
        {
            // Reading images using OpenCV
            using var originalImage = new Mat(ImagePath, ImreadModes.Color);
            var originalWidth = originalImage.Width;
            var originalHeight = originalImage.Height;
            
            // Get the extension of the original file
            var extension = Path.GetExtension(ImagePath);
            var outputDirectory = Path.Combine(Path.GetDirectoryName(ImagePath) ?? string.Empty, "tiles");
            
            // Make sure the output directory exists
            if (!Directory.Exists(outputDirectory))
            {
                Directory.CreateDirectory(outputDirectory);
                Console.WriteLine($"创建输出目录: {outputDirectory}");
            }
            
            Console.WriteLine($"原始图片尺寸: {originalWidth}x{originalHeight}");
            
            // Calculate the number of pieces that need to be cut
            var blocksX = (int)Math.Ceiling((double)originalWidth / 1024);
            var blocksY = (int)Math.Ceiling((double)originalHeight / 1024);
            
            Console.WriteLine($"将切割为 {blocksX}x{blocksY} 个块");
            
            // Start cutting
            for (int y = 0; y < blocksY; y++)
            {
                for (int x = 0; x < blocksX; x++)
                {
                    // Calculate the position and size of the current block
                    var startX = x * 1024;
                    var startY = y * 1024;
                    var width = Math.Min(1024, originalWidth - startX);
                    var height = Math.Min(1024, originalHeight - startY);
                    
                    // Use OpenCV to create ROI (region of interest) for cutting
                    var roi = new Rect(startX, startY, width, height);
                    using var croppedImage = new Mat(originalImage, roi);
                    
                    // Save the cut image
                    var outputFileName = $"{x}_{y}{extension}";
                    var outputPath = Path.Combine(outputDirectory, outputFileName);
                    
                    // Save images using OpenCV
                    Cv2.ImWrite(outputPath, croppedImage);
                    
                    Console.WriteLine($"已保存: {outputFileName} (尺寸: {width}x{height})");
                }
            }
            
            Console.WriteLine("图片切割完成!");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"切割图片时发生错误: {ex.Message}");
        }
    }
    
    /// <summary>
    /// Cut the image according to Leaflet standards, with the origin at the lower left corner
    /// The slice naming format is x_y, where the y coordinate starts with a negative number (0_-12 for the upper left corner)
    /// </summary>
    public static void SplitImageForLeaflet()
    {
        if (!File.Exists(ImagePath))
        {
            Console.WriteLine($"图片文件不存在: {ImagePath}");
            return;
        }

        try
        {
            // Reading images using OpenCV
            using var originalImage = new Mat(ImagePath, ImreadModes.Color);
            var originalWidth = originalImage.Width;
            var originalHeight = originalImage.Height;
            
            // Get the extension of the original file
            var extension = Path.GetExtension(ImagePath);
            var outputDirectory = Path.Combine(Path.GetDirectoryName(ImagePath) ?? string.Empty, "leaflet_tiles");
            
            // Make sure the output directory exists
            if (!Directory.Exists(outputDirectory))
            {
                Directory.CreateDirectory(outputDirectory);
                Console.WriteLine($"创建输出目录: {outputDirectory}");
            }
            
            Console.WriteLine($"原始图片尺寸: {originalWidth}x{originalHeight}");
            
            // Calculate the number of pieces that need to be cut
            var blocksX = (int)Math.Ceiling((double)originalWidth / 1024);
            var blocksY = (int)Math.Ceiling((double)originalHeight / 1024);
            
            Console.WriteLine($"将切割为 {blocksX}x{blocksY} 个块 (Leaflet 格式)");
            
            // Start cutting - Leaflet format, origin in lower left corner
            for (int y = 0; y < blocksY; y++)
            {
                for (int x = 0; x < blocksX; x++)
                {
                    // Calculate the position and size of the current block
                    var startX = x * 1024;
                    var startY = y * 1024;
                    var width = Math.Min(1024, originalWidth - startX);
                    var height = Math.Min(1024, originalHeight - startY);
                    
                    // Use OpenCV to create ROI (region of interest) for cutting
                    var roi = new Rect(startX, startY, width, height);
                    using var croppedImage = new Mat(originalImage, roi);
                    
                    // Leaflet coordinate system: the origin is in the lower left corner, and the y-axis is positive upward.
                    // Image coordinate system: The origin is in the upper left corner, and the y-axis is positive downward.
                    // Need to convert image coordinates to Leaflet coordinates
                    var leafletY = -(blocksY - 1 - y);
                    
                    // Save the cut image and name it using Leaflet coordinates
                    var outputFileName = $"{x}_{leafletY}{extension}";
                    var outputPath = Path.Combine(outputDirectory, outputFileName);
                    
                    // Save images using OpenCV
                    Cv2.ImWrite(outputPath, croppedImage);
                    
                    Console.WriteLine($"已保存: {outputFileName} (尺寸: {width}x{height}, 图像坐标: {x}_{y})");
                }
            }
            
            Console.WriteLine("Leaflet 格式图片切割完成!");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"切割图片时发生错误: {ex.Message}");
        }
    }
}