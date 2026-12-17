using System.IO;

namespace BetterGenshinImpact.Helpers;

public class DirectoryHelper
{
    /// <summary>
    /// Delete the specified directory if it exists
    /// </summary>
    /// <param name="directoryPath">Directory path to delete</param>
    /// <param name="recursive">Whether to recursively delete subdirectories and files, the default is true</param>
    public static void DeleteDirectory(string directoryPath, bool recursive = true)
    {
        if (Directory.Exists(directoryPath))
        {
            Directory.Delete(directoryPath, recursive);
        }
    }
    
    public static void DeleteReadOnlyDirectory(string directoryPath)
    {
        if (Directory.Exists(directoryPath))
        {
            // Get directory information
            var directoryInfo = new DirectoryInfo(directoryPath);

            // Remove the read-only attribute of a directory and its contents
            RemoveReadOnlyAttribute(directoryInfo);

            // delete directory
            Directory.Delete(directoryPath, true);
        }
    }

    public static void DeleteDirectoryWithReadOnlyCheck(string directoryPath)
    {
        if (Directory.Exists(directoryPath))
        {
            // Get directory information
            var directoryInfo = new DirectoryInfo(directoryPath);

            // Recursively delete a directory and its contents
            DeleteDirectory(directoryInfo);
        }
    }

    private static void DeleteDirectory(DirectoryInfo directoryInfo)
    {
        
        //For a directory generated through a soft link, delete the link directory directly without touching its file body.
        var attributes = directoryInfo.Attributes;
        if ((attributes & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint)
        {
            directoryInfo.Delete();
            return;
        }

        // Process subdirectories recursively
        foreach (var subDirectory in directoryInfo.GetDirectories())
        {
            DeleteDirectory(subDirectory);
        }

        // Remove the read-only attribute of the file and delete the file
        foreach (var file in directoryInfo.GetFiles())
        {
            if (file.Attributes.HasFlag(FileAttributes.ReadOnly))
            {
                file.Attributes &= ~FileAttributes.ReadOnly;
            }
            file.Delete();
        }

        // Remove the read-only attribute of a directory and delete the directory
        if (directoryInfo.Attributes.HasFlag(FileAttributes.ReadOnly))
        {
            directoryInfo.Attributes &= ~FileAttributes.ReadOnly;
        }
        directoryInfo.Delete();
    }

    private static void RemoveReadOnlyAttribute(DirectoryInfo directoryInfo)
    {
        // Remove the read-only attribute of a directory
        if (directoryInfo.Attributes.HasFlag(FileAttributes.ReadOnly))
        {
            directoryInfo.Attributes &= ~FileAttributes.ReadOnly;
        }

        // Remove the read-only attribute of a file
        foreach (var file in directoryInfo.GetFiles())
        {
            if (file.Attributes.HasFlag(FileAttributes.ReadOnly))
            {
                file.Attributes &= ~FileAttributes.ReadOnly;
            }
        }

        // Process subdirectories recursively
        foreach (var subDirectory in directoryInfo.GetDirectories())
        {
            RemoveReadOnlyAttribute(subDirectory);
        }
    }
    
    public static void CopyDirectory(string sourceDir, string destDir)
    {
        // Create target directory
        Directory.CreateDirectory(destDir);

        // Get all files in source directory
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            var destFile = Path.Combine(destDir, Path.GetFileName(file));
            File.Copy(file, destFile, true); // Overwrite files with the same name
        }

        // Get all subdirectories in the source directory
        foreach (var subDir in Directory.GetDirectories(sourceDir))
        {
            var destSubDir = Path.Combine(destDir, Path.GetFileName(subDir));
            CopyDirectory(subDir, destSubDir); // Recursively copy subdirectories
        }
    }
    
    /// <summary>
    /// Recursively delete the specified directory and all its subdirectories and files
    /// </summary>
    /// <param name="directoryPath">The path of the directory to be deleted</param>
    public static void DeleteDirectoryRecursively(string directoryPath)
    {
        // Check if directory exists
        if (Directory.Exists(directoryPath))
        {
            // Get all subdirectories in a directory
            string[] subDirectories = Directory.GetDirectories(directoryPath);
            foreach (string subDirectory in subDirectories)
            {
                // Recursive call to delete subdirectories
                DeleteDirectoryRecursively(subDirectory);
            }

            // Get all files in a directory
            string[] files = Directory.GetFiles(directoryPath);
            foreach (string file in files)
            {
                // Delete files
                File.Delete(file);
            }

            // Delete empty directories
            Directory.Delete(directoryPath);
        }
    }
}
