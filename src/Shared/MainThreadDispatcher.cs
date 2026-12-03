using System;
using System.Threading;
using System.Windows.Forms;

namespace AI.Assistant
{
    /// <summary>
    /// Marshalls work to Altium Designer's main (UI) thread. All Altium.SDK calls must
    /// run on that thread. Uses the panel form's message loop when available; falls back
    /// to synchronous execution when the caller is already on the main thread or no
    /// form exists yet (early startup, headless tests).
    /// </summary>
    public static class MainThreadDispatcher
    {
        private static int _mainThreadId = -1;

        /// <summary>Records the current thread as the Altium main thread (called from panel init).</summary>
        public static void CaptureMainThread()
        {
            _mainThreadId = Thread.CurrentThread.ManagedThreadId;
        }

        /// <summary>True when the current thread is (very likely) Altium's main thread.</summary>
        public static bool IsMainThread
        {
            get { return _mainThreadId >= 0 && Thread.CurrentThread.ManagedThreadId == _mainThreadId; }
        }

        /// <summary>
        /// Runs <paramref name="work"/> on the main thread and returns its result.
        /// Never throws: failures are returned as exceptions in <see cref="DispatchResult"/>.
        /// </summary>
        public static DispatchResult Invoke(Func<object> work, int timeoutMs = 120000)
        {
            if (work == null) return DispatchResult.Fail("no work item");
            if (IsMainThread) return RunInline(work);

            Control form = Commands.Panel?.PanelForm;
            if (form == null || form.IsDisposed || !form.IsHandleCreated)
                return DispatchResult.Fail("Altium main-thread dispatcher is unavailable; operation was not executed.");

            try
            {
                if (form.InvokeRequired)
                {
                    object result = null;
                    Exception error = null;
                    var done = new ManualResetEventSlim(false);
                    bool disposed = false;
                    try
                    {
                        IAsyncResult ar = form.BeginInvoke((Action)(() =>
                        {
                            try { result = work(); }
                            catch (Exception ex) { error = Unwrap(ex); }
                            finally { try { done.Set(); } catch { } }
                        }));

                        if (!done.Wait(timeoutMs))
                        {
                            // Timeout: do NOT call form.EndInvoke(ar) - it would block until
                            // the still-pending delegate runs on the UI thread, defeating the
                            // timeout. The delegate may still complete later; `done` is
                            // deliberately not disposed to avoid ObjectDisposedException on
                            // the UI thread when it fires.
                            return DispatchResult.Fail("main thread call timed out after " + timeoutMs + " ms; operation may still execute. Inspect the design before retrying.");
                        }

                        // Success: the delegate has completed and will not touch `done`
                        // again, so disposing now is safe.
                        disposed = true;
                        done.Dispose();
                    }
                    catch
                    {
                        if (!disposed) { try { done.Dispose(); } catch { } }
                        throw;
                    }
                    return error != null ? DispatchResult.Fail(error.Message) : DispatchResult.Ok(result);
                }
                return RunInline(work);
            }
            catch (Exception ex)
            {
                return DispatchResult.Fail(Unwrap(ex).Message);
            }
        }

        /// <summary>Runs <paramref name="work"/> on the main thread; throws on failure.</summary>
        public static object InvokeOrThrow(Func<object> work, int timeoutMs = 120000)
        {
            DispatchResult r = Invoke(work, timeoutMs);
            if (!r.Success) throw new InvalidOperationException(r.Error);
            return r.Value;
        }

        private static DispatchResult RunInline(Func<object> work)
        {
            try { return DispatchResult.Ok(work()); }
            catch (Exception ex) { return DispatchResult.Fail(Unwrap(ex).Message); }
        }

        private static Exception Unwrap(Exception ex)
        {
            var e = ex;
            while (e is System.Reflection.TargetInvocationException && e.InnerException != null)
                e = e.InnerException;
            return e;
        }
    }

    /// <summary>Outcome of a dispatched main-thread call.</summary>
    public sealed class DispatchResult
    {
        public bool Success { get; private set; }
        public object Value { get; private set; }
        public string Error { get; private set; }

        public static DispatchResult Ok(object value) { return new DispatchResult { Success = true, Value = value }; }
        public static DispatchResult Fail(string error) { return new DispatchResult { Success = false, Error = error ?? "unknown error" }; }
    }
}
