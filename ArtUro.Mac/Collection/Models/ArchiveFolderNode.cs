using System.Collections.Generic;

namespace AtelierIndexDesktop.Collection.Models;

public sealed class ArchiveFolderNode
{
    public string Name { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public string RelativePath { get; set; } = string.Empty;
    public int ItemCount { get; set; }
    public List<ArchiveFolderNode> Subfolders { get; set; } = [];
}
