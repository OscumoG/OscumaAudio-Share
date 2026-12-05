namespace OscumaAudioShare;

internal static class ProcessCapturePolicy
{
    public static bool IsRelated(int candidate, int own, IReadOnlyDictionary<int, int> parents) =>
        candidate <= 0 || own <= 0 || IsAncestor(candidate, own, parents) || IsAncestor(own, candidate, parents);

    // Exited launchers can be absent from a valid Toolhelp snapshot. A known
    // ancestor/descendant or a malformed cyclic chain is never selectable.
    private static bool IsAncestor(int ancestor, int child, IReadOnlyDictionary<int, int> parents)
    {
        var seen = new HashSet<int>();
        int current = child;
        for (int depth = 0; current > 0 && depth < 1024; depth++)
        {
            if (current == ancestor) return true;
            if (!seen.Add(current)) return true;
            if (!parents.TryGetValue(current, out current)) return false;
        }
        return current > 0; // Reject a tree too deep to verify within the bound.
    }
}
