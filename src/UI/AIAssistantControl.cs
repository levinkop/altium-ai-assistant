using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using AI.Assistant.Controls.ViewModels;

namespace AI.Assistant.Controls
{
    /// <summary>
    /// WPF chat control for the AI Assistant panel. Pure MVVM view: the static layout
    /// and all dynamic parts (tabs, bubbles, reasoning, menus) live in
    /// <c>AIAssistantControl.xaml</c> and are driven by <see cref="AIAssistantViewModel"/>
    /// through bindings and commands. This code-behind only wires the view to its
    /// view model and exposes the <see cref="Log"/> entry point used by the host.
    /// </summary>
    public partial class AIAssistantControl : UserControl, IDisposable
    {
        private const string XamlResource = "AI.Assistant.UI.AIAssistantControl.xaml";

        private readonly AIAssistantViewModel _viewModel;

        public AIAssistantControl(
            Func<string, Func<string, Task>, CancellationToken, Task> commandExecutor,
            IAgentProviderSource agentSource = null,
            IAgentSessionSource sessionSource = null,
            Action openApiKeys = null,
            Action openSettings = null,
            Func<string, List<ChatAttachment>, Func<string, Task>, CancellationToken, Task> attachmentExecutor = null)
        {
            LoadXaml();
            _viewModel = new AIAssistantViewModel(commandExecutor, agentSource, sessionSource, openApiKeys, openSettings, attachmentExecutor);
            DataContext = _viewModel;
        }

        public void Log(string message)
        {
            _viewModel?.Log(message);
        }

        public void Dispose()
        {
            DisposeViewModel();
        }

        public void DisposeViewModel()
        {
            _viewModel?.Dispose();
        }

        private void LoadXaml()
        {
            using (var stream = GetType().Assembly.GetManifestResourceStream(XamlResource))
            {
                if (stream == null)
                    throw new InvalidOperationException("Missing embedded resource: " + XamlResource);
                using (var reader = new StreamReader(stream))
                {
                    var root = (Grid)XamlReader.Parse(reader.ReadToEnd());
                    Content = root;
                    Resources = root.Resources;
                }
            }
        }
    }
}
