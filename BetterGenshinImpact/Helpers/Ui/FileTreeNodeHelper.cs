using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using BetterGenshinImpact.Model;
using System.IO;
using System.Linq;

namespace BetterGenshinImpact.Helpers.Ui;

public class FileTreeNodeHelper
{
    public static string[] AllowedExtensions { get; set; } = [".json"];

    public static FileTreeNode<T> LoadDirectory<T>(string directoryPath)
    {
        if (!Directory.Exists(directoryPath))
        {
            Directory.CreateDirectory(directoryPath);
        }

        var rootDirectoryInfo = new DirectoryInfo(directoryPath);
        var rootNode = new FileTreeNode<T>
        {
            FileName = rootDirectoryInfo.Name,
            IsDirectory = true,
            FilePath = rootDirectoryInfo.FullName
        };

        LoadSubDirectories(rootDirectoryInfo, rootNode);
        return rootNode;
    }

    public static void LoadSubDirectories<T>(DirectoryInfo directoryInfo, FileTreeNode<T> parentNode)
    {
        foreach (var directory in directoryInfo.GetDirectories())
        {
            var directoryNode = new FileTreeNode<T>
            {
                FileName = directory.Name,
                IsDirectory = true,
                FilePath = directory.FullName
            };

            parentNode.Children.Add(directoryNode);
            LoadSubDirectories(directory, directoryNode);
        }

        foreach (var file in directoryInfo.GetFiles().Where(f => AllowedExtensions.Contains(f.Extension)))
        {
            var fileNode = new FileTreeNode<T>
            {
                FileName = Path.GetFileNameWithoutExtension(file.Name),
                IsDirectory = false,
                FilePath = file.FullName
            };

            parentNode.Children.Add(fileNode);
        }
    }
    
        /// <summary>
    /// Filter the tree structure based on the path, excluding nodes with the specified path
    /// </summary>
    /// <typeparam name="T">Node data type</typeparam>
    /// <param name="nodes">The root node set of the tree structure</param>
    /// <param name="folderNames">The set of paths to exclude</param>
    /// <returns>Filtered tree structure</returns>
    public static ObservableCollection<FileTreeNode<T>> FilterTree<T>(
        ObservableCollection<FileTreeNode<T>> nodes,
        List<string> folderNames)
    {
        // Recursively filter nodes
        ObservableCollection<FileTreeNode<T>> FilterNodes(ObservableCollection<FileTreeNode<T>> inputNodes, List<string> paths)
        {
            var filteredNodes = new ObservableCollection<FileTreeNode<T>>();

            foreach (var node in inputNodes)
            {
                // Get the paths that need to be excluded in the current layer
                var matchedPaths = paths
                    .Where(path => IsPathMatch(node.FileName ??"", path))
                    .Select(path => GetRemainingPath(node.FileName ?? "" , path))
                    .Where(remainingPath => remainingPath != null)
                    .ToList();

                // If the current path matches exactly, skip the current node
                if (matchedPaths.Any(path => path == ""))
                {
                    continue;
                }

                // Recursively filter child nodes 
                node.Children = FilterNodes(node.Children, matchedPaths);

                // Add filtered nodes
                filteredNodes.Add(node);
            }

            return filteredNodes;
        }

        return FilterNodes(nodes, folderNames);
    }

    /// <summary>
    /// Determine whether the file path matches the prefix of a multi-level path
    /// </summary>
    /// <param name="fileName">Current node path</param>
    /// <param name="path">Target path</param>
    /// Does <returns> match </returns>
    private static bool IsPathMatch(string fileName, string path)
    {
        // Matches whether the path starts with the specified prefix and is aligned with the path separator
        return path.StartsWith(fileName, StringComparison.OrdinalIgnoreCase) 
               && (path.Length == fileName.Length || path[fileName.Length] == '\\');
    }

    /// <summary>
    /// Get the remaining path after removing the current node from the path
    /// </summary>
    /// <param name="fileName">Current node path</param>
    /// <param name="path">Full path</param>
    /// <returns>Remaining path, if no match returns null</returns>
    private static string? GetRemainingPath(string fileName, string path)
    {
        if (IsPathMatch(fileName, path))
        {
            return path.Length > fileName.Length ? path.Substring(fileName.Length + 1) : "";
        }
        return null;
    }
    public static ObservableCollection<FileTreeNode<T>> FilterEmptyNodes<T>(ObservableCollection<FileTreeNode<T>> nodes)
    {
        // Recursively filter nodes
        ObservableCollection<FileTreeNode<T>> Filter(ObservableCollection<FileTreeNode<T>> inputNodes)
        {
            var filteredNodes = new ObservableCollection<FileTreeNode<T>>();

            foreach (var node in inputNodes)
            {
                // Process child nodes recursively
                node.Children = Filter(node.Children);

                // If it is a directory and has no child nodes, skip the current node.
                if (node.IsDirectory && !node.Children.Any())
                {
                    continue;
                }

                // Otherwise keep the node
                filteredNodes.Add(node);
            }

            return filteredNodes;
        }

        return Filter(nodes);
    }
}
