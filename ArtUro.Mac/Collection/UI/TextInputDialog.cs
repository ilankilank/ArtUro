using System;
using System.Threading.Tasks;
using AtelierIndexDesktop;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace AtelierIndexDesktop.Collection.UI;

public class TextInputDialog : Window
{
    private readonly TextBox _textBox;

    public TextInputDialog(string title, string prompt, string defaultValue = "")
    {
        Title = title;
        Width = 400;
        Height = 165;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = AvaloniaThemeManager.Brush("PaperBrush");

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto"),
            Margin = new Thickness(18, 16, 18, 16)
        };

        var promptBlock = new TextBlock
        {
            Text = prompt,
            FontWeight = FontWeight.SemiBold,
            FontSize = 12,
            Foreground = AvaloniaThemeManager.Brush("InkBrush"),
            Margin = new Thickness(0, 0, 0, 10)
        };
        Grid.SetRow(promptBlock, 0);

        _textBox = new TextBox
        {
            Text = defaultValue,
            FontSize = 12,
            Padding = new Thickness(8, 6),
            Margin = new Thickness(0, 0, 0, 16)
        };
        _textBox.KeyDown += (s, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                Close(_textBox.Text?.Trim());
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close(null);
            }
        };
        Grid.SetRow(_textBox, 1);

        var buttonBar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 10
        };
        var cancelBtn = new Button
        {
            Content = "Annulla",
            Classes = { "secondary" },
            Padding = new Thickness(14, 6),
            FontSize = 11
        };
        cancelBtn.Click += (_, _) => Close(null);

        var confirmBtn = new Button
        {
            Content = "Conferma",
            Classes = { "vermilion" },
            Padding = new Thickness(18, 6),
            FontSize = 11
        };
        confirmBtn.Click += (_, _) => Close(_textBox.Text?.Trim());

        buttonBar.Children.AddRange([cancelBtn, confirmBtn]);
        Grid.SetRow(buttonBar, 2);

        root.Children.AddRange([promptBlock, _textBox, buttonBar]);
        Content = root;

        Opened += (_, _) =>
        {
            _textBox.Focus();
            _textBox.SelectAll();
        };
    }

    public static async Task<string?> PromptAsync(Window owner, string title, string prompt, string defaultValue = "")
    {
        var dlg = new TextInputDialog(title, prompt, defaultValue);
        return await dlg.ShowDialog<string?>(owner);
    }
}
