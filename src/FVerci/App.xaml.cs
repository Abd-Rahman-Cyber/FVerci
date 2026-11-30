using Microsoft.UI.Xaml;
using System.Security.Cryptography;
using System.Text;
using Verci.Core;
using Verci.Views;

namespace Verci;

public partial class App : Application
{
    private static Mutex? _singleInstanceMutex;
    private EventWaitHandle? _activationSignal;
    private DispatcherTimer? _activationTimer;
    private AppCoordinator? _coordinator;
    private MainWindow? _mainWindow;

    public App()
    {
        AppLogger.Initialize();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => AppLogger.Info("app: process exiting");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            AppLogger.Error("app: AppDomain unhandled exception", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
            AppLogger.Error("app: unobserved task exception", e.Exception);
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            AppLogger.Error("app: unhandled UI exception", e.Exception);
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        string executablePath = Path.GetFullPath(Environment.ProcessPath ?? AppContext.BaseDirectory);
        string instanceKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(executablePath)))[..16];
        string activationName = $"Local\\Verci_Recreation_Activate_{instanceKey}";
        _activationSignal = new EventWaitHandle(false, EventResetMode.AutoReset, activationName, out _);
        _singleInstanceMutex = new Mutex(true, $"Verci_Recreation_SingleInstance_{instanceKey}", out bool createdNew);
        if (!createdNew)
        {
            AppLogger.Info("app: another instance is already running; requesting its window to open");
            _activationSignal.Set();
            _activationSignal.Dispose();
            _activationSignal = null;
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            Exit();
            return;
        }

        try
        {
            _coordinator = new AppCoordinator();
            // Initialize settings and start media discovery. InitializeAsync can
            // remain pending while Windows opens the SMTC session manager; do not
            // make the first visible window wait for that service.
            Task coordinatorInitialization = _coordinator.InitializeAsync();
            AppLogger.Info("app: creating MainWindow");

            _mainWindow = new MainWindow(_coordinator);
            _mainWindow.Closed += (_, _) =>
            {
                AppLogger.Info("app: MainWindow closed");
                _activationTimer?.Stop();
                _activationTimer = null;
                _activationSignal?.Dispose();
                _activationSignal = null;
                _coordinator.Dispose();
                _singleInstanceMutex?.ReleaseMutex();
                _singleInstanceMutex?.Dispose();
                _singleInstanceMutex = null;
            };

            _activationTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _activationTimer.Tick += (_, _) =>
            {
                try
                {
                    if (_activationSignal?.WaitOne(0) == true)
                    {
                        AppLogger.Info("app: activation signal received; restoring the existing window");
                        _mainWindow?.ShowFromTray();
                    }
                }
                catch (ObjectDisposedException)
                {
                    _activationTimer?.Stop();
                }
            };
            _activationTimer.Start();

            _mainWindow.Activate();
            AppLogger.Info("app: MainWindow activated");
            _ = ObserveCoordinatorInitializationAsync(coordinatorInitialization);
        }
        catch (Exception ex)
        {
            AppLogger.Error("app: OnLaunched failed", ex);
            throw;
        }
    }

    private static async Task ObserveCoordinatorInitializationAsync(Task initialization)
    {
        try
        {
            await initialization;
            AppLogger.Info("app: coordinator initialization completed");
        }
        catch (Exception ex)
        {
            AppLogger.Error("app: coordinator initialization failed", ex);
        }
    }
}
