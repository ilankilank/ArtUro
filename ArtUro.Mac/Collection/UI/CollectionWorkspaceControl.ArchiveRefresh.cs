using AtelierIndexDesktop.Collection.Models;
using AtelierIndexDesktop.Collection.Services;

namespace AtelierIndexDesktop.Collection.UI;

public partial class CollectionWorkspaceControl
{
    private void NormalizeSelectedArchiveFolder(List<ArchiveRoot> archives)
    {
        if (string.IsNullOrWhiteSpace(_selectedArchivePrefix)) return;
        var root = archives.Where(archive => CollectionPaths.Equal(_selectedArchivePrefix, archive.Path) ||
            CollectionPaths.IsWithin(_selectedArchivePrefix, archive.Path)).OrderByDescending(archive => archive.Path.Length).FirstOrDefault();
        if (root is null)
        {
            _selectedArchivePrefix = null;
            if (_currentTab == CollectionSectionTab.Archive || _currentTab == CollectionSectionTab.Tag)
            {
                _currentTab = CollectionSectionTab.AllItems;
                _selectedTag = null;
            }
            UpdateNavStyles();
            return;
        }
        if (CollectionPaths.IsProviderPath(root.Path)) return;
        if (!_archiveFolderTreeCache.TryGetValue(root.Path, out var tree))
            _archiveFolderTreeCache[root.Path] = tree = _manager.GetArchiveFolderTree(root.Path);
        var available = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
        {
            CollectionPaths.Normalize(root.Path)
        };
        void Collect(IEnumerable<ArchiveFolderNode> nodes)
        {
            foreach (var node in nodes) { available.Add(CollectionPaths.Normalize(node.FullPath)); Collect(node.Subfolders); }
        }
        Collect(tree);
        _expandedArchivePaths.RemoveWhere(path => CollectionPaths.IsWithin(path, root.Path) && !available.Contains(CollectionPaths.Normalize(path)));
        var candidate = CollectionPaths.Normalize(_selectedArchivePrefix);
        while (!available.Contains(candidate) && CollectionPaths.IsWithin(candidate, root.Path))
            candidate = Path.GetDirectoryName(candidate) ?? root.Path;
        _selectedArchivePrefix = available.Contains(candidate) ? candidate : root.Path;
    }
}
