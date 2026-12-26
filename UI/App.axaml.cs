using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using GameApp.Core;

namespace GameApp.UI;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow { DataContext = new MainViewModel() };
            desktop.MainWindow = window;
            OneWindow.WhenOpenedAgain(() => Dispatcher.UIThread.Post(() =>
            {
                if (window.TryGetPlatformHandle() is { } handle) OneWindow.BringForward(handle.Handle);
            }));
        }
        base.OnFrameworkInitializationCompleted();
    }
}
