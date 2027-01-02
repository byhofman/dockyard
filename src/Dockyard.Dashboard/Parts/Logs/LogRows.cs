using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Dockyard.Dashboard.Common;

namespace Dockyard.Dashboard.Parts.Logs;

// A log's rows, which can all change with one notice to the list that shows them.
sealed class LogRows : ObservableCollection<LogRow>
{
    public void Replace(IEnumerable<LogRow> rows)
    {
        Items.Clear();
        foreach (var row in rows) Items.Add(row);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
