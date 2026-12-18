using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace ScreenBoxDrawer
{
    public partial class App : System.Windows.Application
    {
        private LowLevelMouseHook? _mouseHook;
        private MainWindow? _overlay;
        private Forms.NotifyIcon? _notifyIcon;
        private Forms.ContextMenuStrip? _trayMenu;
        private System.Drawing.Icon? _trayIcon;
        private CaptureWindow? _captureWindow;
        private StartupWindow? _startupWindow;
        private AppSettings _settings = new();
        private Forms.ToolStripMenuItem? _captureMenuItem;
        private bool _captureTransitioning;
        private Mutex? _instanceMutex;
        private ReplaceInstancePipeServer? _replaceInstanceServer;

        private const string InstanceMutexName =
            @"Local\ScreenBoxDrawer.SingleInstance.v1";
        private const string ReplacementPipeName =
            "ScreenBoxDrawer.ReplaceInstance.v1";

        private static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new(-4);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

        protected override void OnStartup(StartupEventArgs e)
        {
            try
            {
                SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"SetProcessDpiAwarenessContext failed: {ex}");
            }

            base.OnStartup(e);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            if (!TryBecomeOnlyInstance())
            {
                Shutdown();
                return;
            }

            try
            {
                _startupWindow = new StartupWindow();
                _startupWindow.Show();
                var splashHandle =
                    new WindowInteropHelper(_startupWindow).EnsureHandle();
                _startupWindow.Activate();
                _startupWindow.Topmost = true;
                NativeMethods.SetForegroundWindow(splashHandle);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"StartupWindow could not be shown: {ex}");
                _startupWindow = null;
            }

            try
            {
                _settings = SettingsStore.Load();
            }
            catch (Exception ex) when (
                ex is IOException ||
                ex is UnauthorizedAccessException ||
                ex is JsonException)
            {
                System.Windows.MessageBox.Show(
                    $"Could not load saved settings. Default settings will be used.\n\n{ex.Message}",
                    "ScreenBoxDrawer",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
                _settings = new AppSettings();
            }

            _overlay = new MainWindow(_settings);
            MainWindow = _overlay;
            _overlay.ClearRequested += (_, _) => _mouseHook?.CancelDrawing();
            _overlay.CaptureRequested += (_, _) => ToggleCaptureMode();
            _overlay.Show();

            _mouseHook = new LowLevelMouseHook(_overlay);
            if (!_mouseHook.Start(out var hookError))
            {
                System.Windows.MessageBox.Show(
                    $"The mouse input hook could not be installed. Drawing will not work.\n\n{hookError}",
                    "ScreenBoxDrawer",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Error);
            }

            CreateTrayIcon();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_startupWindow?.IsVisible == true)
                _startupWindow.Close();
            _startupWindow = null;
            _captureWindow?.Close();
            _mouseHook?.Stop();
            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
            }
            _trayIcon?.Dispose();
            _trayMenu?.Dispose();
            _replaceInstanceServer?.Dispose();
            _replaceInstanceServer = null;
            _instanceMutex?.Dispose();
            _instanceMutex = null;
            base.OnExit(e);
        }

        private bool TryBecomeOnlyInstance()
        {
            try
            {
                _instanceMutex = new Mutex(
                    false,
                    InstanceMutexName);

                var firstInstance =
                    _instanceMutex.WaitOne(
                        TimeSpan.Zero,
                        exitContext: false);

                if (firstInstance)
                {
                    StartReplacementServer();
                    return true;
                }

                var requestAccepted =
                    RequestExistingInstanceReplacement();
                if (!requestAccepted)
                    return false;

                var replacementLockAcquired = false;
                try
                {
                    replacementLockAcquired =
                        _instanceMutex.WaitOne(
                            TimeSpan.FromSeconds(6),
                            exitContext: false);
                }
                catch (AbandonedMutexException)
                {
                    replacementLockAcquired = true;
                }
                if (!replacementLockAcquired)
                {
                    return false;
                }

                StartReplacementServer();
                return true;
            }
            catch (Exception ex) when (
                ex is AbandonedMutexException ||
                ex is IOException ||
                ex is UnauthorizedAccessException)
            {
                Debug.WriteLine(
                    $"Single-instance initialization failed: {ex}");
                return false;
            }
        }

        private void StartReplacementServer()
        {
            _replaceInstanceServer = new ReplaceInstancePipeServer(
                ReplacementPipeName,
                () =>
                {
                    Dispatcher.BeginInvoke(
                        new Action(Shutdown));
                });
            _replaceInstanceServer.Start();
        }

        private static bool RequestExistingInstanceReplacement()
        {
            try
            {
                using var client = new NamedPipeClientStream(
                    ".",
                    ReplacementPipeName,
                    PipeDirection.InOut,
                    PipeOptions.Asynchronous);
                client.Connect(TimeSpan.FromSeconds(3));

                using var reader = new System.IO.BinaryReader(
                    client,
                    System.Text.Encoding.UTF8,
                    leaveOpen: true);
                using var writer = new System.IO.BinaryWriter(
                    client,
                    System.Text.Encoding.UTF8,
                    leaveOpen: true);

                writer.Write("replace");
                writer.Flush();
                var responseTask = Task.Run(
                    () => reader.ReadString());
                var ack = responseTask.Wait(
                    TimeSpan.FromSeconds(3))
                    ? responseTask.Result
                    : null;
                return string.Equals(
                    ack,
                    "ack",
                    StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (
                ex is IOException ||
                ex is TimeoutException ||
                ex is UnauthorizedAccessException)
            {
                Debug.WriteLine(
                    $"Could not replace the existing instance: {ex}");
                return false;
            }
        }

        private void CreateTrayIcon()
        {
            _trayMenu = new Forms.ContextMenuStrip();
            _trayMenu.Items.Add("Settings...", null, (_, _) => OpenSettings());
            _captureMenuItem = new Forms.ToolStripMenuItem(
                "Capture screen",
                null,
                (_, _) => ToggleCaptureMode())
            {
                Enabled = _settings.CaptureEnabled
            };
            _trayMenu.Items.Add(_captureMenuItem);
            _trayMenu.Items.Add("Clear all boxes", null, (_, _) =>
                Dispatcher.BeginInvoke(new Action(() => _overlay?.ClearBoxes())));
            _trayMenu.Items.Add(new Forms.ToolStripSeparator());
            _trayMenu.Items.Add("Exit", null, (_, _) =>
                Dispatcher.BeginInvoke(new Action(Shutdown)));

            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "screenboxdrawer.ico");
            _trayIcon = new System.Drawing.Icon(iconPath);
            _notifyIcon = new Forms.NotifyIcon
            {
                Icon = _trayIcon,
                Text = "ScreenBoxDrawer",
                ContextMenuStrip = _trayMenu,
                Visible = true
            };
            _notifyIcon.DoubleClick += (_, _) => OpenSettings();
        }

        private void ToggleCaptureMode()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_settings.CaptureEnabled)
                    return;

                if (_captureTransitioning)
                    return;

                if (_captureWindow != null)
                {
                    _captureTransitioning = true;
                    _captureWindow.Close();
                    return;
                }

                if (_overlay == null)
                    return;

                _captureTransitioning = true;
                _overlay.SetCaptureModeActive(true);
                try
                {
                    var captureWindow = new CaptureWindow(_settings);
                    captureWindow.Closed += CaptureWindow_Closed;
                    _captureWindow = captureWindow;
                    captureWindow.Show();
                    _captureTransitioning = false;
                }
                catch (Exception ex) when (
                    ex is ArgumentException ||
                    ex is ExternalException ||
                    ex is InvalidOperationException)
                {
                    _captureTransitioning = false;
                    _overlay.SetCaptureModeActive(false);
                    System.Windows.MessageBox.Show(
                        $"The screen could not be captured.\n\n{ex.Message}",
                        "ScreenBoxDrawer",
                        System.Windows.MessageBoxButton.OK,
                        System.Windows.MessageBoxImage.Warning);
                }
            }));
        }

        private void CaptureWindow_Closed(object? sender, EventArgs e)
        {
            if (ReferenceEquals(sender, _captureWindow))
                _captureWindow = null;

            _captureTransitioning = false;
            _overlay?.SetCaptureModeActive(false);
        }

        private void OpenSettings()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_overlay == null)
                    return;

                var window = new SettingsWindow(_settings, _overlay);
                window.ShowDialog();
                if (window.SavedSettings != null)
                {
                    _settings = window.SavedSettings;
                    if (_captureMenuItem != null)
                        _captureMenuItem.Enabled = _settings.CaptureEnabled;

                    if (!_settings.CaptureEnabled && _captureWindow != null)
                        _captureWindow.Close();
                }
            }));
        }

        private sealed class ReplaceInstancePipeServer : IDisposable
        {
            private readonly string _pipeName;
            private readonly Action _replacementRequested;
            private readonly CancellationTokenSource _cancellation =
                new();
            private NamedPipeServerStream? _activeServer;
            private Task? _listenerTask;

            public ReplaceInstancePipeServer(
                string pipeName,
                Action replacementRequested)
            {
                _pipeName = pipeName;
                _replacementRequested = replacementRequested;
            }

            public void Start()
            {
                _listenerTask = Task.Run(ListenLoop);
            }

            private async Task ListenLoop()
            {
                while (!_cancellation.IsCancellationRequested)
                {
                    NamedPipeServerStream? server = null;
                    try
                    {
                        server = new NamedPipeServerStream(
                            _pipeName,
                            PipeDirection.InOut,
                            1,
                            PipeTransmissionMode.Byte,
                            PipeOptions.Asynchronous);
                        _activeServer = server;

                        await server.WaitForConnectionAsync(
                            _cancellation.Token);

                        using var reader = new System.IO.BinaryReader(
                            server,
                            System.Text.Encoding.UTF8,
                            leaveOpen: true);
                        using var writer = new System.IO.BinaryWriter(
                            server,
                            System.Text.Encoding.UTF8,
                            leaveOpen: true);

                        var request =
                            await Task.Run(
                                () => reader.ReadString());
                        if (!string.Equals(
                                request,
                                "replace",
                                StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        writer.Write("ack");
                        writer.Flush();
                        _replacementRequested();
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (IOException)
                    {
                    }
                    catch (ObjectDisposedException)
                    {
                        break;
                    }
                    finally
                    {
                        if (ReferenceEquals(_activeServer, server))
                            _activeServer = null;
                        server?.Dispose();
                    }
                }
            }

            public void Dispose()
            {
                _cancellation.Cancel();
                try
                {
                    _activeServer?.Dispose();
                }
                catch
                {
                }

                try
                {
                    _listenerTask?.Wait(
                        TimeSpan.FromSeconds(1));
                }
                catch
                {
                }

                _cancellation.Dispose();
            }
        }
    }
}
