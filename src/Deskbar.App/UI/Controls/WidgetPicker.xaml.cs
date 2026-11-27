using System.Collections.ObjectModel;
using Deskbar.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Foundation;

namespace Deskbar;

public sealed class WidgetChoice
{
    public WidgetChoice(WidgetDefinition definition, bool enabled)
    {
        Id = definition.Id;
        Name = definition.Name;
        Label = $"{definition.Name} — {definition.Description}";
        DragLabel = $"{definition.Name} verschieben";
        Enabled = enabled;
    }

    public string Id { get; }
    public string Name { get; }
    public string Label { get; }
    public string DragLabel { get; }
    public bool Enabled { get; set; }
}

public sealed partial class WidgetPicker : UserControl
{
    private readonly string[] _unavailableIds;
    private WidgetChoice? _draggedChoice;
    private double _dragStartY;
    private double _dragDistance;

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

    private void DragHandle_DragStarted(object sender, DragStartedEventArgs args)
    {
        if (sender is Thumb { DataContext: WidgetChoice choice } handle)
        {
            _draggedChoice = choice;
            _dragStartY = handle.TransformToVisual(WidgetList)
                .TransformPoint(new Point(0, args.VerticalOffset)).Y;
            _dragDistance = 0;
            WidgetList.SelectedItem = choice;
            DragStatus.Text = $"Ziel: {choice.Name}";
        }
    }

    private void DragHandle_DragDelta(object sender, DragDeltaEventArgs args)
    {
        if (_draggedChoice is null)
        {
            return;
        }

        _dragDistance += args.VerticalChange;
        var target = FindDropTarget(_dragStartY + _dragDistance);
        if (target >= 0)
        {
            DragStatus.Text = $"Ziel: {Choices[target].Name}";
        }
    }

    private void DragHandle_DragCompleted(object sender, DragCompletedEventArgs args)
    {
        var choice = _draggedChoice;
        _draggedChoice = null;
        DragStatus.Text = string.Empty;
        if (choice is null)
        {
            return;
        }

        var source = Choices.IndexOf(choice);
        var target = args.Canceled ? -1 : FindDropTarget(_dragStartY + args.VerticalChange);
        if (source >= 0 && target >= 0 && source != target)
        {
            Choices.Move(source, target);
        }

        WidgetList.SelectedItem = choice;
    }

    private int FindDropTarget(double position)
    {
        var target = -1;
        for (var index = 0; index < Choices.Count; index++)
        {
            if (WidgetList.ContainerFromIndex(index) is not FrameworkElement container)
            {
                continue;
            }

            target = index;
            var top = container.TransformToVisual(WidgetList).TransformPoint(new Point()).Y;
            if (position < top + container.ActualHeight)
            {
                break;
            }
        }

        return target;
    }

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
