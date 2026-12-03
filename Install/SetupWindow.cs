using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AI.Assistant.Setup
{
    internal static class SetupWindow
    {
        internal static Window Create()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SetupWindow.xaml"))
            {
                var window = (Window)XamlReader.Load(stream);
                string version = Assembly.GetExecutingAssembly().GetName().Version.ToString(2);
                window.Title = "AI Assistant Setup - " + version;
                ((TextBlock)window.FindName("VersionLabel")).Text = "v" + version;
                using (var payload = new System.IO.Compression.ZipArchive(
                    Assembly.GetExecutingAssembly().GetManifestResourceStream("Payload")))
                using (var input = payload.GetEntry("icon.png").Open())
                using (var imageData = new MemoryStream())
                {
                    input.CopyTo(imageData);
                    imageData.Position = 0;
                    var icon = new BitmapImage();
                    icon.BeginInit();
                    icon.CacheOption = BitmapCacheOption.OnLoad;
                    icon.StreamSource = imageData;
                    icon.EndInit();
                    icon.Freeze();
                    ((Image)window.FindName("PluginIcon")).Source = icon;
                    window.Icon = icon;
                }
                ApplyTitleBar(window);
                return window;
            }
        }

        internal static bool ShowMessage(string text, Window owner = null, bool question = false, bool error = false)
        {
            var window = new Window
            {
                Title = "AI Assistant", Width = 480, SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize, Background = Brush("#181818"), Foreground = Brush("#D8D8D8"),
                FontFamily = new FontFamily("Segoe UI"), FontSize = 13,
                WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
                Owner = owner
            };
            var panel = new StackPanel { Margin = new Thickness(24) };
            panel.Children.Add(new TextBlock
            {
                Text = error ? "Unable to continue" : question ? "Remove AI Assistant?" : "AI Assistant",
                Foreground = Brush(error ? "#E56E6E" : "#FFFFFF"), FontSize = 15,
                FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10)
            });
            panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 21 });
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 24, 0, 0) };
            // Share the installer button templates, hover states and focus cues.
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SetupWindow.xaml"))
                window.Resources = ((Window)XamlReader.Load(stream)).Resources;
            if (question)
            {
                var cancel = new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(0, 0, 10, 0) };
                cancel.Click += delegate { window.DialogResult = false; };
                actions.Children.Add(cancel);
            }
            var confirm = new Button { Content = question ? "Remove" : "OK", IsDefault = true };
            confirm.Click += delegate { window.DialogResult = true; };
            actions.Children.Add(confirm);
            panel.Children.Add(actions);
            window.Content = panel;
            ApplyTitleBar(window);
            return window.ShowDialog() == true;
        }

        internal static SolidColorBrush Brush(string color)
        {
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        }

        internal static void Verify()
        {
            var window = Create();
            var targets = (StackPanel)window.FindName("Targets");
            var checkbox = new CheckBox { Content = "Altium Designer - layout verification", IsChecked = true };
            targets.Children.Add(checkbox);
            var content = (FrameworkElement)window.Content;
            foreach (var size in new[] { new Size(560, 390), new Size(480, 330) })
            {
                content.Measure(size);
                content.Arrange(new Rect(size));
                content.UpdateLayout();
                var button = (Button)window.FindName("InstallButton");
                if (button.ActualWidth < 88 || button.ActualHeight < 26 || checkbox.ActualHeight < 20 ||
                    button.TranslatePoint(new Point(), content).Y + button.ActualHeight > size.Height)
                    throw new InvalidDataException("Installer layout verification failed: size=" + size +
                        ", button=" + button.ActualWidth + "x" + button.ActualHeight +
                        ", checkbox=" + checkbox.ActualHeight + ", bottom=" +
                        (button.TranslatePoint(new Point(), content).Y + button.ActualHeight));
            }
            window.Close();
        }

        private static void ApplyTitleBar(Window window)
        {
            window.SourceInitialized += delegate
            {
                try
                {
                    int enabled = 1;
                    var handle = new WindowInteropHelper(window).Handle;
                    if (DwmSetWindowAttribute(handle, 20, ref enabled, sizeof(int)) != 0)
                        DwmSetWindowAttribute(handle, 19, ref enabled, sizeof(int));
                }
                catch (DllNotFoundException) { }
                catch (EntryPointNotFoundException) { }
            };
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    }
}
