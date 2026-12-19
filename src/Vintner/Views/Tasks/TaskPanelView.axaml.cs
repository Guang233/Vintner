using Avalonia.Controls;
using Vintner.Animation;

namespace Vintner.Views.Tasks;

public partial class TaskPanelView : UserControl
{
    public TaskPanelView()
    {
        InitializeComponent();

        // A task started while the panel is open drops into place; the rows already there when
        // it opens come with the flyout.
        TaskList.ContainerPrepared += (_, e) =>
        {
            if (TaskList.IsLoaded)
            {
                Choreo.Enter(e.Container, Moves.TaskRow);
            }
        };
    }
}
