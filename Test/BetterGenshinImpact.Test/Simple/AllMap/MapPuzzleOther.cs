using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using OpenCvSharp;

namespace BetterGenshinImpact.Test.Simple.AllMap;

public class MapPuzzleOther
{
    public static List<string> PicWhiteHashList = new List<string>
    {
    };

    public static MD5 Md5Service = MD5.Create();

    public static void PutAll()
    {
        // Save 1024
        var img1024 = Put(1024);
        Cv2.ImWrite(@"E:\HuiTask\更好的原神\地图匹配\拼图结果\MoonCanon_1024.png", img1024);
    }

    public static Mat Put(int block = 1024)
    {
        string folderPath = @"E:\HuiTask\更好的原神\地图匹配\地图块素材\霜月"; // Picture folder path

        // The Chasm UI_MapBack_TheChasm_
        // AbyssalPalace UI_MapBack_AbyssalPalace_
        // UI_MapBack_DeepSea_
        // UI_Map_Volcano_
        // UI_Map_MoonCanon
        string pattern = @"UI_Map_MoonCanon_([-+]?\d+)_([-+]?\d+)(.*)";
        var images = Directory.GetFiles(folderPath, "*.png", SearchOption.TopDirectoryOnly); // Get all image file paths

        // Parse the image location information and store it in the dictionary
        var imageLocations = new Dictionary<(int row, int col), ImgInfo>();
        foreach (var imagePath in images)
        {
            // Ancient Holy Mountain Special Logic
            // if (imagePath.Contains("UI_Map_Volcano_800_01.png") || imagePath.Contains("UI_Map_Volcano_01.png"))
            // {
            //     continue;
            // }
            // if (!imagePath.Contains("UI_Map_Volcano_0_0.png") 
            //     &&!imagePath.Contains("UI_Map_Volcano_0_-1.png")
            //     &&!imagePath.Contains("UI_Map_Volcano_-1_0.png")
            //     &&!imagePath.Contains("UI_Map_Volcano_-1_-1.png"))
            // {
            //     continue;
            // } 
            
            // Strata Abyss Special Logic
            // if (!imagePath.Contains("UI_MapBack_TheChasm_0_0.png") 
            //     &&!imagePath.Contains("UI_MapBack_TheChasm_0_1.png")
            //     &&!imagePath.Contains("UI_MapBack_TheChasm_1_0.png")
            //     &&!imagePath.Contains("UI_MapBack_TheChasm_1_1.png"))
            // {
            //     continue;
            // } 
            
            // sea ​​of ​​old
            // if (!imagePath.Contains("UI_MapBack_DeepSea_1_4.png") 
            //     &&!imagePath.Contains("UI_MapBack_DeepSea_1_3.png"))
            // {
            //     continue;
            // } 

            // Get file size
            var fileInfo = new FileInfo(imagePath);

            // Parse the row and column information in the image name
            var name = Path.GetFileNameWithoutExtension(imagePath);
            var match = Regex.Match(name, pattern);
            int row, col;
            if (match.Success)
            {
                // Debug.WriteLine($"Matched ({match.Groups[1].Value}, {match.Groups[2].Value}) {name}");
                row = int.Parse(match.Groups[1].Value);
                col = int.Parse(match.Groups[2].Value);
            }
            else
            {
                // Debug.WriteLine($"Not matched {name}");
                continue;
            }

            // Exclude images in specified rows and columns
            // if ((row, col) == (4, 6) || (row, col) == (5, 6) || (row, col) == (5, 5) || (row, col) == (5, 2) || (row, col) == (5, 1) || (row, col) == (4, 1))
            // {
            //     continue;
            // }

            // Read the image and calculate the hash value
            Mat img = Cv2.ImRead(imagePath);
            var hashBytes = Md5Service.ComputeHash(File.ReadAllBytes(imagePath));
            var hash = BitConverter.ToString(hashBytes).Replace("-", "").ToUpperInvariant();

            if (img.Width < 8)
            {
                Debug.WriteLine($"太小的不要 ({row}, {col}) {img.Width} {img.Height}  {name}");
                continue;
            }

            // If there is already a picture at the current location, keep the larger picture
            if (imageLocations.ContainsKey((row, col)))
            {
                // If the image at the current location has been hash locked, skip
                if (imageLocations[(row, col)].Locked)
                {
                    Debug.WriteLine($"已锁定 ({row}, {col}) {name}");
                    continue;
                }

                if (img.Width > imageLocations[(row, col)].Img.Width || fileInfo.Length > imageLocations[(row, col)].FileLength || PicWhiteHashList.Contains(hash))
                {
                    imageLocations[(row, col)] = new ImgInfo(img, name, fileInfo.Length, PicWhiteHashList.Contains(hash));
                }
                else
                {
                    Debug.WriteLine($"重复 ({row}, {col}) {img.Width} {img.Height}  {name}");
                }
            }
            else
            {
                imageLocations[(row, col)] = new ImgInfo(img, name, fileInfo.Length, PicWhiteHashList.Contains(hash));
            }
        }

        int minRow = imageLocations.Keys.Min(key => key.row);
        int minCol = imageLocations.Keys.Min(key => key.col);

        // Determine the number of rows and columns of the large graph
        int maxRow = imageLocations.Keys.Max(key => key.row);
        int maxCol = imageLocations.Keys.Max(key => key.col);

        // The directions of the rows and columns of the puzzle are reversed, and the (0, 0) block is offset from the upper-leftmost block as follows.
        int zeroBlockOffsetX = maxCol;
        int zeroBlockOffsetY = maxRow;
        Debug.WriteLine($"(0, 0) 块的位置：X = {zeroBlockOffsetX}，Y = {zeroBlockOffsetY}；距离最左上角块：向右 {zeroBlockOffsetX} 块，向下 {zeroBlockOffsetY} 块；像素坐标：({zeroBlockOffsetX * block}, {zeroBlockOffsetY * block})");

        // Calculate total width and height of large image
        var lenCol = maxCol - minCol;
        var lenRow = maxRow - minRow;
        Debug.WriteLine($"列数X: {lenCol + 1}, 行数Y: {lenRow + 1}");
        int totalWidth = (lenCol + 1) * block;
        int totalHeight = (lenRow + 1) * block;

        // Create a large blank image
        Mat largeImage = new Mat(totalHeight, totalWidth, MatType.CV_8UC3, new Scalar(0, 0, 0));

        // Stitch pictures
        int[,] arr = new int[lenRow + 1, lenCol + 1];
        foreach (var location in imageLocations)
        {
            int row = location.Key.row - minRow;
            int col = location.Key.col - minCol;
            Mat img = location.Value.Img;

            arr[row, col] = 1;

            // Calculate the position of the upper left corner of the current image in the large image
            int x = (lenCol - col) * block; // The order is reversed, palace
            int y = (lenRow - row) * block; // The order is reversed, palace

            // Paste image onto larger image
            if (img.Width != block || img.Height != block)
            {
                img = img.Resize(new Size(block, block), 0, 0, InterpolationFlags.Nearest);
            }

            // Add location identifier
            // img.PutText($"{location.Key.row} , {location.Key.col}", new Point(50, 50), HersheyFonts.HersheyComplex, 2, Scalar.Red, 2, LineTypes.Link8);

            img.CopyTo(new Mat(largeImage, new Rect(x, y, img.Width, img.Height)));
        }

        // The splicing result of Kangkang two-dimensional array
        for (int i = 0; i < arr.GetLength(0); i++)
        {
            for (int j = 0; j < arr.GetLength(1); j++)
            {
                Debug.Write(arr[i, j] + " ");
            }

            Debug.WriteLine("");
        }

        // map image tiles
        // SaveImagesAs1024X1024(arr, imageLocations, @"E:\HuiTask\Better Genshin Impact\Map Match\Useful Materials\5.0\Map Tiles", minRow, minCol);


        // Cv2.ImWrite(@"E:\HuiTask\Better Genshin Impact\Map Match\combined_image_small.png", largeImage.Resize(new Size(1400, 1300), 0, 0, InterpolationFlags.Cubic));

        // Release resources
        return largeImage;
    }

    public static void SaveImagesAs1024X1024(int[,] arr, Dictionary<(int row, int col), ImgInfo> imageLocations, string outputFolder, int minRow, int minCol)
    {
        if (!Directory.Exists(outputFolder))
        {
            Directory.CreateDirectory(outputFolder);
        }

        for (int row = 0; row < arr.GetLength(0); row++)
        {
            for (int col = 0; col < arr.GetLength(1); col++)
            {
                if (arr[row, col] == 1)
                {
                    var key = (row + minRow, col + minCol);
                    if (imageLocations.TryGetValue(key, out var imgInfo))
                    {
                        var img = imgInfo.Img;
                        if (img.Width != 1204 || img.Height != 1204)
                        {
                            img = imgInfo.Img.Resize(new Size(1024, 1024), 0, 0, InterpolationFlags.Nearest);
                        }

                        var outputPath = Path.Combine(outputFolder, $"{row}_{col}.png");
                        Cv2.ImWrite(outputPath, img);
                        img.Dispose();
                    }
                }
            }
        }
    }

    public class ImgInfo
    {
        public Mat Img { get; set; }

        public string Name { get; set; }

        /// <summary>
        /// file size
        /// </summary>
        public long FileLength { get; set; }

        public bool Locked { get; set; }

        public ImgInfo(Mat mat, string name, long fileLength, bool locked = false)
        {
            Img = mat;
            Name = name;
            FileLength = fileLength;
            Locked = locked;
        }
    }
}
