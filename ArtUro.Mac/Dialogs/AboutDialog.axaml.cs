using Avalonia.Controls;
using Avalonia.Input;

namespace AtelierIndexDesktop.Dialogs;

public partial class AboutDialog : Window
{
    internal event Action? ContactEmailSaved;

    public AboutDialog()
    {
        InitializeComponent();
        Guide.CloseRequested += Close;
        Guide.ContactEmailSaved += _ => ContactEmailSaved?.Invoke();
    }

    protected override void OnOpened(EventArgs e)
    {
        if (Screens.ScreenFromVisual(this) is { } screen)
        {
            var availableHeight = Math.Max(320, screen.WorkingArea.Height / screen.Scaling - 48);
            var availableWidth = Math.Max(400, screen.WorkingArea.Width / screen.Scaling - 48);
            MinHeight = Math.Min(MinHeight, availableHeight);
            MinWidth = Math.Min(MinWidth, availableWidth);
            Height = Math.Min(Height, availableHeight);
            Width = Math.Min(Width, availableWidth);
        }
        base.OnOpened(e);
        Guide.FocusCloseButton();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }
}
