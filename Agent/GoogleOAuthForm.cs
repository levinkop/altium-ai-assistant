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
    /// authorizes in the browser, and the loopback redirect is captured and exchanged
    /// for access + refresh tokens. On success <see cref="Tokens"/> holds the credentials and
    /// the dialog closes with <see cref="DialogResult"/> = true.
    /// </summary>
    public partial class GoogleOAuthForm : Window
    {
        private const int PreferredPort = 9176;

        private Button _signInButton;
        private Button _cancelButton;
        private TextBlock _statusText;
        private TextBox _clientId;
        private PasswordBox _clientSecret;
        private TextBox _projectId;
        private TextBox _browserUrl;
        private CancellationTokenSource _signInCancellation;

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
            Closed += (s, e) => _signInCancellation?.Cancel();
        }

        private void BuildUi()
        {
            Title = "AI Assistant - Sign in with Google";
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Width = 600;
            SizeToContent = SizeToContent.Height;
            Background = new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x16));
            FontFamily = new FontFamily("Segoe UI");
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
                Text = "Continue in your browser to connect your Google account.",
                Foreground = dim,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0)
            });

            root.Children.Add(new TextBlock { Text = "Google Cloud OAuth desktop client ID", Margin = new Thickness(0, 12, 0, 3) });
            _clientId = new TextBox { Text = Environment.GetEnvironmentVariable("ALTIUM_AI_GOOGLE_CLIENT_ID") ?? "", Padding = new Thickness(4) };
            root.Children.Add(_clientId);
            root.Children.Add(new TextBlock { Text = "Client secret", Margin = new Thickness(0, 8, 0, 3) });
            _clientSecret = new PasswordBox { Password = Environment.GetEnvironmentVariable("ALTIUM_AI_GOOGLE_CLIENT_SECRET") ?? "", Padding = new Thickness(4) };
            root.Children.Add(_clientSecret);
            root.Children.Add(new TextBlock { Text = "Google Cloud project ID", Margin = new Thickness(0, 8, 0, 3) });
            _projectId = new TextBox { Text = Environment.GetEnvironmentVariable("ALTIUM_AI_GOOGLE_PROJECT") ?? "", Padding = new Thickness(4) };
            root.Children.Add(_projectId);

            _statusText = new TextBlock
            {
                Foreground = dim,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 10, 0, 0)
            };
            root.Children.Add(_statusText);
            _browserUrl = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
            root.Children.Add(_browserUrl);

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
            string clientId = _clientId.Text.Trim();
            string clientSecret = _clientSecret.Password.Trim();
            string projectId = _projectId.Text.Trim();
            if (string.IsNullOrEmpty(clientId) || string.IsNullOrEmpty(clientSecret))
            {
                _statusText.Text = "Enter your Google Cloud desktop OAuth client ID and secret. See the README for setup.";
                return;
            }
            if (string.IsNullOrWhiteSpace(projectId))
            {
                _statusText.Text = "Google Cloud project is not configured. See the README or use an API key.";
                return;
            }

            _signInButton.IsEnabled = false;
            _browserUrl.Visibility = Visibility.Collapsed;
            _statusText.Text = "Opening your browser... authorize, then come back here.";

            using (var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5)))
            {
                _signInCancellation = cts;
                string state = GoogleOAuth.CreateRandomValue();
                string verifier = GoogleOAuth.CreateRandomValue();
                string challenge = GoogleOAuth.CreateChallenge(verifier);
                int port = GoogleOAuth.FindFreePort(PreferredPort);
                string redirectUri = GoogleOAuth.RedirectPath + ":" + port + "/";
                string prefix = redirectUri;

                try
                {
                    // Listener must be running before the browser opens so the redirect is not missed.
                    var listenerTask = GoogleOAuth.ListenForCodeAsync(prefix, state, cts.Token);

                    try
                    {
                        Process.Start(new ProcessStartInfo(GoogleOAuth.BuildAuthUrl(clientId, redirectUri, state, challenge)) { UseShellExecute = true });
                    }
                    catch (Exception ex)
                    {
                        _statusText.Text = "Could not open the browser automatically. Copy the address below into your browser. " + ex.Message;
                        _browserUrl.Text = GoogleOAuth.BuildAuthUrl(clientId, redirectUri, state, challenge);
                        _browserUrl.Visibility = Visibility.Visible;
                    }

                    string code = await listenerTask.ConfigureAwait(true);
                    _statusText.Text = "Exchanging the code for tokens...";
                    Tokens = await GoogleOAuth.ExchangeCodeAsync(code, clientId, clientSecret, redirectUri, verifier, cts.Token)
                        .ConfigureAwait(true);
                    Tokens.ProjectId = projectId;

                    if (string.IsNullOrEmpty(Tokens.RefreshToken))
                        throw new InvalidOperationException("Google did not return a refresh token. Revoke the app's access in your Google account and try again.");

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
                    _signInCancellation = null;
                    _signInButton.IsEnabled = true;
                }
            }
        }
    }
}
