using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace AI.Assistant
{
    /// <summary>
    /// WPF dialog that runs the "Sign in with Google" OAuth flow for a provider. The user
    /// pastes an OAuth Client ID + Secret (Google Cloud Console, "Desktop app" type), clicks
    /// Sign in, authorizes in the browser, and the loopback redirect is captured and exchanged
    /// for access + refresh tokens. On success <see cref="Tokens"/> holds the credentials and
    /// the dialog closes with <see cref="DialogResult"/> = true.
    /// </summary>
    public partial class GoogleOAuthForm : Window
    {
        private const int PreferredPort = 9176;

        private TextBox _clientIdBox;
        private PasswordBox _clientSecretBox;
        private Button _signInButton;
        private Button _cancelButton;
        private TextBlock _statusText;

        /// <summary>Populated when the flow completes successfully.</summary>
        public GoogleOAuthTokens Tokens { get; private set; }

        public static GoogleOAuthTokens Open()
        {
            var dialog = new GoogleOAuthForm();
            try
            {
                var owner = System.Windows.Forms.Form.ActiveForm;
                if (owner != null)
                {
                    new WindowInteropHelper(dialog).Owner = owner.Handle;
                    dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                }
            }
            catch (Exception ex) { Catch.Log(ex); }
            return dialog.ShowDialog() == true ? dialog.Tokens : null;
        }

        private GoogleOAuthForm()
        {
            BuildUi();
        }

        private void BuildUi()
        {
            Title = "AI Assistant - Sign in with Google";
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Width = 600;
            SizeToContent = SizeToContent.Height;
            Background = new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x16));
            FontFamily = new FontFamily("Consolas");
            FontSize = 12;
            Foreground = new SolidColorBrush(Color.FromRgb(0xD8, 0xD8, 0xD8));

            var white = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
            var text = new SolidColorBrush(Color.FromRgb(0xD8, 0xD8, 0xD8));
            var dim = new SolidColorBrush(Color.FromRgb(0x7A, 0x7A, 0x7A));
            var caret = new SolidColorBrush(Color.FromRgb(0xD8, 0xD8, 0xD8));
            var border = new SolidColorBrush(Color.FromRgb(0x3C, 0x3C, 0x3C));
            var bg = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2C));

            var root = new StackPanel { Margin = new Thickness(20) };

            root.Children.Add(new TextBlock
            {
                Text = "Sign in with your Google account",
                Foreground = white,
                FontSize = 14,
                FontWeight = FontWeights.Bold
            });

            root.Children.Add(new TextBlock
            {
                Text = "Create an OAuth client (type 'Desktop app') in Google Cloud Console, add the redirect URI\n" +
                       GoogleOAuth.RedirectPath + ":" + PreferredPort + " to its Authorized redirect URIs, then paste the Client ID and Secret below.",
                Foreground = dim,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0)
            });

            root.Children.Add(new TextBlock
            {
                Text = "Client ID",
                Foreground = text,
                Margin = new Thickness(0, 14, 0, 4)
            });
            _clientIdBox = new TextBox
            {
                Background = bg,
                BorderBrush = border,
                Foreground = text,
                CaretBrush = caret,
                FontSize = 12,
                Padding = new Thickness(6, 3, 6, 3),
                Height = 28
            };
            root.Children.Add(_clientIdBox);

            root.Children.Add(new TextBlock
            {
                Text = "Client Secret",
                Foreground = text,
                Margin = new Thickness(0, 10, 0, 4)
            });
            _clientSecretBox = new PasswordBox
            {
                Background = bg,
                BorderBrush = border,
                Foreground = text,
                CaretBrush = caret,
                FontSize = 12,
                Padding = new Thickness(6, 3, 6, 3),
                Height = 28
            };
            root.Children.Add(_clientSecretBox);

            _statusText = new TextBlock
            {
                Foreground = dim,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 10, 0, 0)
            };
            root.Children.Add(_statusText);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
            _signInButton = MakeButton("Sign in with Google");
            _signInButton.Click += async (s, e) => await SignInAsync();
            _cancelButton = MakeButton("Cancel");
            _cancelButton.Margin = new Thickness(8, 0, 0, 0);
            _cancelButton.Click += (s, e) => { DialogResult = false; Close(); };
            buttons.Children.Add(_signInButton);
            buttons.Children.Add(_cancelButton);
            root.Children.Add(buttons);

            Content = root;
        }

        private Button MakeButton(string content)
        {
            return new Button
            {
                Content = content,
                Foreground = new SolidColorBrush(Color.FromRgb(0xD8, 0xD8, 0xD8)),
                Background = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2C)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x3C, 0x3C, 0x3C)),
                FontSize = 12,
                Height = 30,
                Padding = new Thickness(12, 0, 12, 0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
        }

        private async Task SignInAsync()
        {
            string clientId = _clientIdBox.Text.Trim();
            string clientSecret = _clientSecretBox.Password.Trim();
            if (string.IsNullOrEmpty(clientId) || string.IsNullOrEmpty(clientSecret))
            {
                _statusText.Text = "Enter both the Client ID and the Client Secret.";
                return;
            }

            _signInButton.IsEnabled = false;
            _statusText.Text = "Opening your browser... authorize, then come back here.";

            using (var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5)))
            {
                string state = Guid.NewGuid().ToString("N");
                int port = GoogleOAuth.FindFreePort(PreferredPort);
                string redirectUri = GoogleOAuth.RedirectPath + ":" + port + "/";
                string prefix = redirectUri;

                try
                {
                    // Listener must be running before the browser opens so the redirect is not missed.
                    var listenerTask = GoogleOAuth.ListenForCodeAsync(prefix, state, cts.Token);

                    try
                    {
                        Process.Start(GoogleOAuth.BuildAuthUrl(clientId, redirectUri, state));
                    }
                    catch (Exception ex)
                    {
                        _statusText.Text = "Could not open the browser automatically. Copy this URL into your browser:\n\n" +
                            GoogleOAuth.BuildAuthUrl(clientId, redirectUri, state) + "\n\n(" + ex.Message + ")";
                    }

                    string code = await listenerTask.ConfigureAwait(true);
                    _statusText.Text = "Exchanging the code for tokens...";
                    Tokens = await GoogleOAuth.ExchangeCodeAsync(code, clientId, clientSecret, redirectUri, cts.Token)
                        .ConfigureAwait(true);

                    _statusText.Text = "Connected. Your tokens are saved.";
                    DialogResult = true;
                    Close();
                }
                catch (OperationCanceledException)
                {
                    _statusText.Text = "Sign-in timed out or was cancelled. Try again.";
                }
                catch (Exception ex)
                {
                    Catch.Log("GoogleOAuth.SignIn", ex);
                    _statusText.Text = "Sign-in failed: " + ex.Message;
                }
                finally
                {
                    _signInButton.IsEnabled = true;
                }
            }
        }
    }
}