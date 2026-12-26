using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace GameApp.UI;

/// <summary>A small window with a few lines, a Cancel button and one that goes ahead.</summary>
public abstract partial class Dialog : Window
{
    protected Dialog(string title, string action)
    {
        Title = title;
        Width = 420;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Resource<IBrush>("Ground");
        Foreground = Resource<IBrush>("Ink");

        var theme = Resource<ControlTheme>("PlainButton");
        Cancel = new Button { Content = "Cancel", Theme = theme, IsCancel = true };
        Cancel.Click += (_, _) => Close();
        Accept = new Button { Content = action, Theme = theme, IsDefault = true, Classes = { "primary" } };
        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                Lines,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Margin = new Thickness(0, 18, 0, 0),
                    Children = { Cancel, Accept },
                },
            },
        };
    }

    protected StackPanel Lines { get; } = new() { Spacing = 10 };
    protected Button Accept { get; }
    protected Button Cancel { get; }

    protected TextBox AddBox(string label, string text = "")
    {
        var box = new TextBox
        {
            Text = text,
            Background = Resource<IBrush>("Raised"),
            BorderBrush = Resource<IBrush>("Line"),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 8),
        };
        Avalonia.Automation.AutomationProperties.SetName(box, label);
        Lines.Children.Add(new TextBlock { Text = label });
        Lines.Children.Add(box);
        return box;
    }

    protected static T? Resource<T>(string key) where T : class =>
        Application.Current!.TryGetResource(key, ThemeVariant.Dark, out var value) ? value as T : null;
}

/// <summary>Asks for a game's name. Closes with it, or with null when cancelled.</summary>
public sealed class NameDialog : Dialog
{
    public NameDialog(string title, string action, string name) : base(title, action)
    {
        var box = AddBox("Name", name);
        void Check() => Accept.IsEnabled = !string.IsNullOrWhiteSpace(box.Text);
        box.TextChanged += (_, _) => Check();
        Check();
        Accept.Click += (_, _) => Close(box.Text!.Trim());
        Opened += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
    }
}
