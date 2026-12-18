using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Navigation;
using System.Windows.Threading;

namespace ScreenBoxDrawer
{
    public partial class StartupWindow : Window
    {
        private readonly DispatcherTimer _closeTimer;

        public StartupWindow()
        {
            InitializeComponent();

            VersionText.Text =
                $"Version {GetApplicationVersion()}";

            _closeTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(2450)
            };
            _closeTimer.Tick += CloseTimer_Tick;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            Title = "ScreenBoxDrawer";
            _closeTimer.Start();
        }

        private void CloseTimer_Tick(object? sender, EventArgs e)
        {
            _closeTimer.Stop();

            var fade = new DoubleAnimation
            {
                From = 1,
                To = 0,
                Duration = TimeSpan.FromMilliseconds(550)
            };
            fade.Completed += (_, _) => Close();
            BeginAnimation(OpacityProperty, fade);
        }

        private void StartupWindow_Closed(object? sender, EventArgs e)
        {
            _closeTimer.Stop();
        }

        private void DeveloperLink_RequestNavigate(
            object sender,
            RequestNavigateEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = e.Uri.AbsoluteUri,
                    UseShellExecute = true
                });
            }
            catch
            {
            }
            e.Handled = true;
        }

        private static string GetApplicationVersion()
        {
            var assembly =
                Assembly.GetEntryAssembly() ??
                Assembly.GetExecutingAssembly();
            var informationalVersion =
                assembly
                    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
                    .InformationalVersion;

            if (!string.IsNullOrWhiteSpace(informationalVersion))
            {
                var version = informationalVersion.Split('+')[0];
                if (!string.IsNullOrWhiteSpace(version))
                    return version;
            }

            var assemblyVersion = assembly.GetName().Version;
            return assemblyVersion == null
                ? "1.0.0"
                : $"{assemblyVersion.Major}.{assemblyVersion.Minor}.{assemblyVersion.Build}";
        }
    }
}
