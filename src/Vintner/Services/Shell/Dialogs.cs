using System.Collections.ObjectModel;
using Avalonia.Threading;

namespace Vintner.Services.Shell;

/// <summary>Handed to a dialog's view model so it can close itself.</summary>
public interface IDialog
{
    void Dismiss();
}

/// <summary>An open dialog: its view model, shown through the view locator.</summary>
public sealed class DialogEntry : IDialog
{
    private readonly DialogManager _owner;

    internal DialogEntry(DialogManager owner) => _owner = owner;

    public object? Content { get; internal set; }

    public void Dismiss() => _owner.Close(this);
}

/// <summary>
/// The open dialogs, oldest first. <see cref="Controls.DialogHost"/> shows the last one as a
/// floating island over a scrim; a dialog opened from another stacks on top of it.
/// </summary>
public sealed class DialogManager
{
    public ObservableCollection<DialogEntry> Open { get; } = [];

    public event EventHandler? Changed;

    public bool IsOpen => Open.Count > 0;

    /// <summary>Shows the view model made by <paramref name="create"/>; callable from any thread.</summary>
    public void Show(Func<IDialog, object> create)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Show(create));
            return;
        }

        var entry = new DialogEntry(this);
        entry.Content = create(entry);
        Open.Add(entry);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal void Close(DialogEntry entry)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Close(entry));
            return;
        }

        if (Open.Remove(entry))
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
