namespace Vintner.Controls;

/// <summary>
/// An items panel that shows its items in separate groups. <see cref="SelectionDrop"/> flows
/// between items of one group and is handed over to an item of another.
/// </summary>
public interface IItemGroups
{
    bool InSameGroup(int firstIndex, int secondIndex);
}
