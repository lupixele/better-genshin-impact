using BetterGenshinImpact.Core.Script.Utils;
using BetterGenshinImpact.Core.Config;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using OpenCvSharp;
using System.Linq;
using BetterGenshinImpact.GameTask.Common;
using Microsoft.Extensions.Logging;

namespace BetterGenshinImpact.Core.Script.Dependence;

public class LimitedFile(string rootPath)
{
    /// <summary>
    /// Read the paths of all files and folders in the specified folder (non-recursively).
    /// Returns an empty array if the directory does not exist
    /// </summary>
    /// <param name="folderPath">Folder path (relative to root) </param>
    /// <returns>Array of paths to all files and folders in the folder</returns>
    public string[] ReadPathSync(string folderPath)
    {
        try
        {
            // Normalize incoming folder paths
            string fullPath = NormalizePath(folderPath);

            if (!Directory.Exists(fullPath))
            {
                TaskControl.Logger.LogError("ReadPathSync directory does not exist: {Path}", fullPath);
                return Array.Empty<string>();
            }

            // Get all files in the specified folder (non-recursive)
            string[] files = Directory.GetFiles(fullPath, "*", SearchOption.TopDirectoryOnly);

            // Get all subfolders under the specified folder (non-recursive)
            string[] directories = Directory.GetDirectories(fullPath, "*", SearchOption.TopDirectoryOnly);

            // Combine file and folder paths
            string[] combined = files.Concat(directories).ToArray();

            // Convert an absolute path to a relative path relative to rootPath
            return combined.Select(path => Path.GetRelativePath(rootPath, path)).ToArray();
        }
        catch (Exception ex)
        {
            TaskControl.Logger.LogError("ReadPathSync exception: {Message}", ex.Message);
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// Create a directory with the specified path, skip if it already exists
    /// </summary>
    /// <param name="folderPath">Folder path (relative to root) </param>
    /// <returns>Whether the creation is successful or the directory already exists</returns>
    public bool CreateDirectory(string folderPath)
    {
        try
        {
            // Normalize incoming folder paths
            string fullPath = NormalizePath(folderPath);
            // If the directory does not exist, it is automatically created
            if (!Directory.Exists(fullPath)){Directory.CreateDirectory(fullPath);}
            return true;
        }
        catch (Exception ex)
        {
            TaskControl.Logger.LogError("CreateDir exception: {Message}", ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Determine whether the specified path is a folder.
    /// </summary>
    /// <param name="path">File or folder path (relative to the root directory). </param>
    /// <returns>Returns true if the path is a folder, false otherwise. </returns>
    public bool IsFolder(string path)
    {
        try
        {
            // Normalize incoming paths
            string normalizedPath = NormalizePath(path);

            // Use Directory.Exists to determine whether the standardized path is a folder
            return Directory.Exists(normalizedPath);
        }
        catch (Exception ex)
        {
            // Log exception and return false
            TaskControl.Logger.LogError("IsFolder exception: {Message}", ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Determine whether the specified path is a file
    /// </summary>
    /// <param name="path">File path (relative to root) </param>
    /// <returns>Returns true if it is a file, otherwise returns false</returns>
    public bool IsFile(string path)
    {
        try
        {
            string normalizedPath = NormalizePath(path);
            return File.Exists(normalizedPath);
        }
        catch (Exception ex)
        {
            TaskControl.Logger.LogError("IsFile exception: {Message}", ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Determine whether the specified file or directory exists
    /// </summary>
    /// <param name="path">File or directory path (relative to root directory) </param>
    /// <returns>Returns true if it exists, otherwise returns false</returns>
    public bool IsExists(string path)
    {
        try
        {
            string normalizedPath = NormalizePath(path);
            return File.Exists(normalizedPath) || Directory.Exists(normalizedPath);
        }
        catch (Exception ex)
        {
            TaskControl.Logger.LogError("IsExists exception: {Message}", ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Normalize and validate a path.
    /// </summary>
    private string NormalizePath(string path)
    {
        return ScriptUtils.NormalizePath(rootPath, path);
    }

    /// <summary>
    /// Read all text from a file.
    /// </summary>
    /// <param name="path">File path.</param>
    /// <returns>Text read from file.</returns>
    public string ReadTextSync(string path)
    {
        try
        {
            path = NormalizePath(path);
            return File.ReadAllText(path);
        }
        catch (Exception ex)
        {
            // Log exception and return empty string
            TaskControl.Logger.LogError("ReadTextSync exception: {Message}", ex.Message);
            return string.Empty;
        }
    }

    /// <summary>
    /// Read all text from a file.
    /// </summary>
    /// <param name="path">File path.</param>
    /// <returns>Text read from file.</returns>
    public async Task<string> ReadText(string path)
    {
        try
        {
            path = NormalizePath(path);
            var ret = await File.ReadAllTextAsync(path);
            return ret;
        }
        catch (Exception ex)
        {
            // Log exception and return empty string
            TaskControl.Logger.LogError("ReadText exception: {Message}", ex.Message);
            return string.Empty;
        }
    }

    /// <summary>
    /// Read all text from a file.
    /// </summary>
    /// <param name="path">File path.</param>
    /// <param name="callbackFunc">Callback function.</param>
    /// <returns>Text read from file.</returns>
    public async Task<string> ReadText(string path, dynamic callbackFunc)
    {
        try
        {
            path = NormalizePath(path);
            var ret = await File.ReadAllTextAsync(path);
            callbackFunc(null, ret);
            return ret;
        }
        catch (Exception ex)
        {
            callbackFunc(ex.ToString(), null);
            return string.Empty;
        }
    }
    
    /// <summary>
    /// Read Mat pictures
    /// </summary>
    /// <param name="path"></param>
    /// <returns></returns>
    public Mat ReadImageMatSync(string path)
    {
        try
        {
            path = NormalizePath(path);
            using var stream = File.OpenRead(path);
            var mat = Mat.FromStream(stream, ImreadModes.Color);
            return mat;
        }
        catch (Exception ex)
        {
            // Log exception and return empty Mat
            TaskControl.Logger.LogError("ReadImageMatSync exception: {Message}", ex.Message);
            return new Mat();
        }
    }
    
    /// <summary>
    /// Read the image file as a Mat object and adjust it to the specified size
    /// </summary>
    /// <param name="path">Image file path</param>
    /// <param name="width">Adjusted width</param>
    /// <param name="height">Adjusted height</param>
    /// <param name="interpolation">Interpolation algorithm, the default is bilinear interpolation(1)</param>
    /// <returns>Mat image object after resizing</returns>
    /// <remarks>
    /// Supported interpolation algorithms:
    /// <list type="bullet">
    /// <item><description>Nearest neighbor interpolation (0)</description></item>
    /// <item><description>Bilinear interpolation (1) - Default </description></item>
    /// <item><description>Bicubic interpolation (2)</description></item>
    /// <item><description>Pixel area relationship resampling (3)</description></item>
    /// <item><description>Lanczos interpolation (4)</description></item>
    /// <item><description>Exact bilinear interpolation (5)</description></item>
    /// </list>
    /// </remarks>
    public Mat ReadImageMatWithResizeSync(string path, double width, double height, int interpolation = 1)
    {
        try
        {
            if (width <= 0 || height <= 0)
            {
                throw new Exception("ReadImageMatWithResizeSync: Width and height must be positive numbers");
            }

            if (interpolation is < 0 or > 5)
            {
                throw new Exception($"ReadImageMatWithResizeSync: Unsupported interpolation algorithm {interpolation}");
            }

            path = NormalizePath(path);
            using var stream = File.OpenRead(path);
            using var mat = Mat.FromStream(stream, ImreadModes.Color);
            var rsz = new Mat();
            Cv2.Resize(mat, rsz, new Size(width, height), 0, 0, (InterpolationFlags)interpolation);
            return rsz;
        }
        catch (Exception ex)
        {
            // Log exception and return empty Mat
            TaskControl.Logger.LogError("ReadImageMatWithResizeSync exception: {Message}", ex.Message);
            return new Mat();
        }
    }

    
    /// <summary>
    /// Whitelist of allowed file extensions
    /// </summary>
    private readonly string[] _allowedExtensions = [".txt", ".json", ".log", ".csv", ".xml", ".html", ".css", ".png", ".jpg", ".jpeg", ".bmp", ".tiff", ".webp"];
    
    /// <summary>
    /// Maximum allowed file size (bytes)
    /// </summary>
    private const long MaxFileSize = 999 * 1024 * 1024; // 999 MB
    
    /// <summary>
    /// Verify that the path and content are legal and ensure that the directory exists
    /// </summary>
    /// <param name="path">File path</param>
    /// <param name="content">The content to be written. If it is null, only the path </param> will be verified.
    /// Is <returns> legal </returns>
    private bool IsValid(string path, string? content = null)
    {
        try
        {
            // Verify file extension
            string extension = Path.GetExtension(path).ToLower();
            if (!Array.Exists(_allowedExtensions, ext => ext == extension))
            {
                return false;
            }
            
            // Make sure the directory exists
            var normalizedPath = NormalizePath(path);
            string? directoryPath = Path.GetDirectoryName(normalizedPath);
            if (!string.IsNullOrEmpty(directoryPath) && !Directory.Exists(directoryPath))
            {
                Directory.CreateDirectory(directoryPath);
            }
            
            // If content is provided, verify that the content is legal
            if (content != null)
            {
                // Check file size
                if (content.Length > MaxFileSize)
                {
                    return false;
                }
            }
            
            return true;
        }
        catch (Exception ex)
        {
            // Log exception and return false
            TaskControl.Logger.LogError("IsValid exception: {Message}", ex.Message);
            return false;
        }
    }
    
    /// <summary>
    /// Synchronously write text to a file
    /// </summary>
    /// <param name="path">File path</param>
    /// <param name="content">Content to be written</param>
    /// <param name="append"> Whether to append to the end of the file, the default is false (overwrite) </param>
    /// <returns>Whether writing is successful</returns>
    public bool WriteTextSync(string path, string content, bool append = false)
    {
        try
        {
            path = NormalizePath(path);
            if (!IsValid(path, content))
            {
                return false;
            }

            if (append && File.Exists(path))
            {
                File.AppendAllText(path, content);
            }
            else
            {
                File.WriteAllText(path, content);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }
    
    /// <summary>
    /// Asynchronously writing text to a file
    /// </summary>
    /// <param name="path">File path</param>
    /// <param name="content">Content to be written</param>
    /// <param name="append"> Whether to append to the end of the file, the default is false (overwrite) </param>
    /// <returns>Whether writing is successful</returns>
    public async Task<bool> WriteText(string path, string content, bool append = false)
    {
        try
        {
            path = NormalizePath(path);
            if (!IsValid(path, content))
            {
                return false;
            }
            
            if (append && File.Exists(path))
            {
                await File.AppendAllTextAsync(path, content);
            }
            else
            {
                await File.WriteAllTextAsync(path, content);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }
    
    /// <summary>
    /// Asynchronously writing text to a file (with callback)
    /// </summary>
    /// <param name="path">File path</param>
    /// <param name="content">Content to be written</param>
    /// <param name="callbackFunc">Callback function</param>
    /// <param name="append"> Whether to append to the end of the file, the default is false (overwrite) </param>
    /// <returns>Whether writing is successful</returns>
    public async Task<bool> WriteText(string path, string content, dynamic callbackFunc, bool append = false)
    {
        try
        {
            path = NormalizePath(path);
            if (!IsValid(path, content))
            {
                callbackFunc("The path is illegal or the file content is illegal", null);
                return false;
            }
            
            if (append && File.Exists(path))
            {
                await File.AppendAllTextAsync(path, content);
            }
            else
            {
                await File.WriteAllTextAsync(path, content);
            }
            callbackFunc(null, true);
            return true;
        }
        catch (Exception ex)
        {
            callbackFunc(ex.ToString(), null);
            return false;
        }
    }
    
    /// <summary>
    /// Synchronously write images to files (default PNG format)
    /// </summary>
    /// <param name="path">File path</param>
    /// <param name="mat">OpenCV Mat object</param>
    /// <returns>Whether writing is successful</returns>
    public bool WriteImageSync(string path, Mat mat)
    {
        try
        {
            // Automatically append .png suffix
            path = EnsureImageExtension(path);
            path = NormalizePath(path);
            if (!IsValidImagePath(path))
            {
                return false;
            }

            // Make sure the directory exists
            string? directoryPath = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directoryPath) && !Directory.Exists(directoryPath))
            {
                Directory.CreateDirectory(directoryPath);
            }

            // Save images using OpenCV (default PNG format)
            Cv2.ImWrite(path, mat);
            return true;
        }
        catch (Exception ex)
        {
            // Log exception and return false
            TaskControl.Logger.LogError("WriteImageSync exception: {Message}", ex.Message);
            return false;
        }
    }
    
    /// <summary>
    /// Make sure the image path has the correct extension, if not it will automatically append .png
    /// </summary>
    /// <param name="path">File path</param>
    /// <returns>Path with correct extension </returns>
    private string EnsureImageExtension(string path)
    {
        string extension = Path.GetExtension(path).ToLower();
        string[] imageExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".tiff", ".webp"];
        
        // If there is already an image extension, return directly
        if (Array.Exists(imageExtensions, ext => ext == extension))
        {
            return path;
        }
        
        // If there is no extension, .png will be appended automatically.
        return path + ".png";
    }
    
    /// <summary>
    /// Verify whether the image path is legal
    /// </summary>
    /// <param name="path">File path</param>
    /// Is <returns> legal </returns>
    private bool IsValidImagePath(string path)
    {
        // Verify file extension
        string extension = Path.GetExtension(path).ToLower();
        string[] imageExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".tiff", ".webp"];
        
        if (!Array.Exists(imageExtensions, ext => ext == extension))
        {
            return false;
        }
        
        return true;
    }
	
	/// <summary>
    /// Rename a file or folder (relative to the root directory)
    /// </summary>
    /// <param name="oldPath">Original path</param>
    /// <param name="newPath">New path</param>
    /// <returns>Whether the rename was successful</returns>
    public bool RenamePathSync(string oldPath, string newPath)
    {
        try
        {
            // standardized path
            oldPath = NormalizePath(oldPath);
            newPath = NormalizePath(newPath);

            // Check whether the original path exists
            if (!File.Exists(oldPath) && !Directory.Exists(oldPath))
            {
                TaskControl.Logger.LogError("RenamePathSync exception: The original path does not exist {Path}", oldPath);
                return false;
            }

            //Verify extension legitimacy
            if (File.Exists(oldPath) && !IsValid(newPath))
            {
                TaskControl.Logger.LogError("RenamePathSync exception: The new file path is illegal {Path}", newPath);
                return false;
            }

            // Make sure the target directory exists
            string? directoryPath = Path.GetDirectoryName(newPath);
            if (!string.IsNullOrEmpty(directoryPath) && !Directory.Exists(directoryPath))
            {
                Directory.CreateDirectory(directoryPath);
            }

            // Perform rename
            Directory.Move(oldPath, newPath);

            return true;
        }
        catch (Exception ex)
        {
            TaskControl.Logger.LogError("RenamePathSync exception: {Message}", ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Delete a file or folder (relative to the root directory), folders are deleted recursively
    /// </summary>
    /// <param name="path">File or folder path (relative to root) </param>
    /// <returns>Whether the deletion was successful</returns>
    public bool DeletePathSync(string path)
    {
        try
        {
            // standardized path
            path = NormalizePath(path);

            // Disable deletion of the root directory itself
            if (string.Equals(
                    Path.TrimEndingDirectorySeparator(path),
                    Path.TrimEndingDirectorySeparator(rootPath),
                    StringComparison.OrdinalIgnoreCase
            ))
            {
                TaskControl.Logger.LogError("DeletePathSync exception: DeletePathSync refuses to delete the root directory {Path}, so you will disappear!", path);
                return false;
            }

            // Recursive deletion of folders
            if (Directory.Exists(path))
            {
                Directory.Delete(path, true);
                return true;
            }

            if (File.Exists(path))
            {
                File.Delete(path);
                return true;
            }

            TaskControl.Logger.LogError("DeletePathSync exception: path does not exist {Path}", path);
            return false;
        }
        catch (Exception ex)
        {
            TaskControl.Logger.LogError("DeletePathSync exception: {Message}", ex.Message);
            return false;
        }
    }
}
