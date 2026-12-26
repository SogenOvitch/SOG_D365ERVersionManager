using CommunityToolkit.Mvvm.ComponentModel;
using D365ERVersionManager.Core.Service;

namespace D365ERVersionManager.Core.ViewModels;

/// <summary>A filter being typed.</summary>
public sealed partial class FilterViewModel(ErVersionFilter filter, Action changed) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Hint))]
    public partial string Field { get; set; } = filter.Field;

    [ObservableProperty]
    public partial string Range { get; set; } = filter.Range;

    public static IReadOnlyList<string> Fields => ErVersionFilter.Fields;

    public string Hint => ErVersionFilter.HintOf(Field);

    public ErVersionFilter Filter => new(Field, Range.Trim());

    partial void OnFieldChanged(string value) => changed();

    partial void OnRangeChanged(string value) => changed();
}
