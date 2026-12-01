using Avalonia.Controls;

namespace AtelierIndexDesktop.Controls;

public partial class MobilePreviewWindow : Window
{
    public MobilePreviewWindow()
    {
        Services.MobileThemePreferences.Restore();
        InitializeComponent();
    }
}