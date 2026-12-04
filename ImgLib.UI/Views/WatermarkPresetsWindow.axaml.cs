using Avalonia.Controls;
using Avalonia.Interactivity;
using ImgLib.UI.Services.Acrylic;

namespace ImgLib.UI.Views;

public partial class WatermarkPresetsWindow : Window
{
    public WatermarkPresetsWindow()
    {
        AcrylicWindowAttachment.ConfigurePlatformDecorations(this);
        InitializeComponent();
        AcrylicWindowAttachment.Attach(this);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        Close();
    }
}
