using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Windows.Threading;

namespace AI.Assistant.Controls
{
    /// <summary>
    /// Wraps the Windows desktop speech recognizer (<c>System.Speech.Recognition</c>)
    /// for free-form dictation of user prompts. Events are raised on the UI dispatcher
    /// so the view model can consume them without thread marshalling.
    /// <para>The recognizer API is reached through reflection so the plugin does not
    /// hard-depend on <c>System.Speech</c> at load time: if the assembly is not installed
    /// (e.g. server/embedded Windows editions), <see cref="IsSupported"/> is simply false
    /// and Altium still loads the panel normally.</para>
    /// </summary>
    public sealed class VoiceInput : IDisposable
    {
        private const string SpeechAssembly =
            "System.Speech, Version=4.0.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35";

        private static readonly Type SpeechEngineType = Resolve(
            "System.Speech.Recognition.SpeechRecognitionEngine, " + SpeechAssembly);

        private readonly Dispatcher _dispatcher;
        private readonly object _gate = new object();
        private readonly List<SubscribedHandler> _attachedHandlers = new List<SubscribedHandler>();
        private object _engine;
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
                    return SpeechEngineType != null && InstalledRecognizerInfos().Count > 0;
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
                    var result = new List<string>();
                    foreach (object info in InstalledRecognizerInfos())
                    {
                        CultureInfo culture = GetProperty(info, "Culture") as CultureInfo;
                        result.Add(culture != null ? culture.DisplayName : "");
                    }
                    return result.ToArray();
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
                    object engine = CreateEngine();
                    if (engine == null)
                    {
                        RaiseError("No speech recognizer installed (enable Windows Speech Recognition).");
                        return false;
                    }

                    Type engineType = SpeechEngineType;

                    Attach(engine, engineType.GetEvent("SpeechRecognized"), "OnSpeechRecognized");
                    Attach(engine, engineType.GetEvent("SpeechRecognitionRejected"), "OnSpeechRejected");
                    Attach(engine, engineType.GetEvent("RecognizeCompleted"), "OnRecognizeCompleted");

                    Invoke(engine, "SetInputToDefaultAudioDevice");
                    StartRecognizeAsync(engine, engineType);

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
                    try { Invoke(_engine, "RecognizeAsyncStop"); }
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

        private object CreateEngine()
        {
            try
            {
                List<object> infos = InstalledRecognizerInfos();
                if (infos.Count == 0 || SpeechEngineType == null) return null;

                // Prefer the recognizer matching the current UI culture, fall back to the first.
                object preferred = null;
                foreach (object info in infos)
                {
                    if (CultureInfo.CurrentUICulture.Equals(GetProperty(info, "Culture") as CultureInfo))
                    {
                        preferred = info;
                        break;
                    }
                }

                return preferred != null
                    ? Activator.CreateInstance(SpeechEngineType, preferred)
                    : Activator.CreateInstance(SpeechEngineType);
            }
            catch
            {
                return null;
            }
        }

        private void StartRecognizeAsync(object engine, Type engineType)
        {
            try
            {
                Assembly speechAsm = engineType.Assembly;
                Type modeType = speechAsm.GetType("System.Speech.Recognition.RecognizeMode");
                object multiple = modeType != null ? Enum.Parse(modeType, "Multiple") : null;

                MethodInfo recognize = multiple != null
                    ? engineType.GetMethod("RecognizeAsync", new[] { modeType })
                    : null;
                recognize?.Invoke(engine, new[] { multiple });
            }
            catch (Exception ex)
            {
                Catch.Log(ex);
            }
        }

        private void CleanupEngine()
        {
            if (_engine == null) return;
            try
            {
                foreach (var pair in _attachedHandlers)
                {
                    try { pair.Event.RemoveEventHandler(pair.TargetEngine, pair.Handler); }
                    catch (Exception ex) { Catch.Log(ex); }
                }
                _attachedHandlers.Clear();
                Invoke(_engine, "Dispose");
            }
            catch (Exception ex) { Catch.Log(ex); }
            _engine = null;
        }

        private void Attach(object engine, EventInfo evt, string handlerName)
        {
            if (evt == null || evt.EventHandlerType == null) return;

            MethodInfo method = typeof(VoiceInput).GetMethod(
                handlerName, BindingFlags.Instance | BindingFlags.NonPublic);
            if (method == null) return;

            try
            {
                // The recognizer's event delegate has strongly-typed args (e.g. DerivedArgs),
                // while the handler takes 'object'. Compile an exact-signature adapter so the
                // delegate matches the event type regardless of the args type.
                ParameterInfo[] parameters = evt.EventHandlerType.GetMethod("Invoke").GetParameters();
                var senderParam = System.Linq.Expressions.Expression.Parameter(parameters[0].ParameterType, "sender");
                var argsParam = System.Linq.Expressions.Expression.Parameter(parameters[1].ParameterType, "e");
                var body = System.Linq.Expressions.Expression.Call(
                    System.Linq.Expressions.Expression.Constant(this),
                    method,
                    senderParam,
                    System.Linq.Expressions.Expression.Convert(argsParam, typeof(object)));
                var lambda = System.Linq.Expressions.Expression.Lambda(evt.EventHandlerType, body, senderParam, argsParam);

                Delegate handler = lambda.Compile();
                evt.AddEventHandler(engine, handler);
                _attachedHandlers.Add(new SubscribedHandler(engine, handler, evt));
            }
            catch (Exception ex)
            {
                Catch.Log(ex);
            }
        }

        private void OnSpeechRecognized(object sender, object e)
        {
            string text = null;
            try
            {
                object result = GetProperty(e, "Result");
                text = GetProperty(result, "Text") as string;
            }
            catch (Exception ex) { Catch.Log(ex); }

            if (string.IsNullOrWhiteSpace(text)) return;

            string trimmed = text.Trim();
            if (trimmed.Length == 0) return;

            var current = _dispatcher;
            if (current == null || current.CheckAccess())
                SpeechRecognized?.Invoke(trimmed);
            else
                current.BeginInvoke(new Action(() => SpeechRecognized?.Invoke(trimmed)));
        }

        private void OnSpeechRejected(object sender, object e)
        {
            // Ignore rejected/inarticulate input; keep listening.
        }

        private void OnRecognizeCompleted(object sender, object e)
        {
            bool wasListening;
            lock (_gate)
            {
                wasListening = IsListening;
                IsListening = false;
                CleanupEngine();
            }

            if (!wasListening) return;

            string errorMessage = null;
            try
            {
                Exception error = GetProperty(e, "Error") as Exception;
                errorMessage = error != null ? error.Message : null;
            }
            catch (Exception ex) { Catch.Log(ex); }

            if (errorMessage != null)
            {
                _dispatcher.BeginInvoke(new Action(() =>
                {
                    Error?.Invoke("Voice input error: " + errorMessage);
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

        private static Type Resolve(string typeName)
        {
            try
            {
                Type t = Type.GetType(typeName, false);
                return t;
            }
            catch
            {
                return null;
            }
        }

        private static List<object> InstalledRecognizerInfos()
        {
            var result = new List<object>();
            if (SpeechEngineType == null) return result;

            MethodInfo method = SpeechEngineType.GetMethod("InstalledRecognizers");
            if (method == null) return result;

            object collection = method.Invoke(null, null);
            if (collection is System.Collections.IEnumerable enumerable)
            {
                foreach (object item in enumerable)
                    result.Add(item);
            }
            return result;
        }

        private static object GetProperty(object instance, string name)
        {
            return instance?.GetType().GetProperty(name)?.GetValue(instance, null);
        }

        private static void Invoke(object instance, string methodName)
        {
            instance?.GetType().GetMethod(methodName)?.Invoke(instance, null);
        }

        private sealed class SubscribedHandler
        {
            public readonly EventInfo Event;
            public readonly object TargetEngine;
            public readonly Delegate Handler;

            public SubscribedHandler(object targetEngine, Delegate handler, EventInfo evt)
            {
                TargetEngine = targetEngine;
                Handler = handler;
                Event = evt;
            }
        }
    }
}