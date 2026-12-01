using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Application = Avalonia.Application;

namespace AtelierIndexDesktop;

public partial class App : Application
{
    private Services.ProfileLease? _profileLease;
    public static Func<System.Threading.Tasks.Task>? MobilePreparationAsync { get; set; }
    private Controls.MobileStartupControl? _mobileStartup;
    public static void SuspendMobile() { if (Current is App app) app._mobileStartup?.Suspend(); }
    public static void ResumeMobile() { if (Current is App app && app._mobileStartup is { } startup) _ = startup.ResumeAsync(); }
    public override void Initialize()
    {
#if !ANDROID && !IOS
        NativeSplashScreen.SetStatus("Inizializzazione temi e risorse...");
#endif
        AvaloniaXamlLoader.Load(this);
        Resources["EditorialSerif"] = AvaloniaThemeManager.EditorialSerif;
#if ANDROID || IOS
        Services.MobileThemePreferences.Restore();
#else
        AvaloniaThemeManager.ApplyTheme(
            string.Equals(UiPreferencesStore.Load().Theme, "Ottanio", StringComparison.OrdinalIgnoreCase)
                ? AppThemeMode.Ottanio : AppThemeMode.Amaranto);
#endif
        DownloadQueueManager.ExportToProviderAsync = MappedStorage.ExportDownloadAsync;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime or ISingleViewApplicationLifetime)
        {
            try
            {
                _profileLease = Services.ProfileLease.Acquire(Services.ApplicationDataPaths.DirectoryPath);
                AppDomain.CurrentDomain.ProcessExit += (_, _) => _profileLease?.Dispose();
            }
            catch (Exception ex)
            {
                var message = new TextBlock { Text = ex.Message, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(24) };
                if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime errorDesktop)
                {
                    errorDesktop.MainWindow = new Window { Title = "ArtUro — profilo non disponibile", Width = 480, Height = 220, Content = message };
#if !ANDROID && !IOS
                    NativeSplashScreen.Close();
#endif
                }
                else if (ApplicationLifetime is ISingleViewApplicationLifetime errorMobile) errorMobile.MainView = message;
                base.OnFrameworkInitializationCompleted();
                return;
            }
        }
#if !ANDROID && !IOS
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            NativeSplashScreen.SetStatus("Caricamento Raccolta e Biblioteca...");
            new Services.BackupService().ApplyPendingRestore();
            Services.MobileThemePreferences.Restore();
            desktop.Exit += (_, _) => _profileLease?.Dispose();

            var args = Environment.GetCommandLineArgs();
            var isMobile = args.Any(a => a.Equals("--mobile", StringComparison.OrdinalIgnoreCase))
                || AppDomain.CurrentDomain.FriendlyName.Contains("Mobile", StringComparison.OrdinalIgnoreCase);

            var mainWin = isMobile ? (Window)new Controls.MobilePreviewWindow() : new MainWindow();
            desktop.MainWindow = mainWin;
            PlatformLauncher.Configure(mainWin);

            NativeSplashScreen.SetStatus("Preparazione interfaccia...");

            // Quando MainWindow è pronta e disegnata a video, chiudiamo la splash con una transizione pulita
            mainWin.Loaded += (s, e) =>
            {
                NativeSplashScreen.SetStatus("Pronto!");
                Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
                {
                    await System.Threading.Tasks.Task.Delay(120);
                    NativeSplashScreen.Close();
                    mainWin.Activate();
                    if (DesktopStartupSmoke.Complete(mainWin, desktop)) return;
                    if (!string.IsNullOrEmpty(Services.BackupService.LastStartupMessage))
                    {
                        var dismiss = new Button { Content = "Continua", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
                        var notice = new Window { Title = "ArtUro — ripristino", Width = 560, Height = 320, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                            Content = new StackPanel { Margin = new Thickness(24), Spacing = 16, Children = {
                                new ScrollViewer { MaxHeight = 200, Content = new TextBlock { Text = Services.BackupService.LastStartupMessage, TextWrapping = Avalonia.Media.TextWrapping.Wrap } }, dismiss } } };
                        dismiss.Click += (_, _) => notice.Close();
                        await notice.ShowDialog(mainWin);
                    }
                });
            };

            // Safety timeout: se per qualsiasi motivo l'evento Loaded ritardasse, chiude comunque la splash
            Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
            {
                await System.Threading.Tasks.Task.Delay(3500);
                NativeSplashScreen.Close();
            });
        }
        else
#endif
        if (ApplicationLifetime is ISingleViewApplicationLifetime singleView)
        {
            _mobileStartup = new Controls.MobileStartupControl();
            singleView.MainView = _mobileStartup;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
