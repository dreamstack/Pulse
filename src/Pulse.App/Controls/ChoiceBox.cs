using System.Windows;
using System.Windows.Controls;

namespace Pulse.App.Controls;

internal sealed record Choice<T>(T Value, string Label);

internal sealed class ChoiceBox<T> : ComboBox
{
    private Choice<T>[] choices = [];
    private bool applying;

    public ChoiceBox(string name, Action<T> changed)
    {
        DisplayMemberPath = nameof(Choice<T>.Label);
        SelectedValuePath = nameof(Choice<T>.Value);
        // An implicit WPF style lookup on a derived control uses its exact type.
        SetResourceReference(StyleProperty, typeof(ComboBox));
        Ui.Name(this, name);
        SelectionChanged += (_, _) =>
        {
            if (!applying && SelectedItem is Choice<T> item)
                changed(item.Value);
        };
    }

    public void Update(IEnumerable<Choice<T>> items, T value)
    {
        var next = items as Choice<T>[] ?? items.ToArray();
        if (choices.SequenceEqual(next) && SelectedItem is Choice<T> choice &&
            EqualityComparer<T>.Default.Equals(choice.Value, value))
        {
            return;
        }

        applying = true;
        try
        {
            if (!choices.SequenceEqual(next))
            {
                choices = next;
                ItemsSource = choices;
            }
            SelectedItem = Array.Find(choices, item => EqualityComparer<T>.Default.Equals(item.Value, value));
        }
        finally
        {
            applying = false;
        }
    }
}
