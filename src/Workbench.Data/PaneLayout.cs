namespace Workbench.Data;

/// <summary>Operations on the binary split-pane tree persisted with a layout.</summary>
public static class PaneLayout
{
    public static IEnumerable<string> SessionIds(PaneNode? root) => EnumerateSessionIds(root, new HashSet<PaneNode>(ReferenceEqualityComparer.Instance));

    private static IEnumerable<string> EnumerateSessionIds(PaneNode? node, HashSet<PaneNode> visited)
    {
        if (node is null || !visited.Add(node)) yield break;
        if (IsLeaf(node))
        {
            yield return node.SessionId!;
            yield break;
        }
        if (node.SessionId is not null) yield break;
        foreach (var id in EnumerateSessionIds(node.First, visited)) yield return id;
        foreach (var id in EnumerateSessionIds(node.Second, visited)) yield return id;
    }

    public static PaneNode Split(PaneNode? root, string activeId, string newId, string orientation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(activeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(newId);
        if (orientation is not ("vertical" or "horizontal"))
            throw new ArgumentException("Orientation must be vertical or horizontal.", nameof(orientation));
        var found = false;
        var result = SplitCore(root, activeId, newId, orientation, ref found);
        if (!found) throw new ArgumentException($"Active session '{activeId}' is not present in the pane tree.", nameof(activeId));
        return result!;
    }

    public static PaneNode Single(string sessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        return new PaneNode { SessionId = sessionId };
    }

    public static PaneNode? Normalize(PaneNode? root, ISet<string> validIds)
    {
        ArgumentNullException.ThrowIfNull(validIds);
        var retained = new HashSet<string>(StringComparer.Ordinal);
        var path = new HashSet<PaneNode>(ReferenceEqualityComparer.Instance);
        return NormalizeCore(root, validIds, retained, path);
    }

    private static PaneNode? SplitCore(PaneNode? node, string activeId, string newId, string orientation, ref bool found)
    {
        if (node is null) return null;
        if (IsLeaf(node))
        {
            if (found || !StringComparer.Ordinal.Equals(node.SessionId, activeId)) return Copy(node);
            found = true;
            return new PaneNode
            {
                First = Copy(node), Second = Single(newId), Orientation = orientation, Ratio = 0.5
            };
        }
        if (node.SessionId is not null) return Copy(node);
        var first = SplitCore(node.First, activeId, newId, orientation, ref found);
        var second = SplitCore(node.Second, activeId, newId, orientation, ref found);
        return new PaneNode { First = first, Second = second, Orientation = node.Orientation, Ratio = node.Ratio };
    }

    private static PaneNode? NormalizeCore(PaneNode? node, ISet<string> validIds, HashSet<string> retained, HashSet<PaneNode> path)
    {
        if (node is null || !path.Add(node)) return null;
        try
        {
            if (IsLeaf(node))
            {
                var id = node.SessionId!;
                return validIds.Contains(id) && retained.Add(id) ? Single(id) : null;
            }
            if (node.SessionId is not null) return null;
            var first = NormalizeCore(node.First, validIds, retained, path);
            var second = NormalizeCore(node.Second, validIds, retained, path);
            if (first is null) return second;
            if (second is null) return first;
            return new PaneNode
            {
                First = first, Second = second,
                Orientation = node.Orientation is "vertical" or "horizontal" ? node.Orientation : "vertical",
                Ratio = double.IsFinite(node.Ratio) ? Math.Clamp(node.Ratio, 0.1, 0.9) : 0.5
            };
        }
        finally { path.Remove(node); }
    }

    private static bool IsLeaf(PaneNode node) => !string.IsNullOrWhiteSpace(node.SessionId) && node.First is null && node.Second is null;

    private static PaneNode Copy(PaneNode node) => new()
    {
        SessionId = node.SessionId, First = node.First is null ? null : Copy(node.First),
        Second = node.Second is null ? null : Copy(node.Second), Orientation = node.Orientation, Ratio = node.Ratio
    };
}
