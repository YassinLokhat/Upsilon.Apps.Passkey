using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Upsilon.Apps.Passkey.GUI.Avalonia.ViewModels;
using Upsilon.Apps.Passkey.GUI.Avalonia.Views;

namespace Upsilon.Apps.Passkey.GUI.Avalonia;

internal sealed partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);

        // Explicitly instantiate the ViewLocator so the analyzer sees it
        DataTemplates.Add(new ViewLocator());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow
            {
                DataContext = new MainViewModel(),
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}