using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace BBDown.Gui;

internal enum PromptKind
{
    Video,
    Audio,
    Quality,
}

public sealed record TrackChoice(int Index, string Text)
{
    public override string ToString() => $"{Index}. {Text}";
}

public sealed class TrackRow
{
    public int Index { get; init; }
    public string Name { get; init; } = "";
    public string Resolution { get; init; } = "";
    public string Codec { get; init; } = "";
    public string Fps { get; init; } = "";
    public string Bitrate { get; init; } = "";
    public string Size { get; init; } = "";
    public string Raw { get; init; } = "";
    public TrackChoice Choice { get; init; } = new(0, "");
}

public partial class TrackChoiceWindow : Window
{
    private TrackChoice? _selectedChoice;

    internal TrackChoice? SelectedChoice => _selectedChoice;

    internal TrackChoiceWindow(string title, IReadOnlyList<TrackChoice> choices)
    {
        InitializeComponent();
        Title = title;
        HeaderTitle.Text = title;
        Heading.Text = title;

        var source = choices.Count == 0 ? [new TrackChoice(0, "默认 0")] : choices;
        ChoiceGrid.ItemsSource = source.Select(BuildRow).ToList();
        if (ChoiceGrid.Items.Count > 0)
        {
            ChoiceGrid.SelectedIndex = 0;
        }

        Loaded += (_, _) => GuiSettings.Load().ChoiceDialog?.ApplyTo(this);
        Closing += (_, _) => GuiSettings.Update(settings => settings.ChoiceDialog = WindowPlacement.From(this));
    }

    private static TrackRow BuildRow(TrackChoice choice)
    {
        var parts = ExtractBracketParts(choice.Text);
        return new TrackRow
        {
            Index = choice.Index,
            Name = parts.ElementAtOrDefault(0) ?? choice.Text,
            Resolution = parts.ElementAtOrDefault(1) ?? "",
            Codec = parts.ElementAtOrDefault(2) ?? "",
            Fps = parts.ElementAtOrDefault(3) ?? "",
            Bitrate = parts.ElementAtOrDefault(4) ?? "",
            Size = parts.ElementAtOrDefault(5) ?? "",
            Raw = choice.Text,
            Choice = choice,
        };
    }

    private static List<string> ExtractBracketParts(string text) =>
        BracketRegex()
            .Matches(text)
            .Select(match => match.Groups[1].Value.Trim())
            .Where(value => value.Length > 0)
            .ToList();

    private void AcceptSelection()
    {
        _selectedChoice = (ChoiceGrid.SelectedItem as TrackRow)?.Choice ?? new TrackChoice(0, "默认 0");
        DialogResult = true;
        Close();
    }

    private void OkButton_Click(object sender, RoutedEventArgs e) => AcceptSelection();

    private void DefaultButton_Click(object sender, RoutedEventArgs e)
    {
        _selectedChoice = null;
        DialogResult = false;
        Close();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        _selectedChoice = null;
        DialogResult = false;
        Close();
    }

    private void ChoiceGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ChoiceGrid.SelectedItem is TrackRow) AcceptSelection();
    }

    [GeneratedRegex("\\[([^\\]]+)\\]")]
    private static partial Regex BracketRegex();
}
