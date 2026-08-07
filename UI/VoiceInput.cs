using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Speech.Recognition;
using System.Windows.Threading;

namespace AI.Assistant.Controls
{
    /// <summary>
    /// Wraps the Windows desktop speech recognizer (<see cref="SpeechRecognitionEngine"/>)
    /// for free-form dictation of user prompts. Events are raised on the UI dispatcher
    /// so the view model can consume them without thread marshalling.
    /// </summary>
    public sealed class VoiceInput : IDisposable
    {
        private readonly Dispatcher _dispatcher;
        private readonly object _gate = new object();
        private SpeechRecognitionEngine _engine;
        private bool _disposed;

        public VoiceInput()
        {
            _dispatcher = Dispatcher.CurrentDispatcher;
        }

        /// <summary>Raised when a phrase has been recognized and transcribed.</summary>
        public event Action<string> SpeechRecognized;

        /// <summary>Raised when recognition stops, either by the user or because of an error.</summary>
        public event Action Stopped;

        /// <summary>Raised when recognition cannot be started or fails.</summary>
        public event Action<string> Error;

        public bool IsListening { get; private set; }

        public static bool IsSupported
        {
            get
            {
                try
                {
                    return SpeechRecognitionEngine.InstalledRecognizers().Count > 0;
                }
                catch
                {
                    return false;
                }
            }
        }

        public static string[] InstalledLanguages
        {
            get
            {
                try
                {
                    ReadOnlyCollection<RecognizerInfo> infos = SpeechRecognitionEngine.InstalledRecognizers();
                    var result = new string[infos.Count];
                    for (int i = 0; i < infos.Count; i++)
                        result[i] = infos[i].Culture.DisplayName;
                    return result;
                }
                catch
                {
                    return new string[0];
                }
            }
        }

        public bool Start()
        {
            lock (_gate)
            {
                if (_disposed || IsListening) return false;

                try
                {
                    SpeechRecognitionEngine engine = CreateEngine();
                    if (engine == null)
                    {
                        RaiseError("No speech recognizer installed (enable Windows Speech Recognition).");
                        return false;
                    }

                    engine.SpeechRecognized += OnSpeechRecognized;
                    engine.SpeechRecognitionRejected += OnSpeechRejected;
                    engine.RecognizeCompleted += OnRecognizeCompleted;

                    engine.SetInputToDefaultAudioDevice();
                    engine.RecognizeAsync(RecognizeMode.Multiple);

                    _engine = engine;
                    IsListening = true;
                    return true;
                }
                catch (Exception ex)
                {
                    RaiseError("Voice input failed: " + ex.Message);
                    CleanupEngine();
                    return false;
                }
            }
        }

        public void Stop()
        {
            lock (_gate)
            {
                if (_engine != null)
                {
                    try { _engine.RecognizeAsyncStop(); }
                    catch (Exception ex) { Catch.Log(ex); }
                }
                else if (IsListening)
                {
                    IsListening = false;
                    _dispatcher.BeginInvoke(new Action(() => Stopped?.Invoke()));
                }
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                _disposed = true;
                IsListening = false;
                CleanupEngine();
            }
        }

        private SpeechRecognitionEngine CreateEngine()
        {
            ReadOnlyCollection<RecognizerInfo> infos;
            try
            {
                infos = SpeechRecognitionEngine.InstalledRecognizers();
            }
            catch
            {
                return null;
            }

            if (infos == null || infos.Count == 0) return null;

            // Prefer the recognizer matching the current UI culture, fall back to the first.
            RecognizerInfo preferred = null;
            foreach (RecognizerInfo info in infos)
            {
                if (CultureInfo.CurrentUICulture.Equals(info.Culture))
                {
                    preferred = info;
                    break;
                }
            }

            try
            {
                var engine = preferred != null
                    ? new SpeechRecognitionEngine(preferred)
                    : new SpeechRecognitionEngine();
                engine.LoadGrammar(new DictationGrammar());
                return engine;
            }
            catch
            {
                return null;
            }
        }

        private void CleanupEngine()
        {
            if (_engine == null) return;
            try
            {
                _engine.SpeechRecognized -= OnSpeechRecognized;
                _engine.SpeechRecognitionRejected -= OnSpeechRejected;
                _engine.RecognizeCompleted -= OnRecognizeCompleted;
                _engine.Dispose();
            }
            catch (Exception ex) { Catch.Log(ex); }
            _engine = null;
        }

        private void OnSpeechRecognized(object sender, SpeechRecognizedEventArgs e)
        {
            string text = e.Result?.Text;
            if (string.IsNullOrWhiteSpace(text)) return;

            string trimmed = text.Trim();
            if (trimmed.Length == 0) return;

            var current = _dispatcher;
            if (current == null || current.CheckAccess())
                SpeechRecognized?.Invoke(trimmed);
            else
                current.BeginInvoke(new Action(() => SpeechRecognized?.Invoke(trimmed)));
        }

        private void OnSpeechRejected(object sender, SpeechRecognitionRejectedEventArgs e)
        {
            // Ignore rejected/inarticulate input; keep listening.
        }

        private void OnRecognizeCompleted(object sender, RecognizeCompletedEventArgs e)
        {
            bool wasListening;
            lock (_gate)
            {
                wasListening = IsListening;
                IsListening = false;
                CleanupEngine();
            }

            if (!wasListening) return;

            if (e.Error != null)
            {
                _dispatcher.BeginInvoke(new Action(() =>
                {
                    Error?.Invoke("Voice input error: " + e.Error.Message);
                    Stopped?.Invoke();
                }));
                return;
            }

            _dispatcher.BeginInvoke(new Action(() => Stopped?.Invoke()));
        }

        private void RaiseError(string message)
        {
            var current = _dispatcher;
            if (current == null || current.CheckAccess())
                Error?.Invoke(message);
            else
                current.BeginInvoke(new Action(() => Error?.Invoke(message)));
        }
    }
}
