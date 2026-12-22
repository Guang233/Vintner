using System.Collections.ObjectModel;

namespace Vintner.ViewModels;

/// <summary>Reloading a list without rebuilding it when all that happened is that entries were removed.</summary>
public static class ListSync
{
    /// <summary>
    /// Makes <paramref name="list"/> hold <paramref name="next"/>. When only entries were removed,
    /// they are removed one by one (so the view can close the gap, see <c>CloseUp</c>) and the
    /// others take their new values in place; any other change starts the list afresh.
    /// </summary>
    public static void Load<T, TKey>(this ObservableCollection<T> list, IReadOnlyList<T> next, Func<T, TKey> key)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(next);
        var gone = new List<int>();
        var kept = 0;
        for (var i = 0; i < list.Count; i++)
        {
            if (kept < next.Count && EqualityComparer<TKey>.Default.Equals(key(list[i]), key(next[kept])))
            {
                kept++;
            }
            else
            {
                gone.Add(i);
            }
        }

        if (kept < next.Count || kept == 0)
        {
            list.Clear();
            foreach (var item in next)
            {
                list.Add(item);
            }

            return;
        }

        for (var i = gone.Count - 1; i >= 0; i--)
        {
            list.RemoveAt(gone[i]);
        }

        for (var i = 0; i < next.Count; i++)
        {
            if (!ReferenceEquals(list[i], next[i]))
            {
                list[i] = next[i];
            }
        }
    }
}
