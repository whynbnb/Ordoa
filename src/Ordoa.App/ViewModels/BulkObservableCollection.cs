using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Ordoa.App.ViewModels;

/// <summary>
/// Observable collection with a single-reset bulk replacement so the list
/// control is not recreated once per item when the entire contents change.
/// </summary>
internal sealed class BulkObservableCollection<T> : ObservableCollection<T>
{
    public void ResetWith(IReadOnlyList<T> items)
    {
        Items.Clear();
        for (var i = 0; i < items.Count; i++)
            Items.Add(items[i]);

        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
