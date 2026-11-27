using System.Collections.ObjectModel;
using Deskbar.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Deskbar;

public sealed class WidgetChoice
{
    public WidgetChoice(WidgetDefinition definition, bool enabled)
    {
        Id = definition.Id;
        Label = $"{definition.Name} — {definition.Description}";
        Enabled = enabled;
    }

    public string Id { get; }
    public string Label { get; }
    public bool Enabled { get; set; }
}

public sealed partial class WidgetPicker : UserControl
{
    private readonly string[] _unavailableIds;

    public ObservableCollection<WidgetChoice> Choices { get; }

    public WidgetPicker(IReadOnlyList<string> enabledWidgets)
    {
        var enabledIds = enabledWidgets.ToHashSet(StringComparer.Ordinal);
        var knownIds = WidgetCatalog.Definitions.Select(definition => definition.Id).ToHashSet(StringComparer.Ordinal);
        _unavailableIds = enabledWidgets.Where(id => !knownIds.Contains(id)).ToArray();
        Choices = new ObservableCollection<WidgetChoice>(
            WidgetCatalog.GetEnabledInOrder(enabledWidgets)
                .Concat(WidgetCatalog.Definitions.Where(definition => !enabledIds.Contains(definition.Id)))
                .Select(definition => new WidgetChoice(definition, enabledIds.Contains(definition.Id))));
        InitializeComponent();
    }

    public List<string> GetEnabledIds() =>
        Choices.Where(choice => choice.Enabled)
            .Select(choice => choice.Id)
            .Concat(_unavailableIds)
            .ToList();

    private void MoveUp_Click(object sender, RoutedEventArgs args) => MoveSelected(-1);

    private void MoveDown_Click(object sender, RoutedEventArgs args) => MoveSelected(1);

    private void MoveSelected(int direction)
    {
        if (WidgetList.SelectedItem is not WidgetChoice selected)
        {
            return;
        }

        var index = Choices.IndexOf(selected);
        var target = index + direction;
        if (index >= 0 && target >= 0 && target < Choices.Count)
        {
            Choices.Move(index, target);
            WidgetList.SelectedItem = selected;
        }
    }
}
