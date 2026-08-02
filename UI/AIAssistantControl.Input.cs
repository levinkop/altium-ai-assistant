using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AI.Assistant.Controls
{
    public partial class AIAssistantControl
    {
        private void OnInputKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                string text = ActiveInput.Text.Trim();
                if (string.IsNullOrEmpty(text)) return;
                if (_isRunning) return;

                e.Handled = true;

                if (_sessions.Count == 0)
                {
                    NewSession();
                    _inputBox.Text = text;
                    _inputBox.SelectionStart = _inputBox.Text.Length;
                }

                string cmd = _inputBox.Text.Trim();
                if (string.IsNullOrEmpty(cmd)) return;

                var state = _activeState;
                state.History.Add(cmd);
                state.HistoryIndex = state.History.Count;

                _inputBox.Clear();

                ExecuteCommand(cmd, state);
            }
            else if (e.Key == Key.Up)
            {
                if (_activeState == null) return;
                if (_activeState.HistoryIndex > 0)
                {
                    _activeState.HistoryIndex--;
                    _inputBox.Text = _activeState.History[_activeState.HistoryIndex];
                    _inputBox.SelectionStart = _inputBox.Text.Length;
                }
                e.Handled = true;
            }
            else if (e.Key == Key.Down)
            {
                if (_activeState == null) return;
                if (_activeState.HistoryIndex < _activeState.History.Count - 1)
                {
                    _activeState.HistoryIndex++;
                    _inputBox.Text = _activeState.History[_activeState.HistoryIndex];
                }
                else
                {
                    _activeState.HistoryIndex = _activeState.History.Count;
                    _inputBox.Clear();
                }
                _inputBox.SelectionStart = _inputBox.Text.Length;
                e.Handled = true;
            }
        }

        private async void ExecuteCommand(string cmd, SessionState state)
        {
            if (cmd.Equals("clear", StringComparison.OrdinalIgnoreCase))
            {
                state.OutputPanel.Children.Clear();
                state.AssistantBubble = null;
                state.PendingAnswer = "";
                state.PendingBubble = null;
                state.ReasoningPanel = null;
                state.ReasoningHeader = null;
                state.ReasoningRunning = false;
                state.ReasoningCount = 0;
                state.LastStepGlyph = null;
                state.PlanHeader = null;
                state.PlanBox = null;
                _inputBox.Focus();
                return;
            }

            SetSessionName(state, cmd);
            state.AssistantBubble = null;
            state.PendingAnswer = "";
            state.PendingBubble = null;
            state.ReasoningPanel = null;
            state.ReasoningHeader = null;
            AddUserMessage(state, cmd);
            EnsureReasoning(state);

            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            CancellationToken ct = _cts.Token;

            _isRunning = true;
            if (_stopButton != null)
                _stopButton.Visibility = Visibility.Visible;
            try
            {
                if (_commandExecutor != null)
                    await _commandExecutor(cmd, (line) => EmitTo(state, line), ct);
            }
            catch (OperationCanceledException)
            {
                HandleError(state, "Stopped.");
            }
            catch (Exception ex)
            {
                HandleError(state, "Error: " + ex.Message);
            }
            finally
            {
                _isRunning = false;
                if (_stopButton != null)
                    _stopButton.Visibility = Visibility.Collapsed;
                _cts?.Dispose();
                _cts = null;
            }

            FinishReasoning(state);
            ScrollToBottom(state);
            _inputBox.Focus();
        }

        private void StopRunning()
        {
            try { _cts?.Cancel(); } catch { }
        }

        private Task EmitTo(SessionState state, string line)
        {
            if (Dispatcher.CheckAccess())
            {
                HandleOutput(state, line);
                return Task.CompletedTask;
            }

            var tcs = new TaskCompletionSource<object>();
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    HandleOutput(state, line);
                    tcs.SetResult(null);
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
            }));
            return tcs.Task;
        }

        private void HandleOutput(SessionState state, string line)
        {
            string kind, text;
            AgentOutput.Parse(line, out kind, out text);
            switch (kind)
            {
                case AgentOutput.Step:
                    BeginStep(state, text);
                    break;
                case AgentOutput.Result:
                    FinishStep(state, text);
                    break;
                case AgentOutput.Plan:
                    ShowPlan(state, text);
                    break;
                case AgentOutput.Answer:
                    FinishReasoning(state);
                    AppendAnswer(state, text);
                    break;
                case AgentOutput.Error:
                    HandleError(state, text);
                    break;
                default:
                    EnsureReasoning(state);
                    state.ReasoningPanel.Children.Add(MakeSelectableTextBox(text, Brushes.Transparent, DimBrush));
                    break;
            }
        }
    }
}
