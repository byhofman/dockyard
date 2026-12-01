using System.ComponentModel;

namespace Dockyard.Dashboard.Common;

// What a column header needs of its list's order: which column it is by, which way, and a click on another column.
interface IListSort : INotifyPropertyChanged
{
    object Column { get; }
    bool Descending { get; }
    void Toggle(object column);
}
