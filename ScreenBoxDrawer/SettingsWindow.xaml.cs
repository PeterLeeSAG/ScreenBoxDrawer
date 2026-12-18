using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Forms;
using Windows.Media.Ocr;
using WpfKey = System.Windows.Input.Key;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfKeyboard = System.Windows.Input.Keyboard;
using WpfModifierKeys = System.Windows.Input.ModifierKeys;
using FormsFolderBrowserDialog = System.Windows.Forms.FolderBrowserDialog;
using WpfComboBoxItem = System.Windows.Controls.ComboBoxItem;

namespace ScreenBoxDrawer
{
    public partial class SettingsWindow : Window
    {
        private readonly AppSettings _originalSettings;
        private readonly MainWindow _overlay;
        private HotkeySettings _drawHotkey;
        private HotkeySettings _arrowHotkey;
        private HotkeySettings _clearHotkey;
        private HotkeySettings _captureHotkey;

        public SettingsWindow(AppSettings settings, MainWindow overlay)
        {
            InitializeComponent();
            _originalSettings = settings.Clone();
            _overlay = overlay;
            _drawHotkey = settings.DrawHotkey.Clone();
            _arrowHotkey = settings.ArrowHotkey.Clone();
            _clearHotkey = settings.ClearHotkey.Clone();
            _captureHotkey = settings.CaptureHotkey?.Clone() ?? new HotkeySettings
            {
                Control = true,
                Shift = true,
                Key = "S"
            };

            DrawHotkeyBox.Text = _drawHotkey.ToDisplayString();
            ArrowHotkeyBox.Text = _arrowHotkey.ToDisplayString();
            ClearHotkeyBox.Text = _clearHotkey.ToDisplayString();
            CaptureHotkeyBox.Text = _captureHotkey.ToDisplayString();
            MaximumBoxesTextBox.Text = settings.MaximumVisibleBoxes.ToString(CultureInfo.InvariantCulture);
            BoxDisplaySecondsTextBox.Text = settings.BoxDisplaySeconds.ToString(CultureInfo.InvariantCulture);
            EffectsCheckBox.IsChecked = settings.EffectsEnabled;
            DirectGestureCheckBox.IsChecked = settings.DirectGestureEnabled;
            CaptureEnabledCheckBox.IsChecked = settings.CaptureEnabled;
            CaptureHotkeyBox.IsEnabled = settings.CaptureEnabled;
            CaptureSaveFolderTextBox.Text = settings.CaptureSaveFolder;
            PopulateOcrLanguages(settings.CaptureOcrLanguageTag);
        }

        public AppSettings? SavedSettings { get; private set; }

        private void DrawHotkeyBox_PreviewKeyDown(object sender, WpfKeyEventArgs e)
        {
            e.Handled = true;
            if (TryCaptureShortcut(e, out var shortcut))
            {
                _drawHotkey = shortcut;
                DrawHotkeyBox.Text = shortcut.ToDisplayString();
                ErrorTextBlock.Text = string.Empty;
            }
            else
            {
                ErrorTextBlock.Text = "Use a shortcut with at least one modifier (Ctrl, Alt, Shift, or Win).";
            }
        }

        private void ClearHotkeyBox_PreviewKeyDown(object sender, WpfKeyEventArgs e)
        {
            e.Handled = true;
            if (TryCaptureShortcut(e, out var shortcut))
            {
                _clearHotkey = shortcut;
                ClearHotkeyBox.Text = shortcut.ToDisplayString();
                ErrorTextBlock.Text = string.Empty;
            }
            else
            {
                ErrorTextBlock.Text = "Use a shortcut with at least one modifier (Ctrl, Alt, Shift, or Win).";
            }
        }

        private void CaptureHotkeyBox_PreviewKeyDown(object sender, WpfKeyEventArgs e)
        {
            e.Handled = true;
            if (TryCaptureShortcut(e, out var shortcut))
            {
                _captureHotkey = shortcut;
                CaptureHotkeyBox.Text = shortcut.ToDisplayString();
                ErrorTextBlock.Text = string.Empty;
            }
            else
            {
                ErrorTextBlock.Text = "Use a shortcut with at least one modifier (Ctrl, Alt, Shift, or Win).";
            }
        }

        private void ArrowHotkeyBox_PreviewKeyDown(object sender, WpfKeyEventArgs e)
        {
            e.Handled = true;
            if (TryCaptureShortcut(e, out var shortcut))
            {
                _arrowHotkey = shortcut;
                ArrowHotkeyBox.Text = shortcut.ToDisplayString();
                ErrorTextBlock.Text = string.Empty;
            }
            else
            {
                ErrorTextBlock.Text = "Use a shortcut with at least one modifier (Ctrl, Alt, Shift, or Win).";
            }
        }

        private void CaptureEnabledCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            CaptureHotkeyBox.IsEnabled = CaptureEnabledCheckBox.IsChecked == true;
        }

        private void ClearBoxes_Click(object sender, RoutedEventArgs e)
        {
            _overlay.ClearBoxes();
        }

        private void BrowseCaptureSaveFolder_Click(
            object sender,
            RoutedEventArgs e)
        {
            using var dialog = new FormsFolderBrowserDialog
            {
                Description = "Select the default folder for captured screenshots",
                UseDescriptionForTitle = true,
                SelectedPath = Directory.Exists(CaptureSaveFolderTextBox.Text)
                    ? CaptureSaveFolderTextBox.Text
                    : Environment.GetFolderPath(
                        Environment.SpecialFolder.MyPictures),
                ShowNewFolderButton = true
            };

            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                CaptureSaveFolderTextBox.Text = dialog.SelectedPath;
        }

        private void PopulateOcrLanguages(string preferredLanguageTag)
        {
            OcrLanguageComboBox.Items.Clear();

            var automaticItem = new WpfComboBoxItem
            {
                Content = "Automatic (user profile)",
                Tag = string.Empty
            };
            OcrLanguageComboBox.Items.Add(automaticItem);

            WpfComboBoxItem? selectedItem = automaticItem;
            foreach (var language in OcrEngine.AvailableRecognizerLanguages
                         .OrderBy(language => language.DisplayName))
            {
                var item = new WpfComboBoxItem
                {
                    Content = $"{language.DisplayName} ({language.LanguageTag})",
                    Tag = language.LanguageTag
                };
                OcrLanguageComboBox.Items.Add(item);
                if (!string.IsNullOrWhiteSpace(preferredLanguageTag) &&
                    string.Equals(
                        language.LanguageTag,
                        preferredLanguageTag,
                        StringComparison.OrdinalIgnoreCase))
                {
                    selectedItem = item;
                }
            }

            OcrLanguageComboBox.SelectedItem = selectedItem;
        }

        private string GetSelectedOcrLanguageTag()
        {
            return OcrLanguageComboBox.SelectedItem is WpfComboBoxItem item
                ? item.Tag as string ?? string.Empty
                : string.Empty;
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (!int.TryParse(
                    MaximumBoxesTextBox.Text,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out int maximumBoxes) ||
                maximumBoxes < 1 ||
                maximumBoxes > 100)
            {
                ErrorTextBlock.Text = "Maximum visible boxes must be a whole number between 1 and 100.";
                return;
            }

            if (!double.TryParse(
                    BoxDisplaySecondsTextBox.Text,
                    NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture,
                    out double boxDisplaySeconds) ||
                !double.IsFinite(boxDisplaySeconds) ||
                boxDisplaySeconds < 0 ||
                boxDisplaySeconds > TimeSpan.MaxValue.TotalSeconds - 1)
            {
                ErrorTextBlock.Text = "Visible duration must be zero (unlimited) or a nonnegative number of seconds.";
                return;
            }

            var captureSaveFolder = CaptureSaveFolderTextBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(captureSaveFolder) ||
                !Path.IsPathFullyQualified(captureSaveFolder))
            {
                ErrorTextBlock.Text =
                    "Capture save folder must be a valid absolute folder path.";
                return;
            }

            var candidate = new AppSettings
            {
                DrawHotkey = _drawHotkey.Clone(),
                ArrowHotkey = _arrowHotkey.Clone(),
                ClearHotkey = _clearHotkey.Clone(),
                CaptureHotkey = _captureHotkey.Clone(),
                MaximumVisibleBoxes = maximumBoxes,
                BoxDisplaySeconds = boxDisplaySeconds,
                EffectsEnabled = EffectsCheckBox.IsChecked == true,
                DirectGestureEnabled = DirectGestureCheckBox.IsChecked == true,
                CaptureEnabled = CaptureEnabledCheckBox.IsChecked == true,
                CaptureOcrLanguageTag = GetSelectedOcrLanguageTag(),
                CaptureSaveFolder = captureSaveFolder
            };
            var validationError = candidate.Validate();
            if (validationError != null)
            {
                ErrorTextBlock.Text = validationError;
                return;
            }

            if (!_overlay.TryApplySettings(candidate, out var applyError))
            {
                ErrorTextBlock.Text = applyError;
                return;
            }

            try
            {
                SettingsStore.Save(candidate);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                var rollbackSucceeded = _overlay.TryApplySettings(_originalSettings, out var rollbackError);
                ErrorTextBlock.Text = rollbackSucceeded
                    ? $"Could not save settings: {ex.Message}"
                    : $"Could not save settings: {ex.Message} Previous settings could not be restored: {rollbackError}";
                return;
            }

            SavedSettings = candidate;
            DialogResult = true;
        }

        private static bool TryCaptureShortcut(WpfKeyEventArgs e, out HotkeySettings shortcut)
        {
            var key = e.Key == WpfKey.System ? e.SystemKey : e.Key;
            var modifiers = WpfKeyboard.Modifiers;
            if (key == WpfKey.None ||
                key == WpfKey.System ||
                key == WpfKey.LeftCtrl ||
                key == WpfKey.RightCtrl ||
                key == WpfKey.LeftAlt ||
                key == WpfKey.RightAlt ||
                key == WpfKey.LeftShift ||
                key == WpfKey.RightShift ||
                key == WpfKey.LWin ||
                key == WpfKey.RWin ||
                modifiers == WpfModifierKeys.None)
            {
                shortcut = new HotkeySettings();
                return false;
            }

            shortcut = new HotkeySettings
            {
                Control = modifiers.HasFlag(WpfModifierKeys.Control),
                Alt = modifiers.HasFlag(WpfModifierKeys.Alt),
                Shift = modifiers.HasFlag(WpfModifierKeys.Shift),
                Windows = modifiers.HasFlag(WpfModifierKeys.Windows),
                Key = key.ToString()
            };
            return shortcut.IsValid;
        }
    }
}
