using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using PCB;

namespace AI.Assistant
{
    /// <summary>
    /// Altium window capture. Runs in-process, so it can focus the requested document
    /// type (and optionally zoom to components) before grabbing the Altium main window.
    /// The PNG is written under MCPSettings.DataDir\screenshots and the file path returned
    /// (the MCP layer is text-only, so the image is delivered as a path, not a binary blob).
    /// </summary>
    public static partial class AltiumHelper
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect rect);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);

        /// <summary>
        /// Captures the Altium Designer main window as a PNG and returns the file path.
        /// viewType: "pcb" (default) or "sch" - focuses that document type first.
        /// zoomTo (PCB only): JSON array of designators to select + zoom to before capture.
        /// fileName: optional output name (a timestamped name is generated when omitted).
        /// </summary>
        public static string PcbCaptureScreenshot(string viewType = "pcb", string zoomTo = null, string fileName = null)
        {
            try
            {
                if (viewType.Equals("sch", StringComparison.OrdinalIgnoreCase))
                    PrepareSchView();
                else
                    PreparePcbView(zoomTo);

                IntPtr hwnd = FindMainWindow();
                if (hwnd == IntPtr.Zero)
                    return "Error: no Altium main window found to capture.";

                if (IsIconic(hwnd))
                {
                    ShowWindow(hwnd, 9); // SW_RESTORE: minimized windows have unusable bounds.
                    System.Threading.Thread.Sleep(150);
                }

                if (!GetWindowRect(hwnd, out NativeRect r))
                    return "Error: failed to read the Altium window bounds.";
                int w = r.Right - r.Left, h = r.Bottom - r.Top;
                if (w <= 0 || h <= 0)
                    return "Error: Altium window has zero size.";

                try { SetForegroundWindow(hwnd); } catch (Exception ex) { Catch.Log(ex); }
                System.Threading.Thread.Sleep(150);

                using (var bmp = new Bitmap(w, h))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        IntPtr hdc = g.GetHdc();
                        try
                        {
                            bool ok = PrintWindow(hwnd, hdc, 0x2); // PW_RENDERFULLCONTENT
                            if (!ok) ok = PrintWindow(hwnd, hdc, 0);
                            if (!ok)
                            {
                                g.ReleaseHdc(hdc);
                                using (Graphics copy = Graphics.FromImage(bmp))
                                    copy.CopyFromScreen(r.Left, r.Top, 0, 0, new Size(w, h));
                                hdc = IntPtr.Zero;
                            }
                        }
                        finally
                        {
                            if (hdc != IntPtr.Zero)
                                try { g.ReleaseHdc(hdc); } catch (Exception ex) { Catch.Log(ex); }
                        }
                    }

                    string dir = Path.Combine(MCPSettings.DataDir, "screenshots");
                    try { Directory.CreateDirectory(dir); } catch (Exception ex) { Catch.Log(ex); }
                    string name = string.IsNullOrWhiteSpace(fileName)
                        ? "altium_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png"
                        : (fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? fileName : fileName + ".png");
                    string path = Path.Combine(dir, name);
                    bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);

                    return DesignJson.ToJson(new Dictionary<string, object>
                    {
                        ["success"] = true,
                        ["view_type"] = viewType.Equals("sch", StringComparison.OrdinalIgnoreCase) ? "sch" : "pcb",
                        ["file_path"] = path,
                        ["width"] = w,
                        ["height"] = h,
                        ["zoom_to_count"] = string.IsNullOrWhiteSpace(zoomTo) ? 0 : ParseStringList(zoomTo).Count
                    });
                }
            }
            catch (Exception ex)
            {
                LogCatch("PcbCaptureScreenshot", ex);
                return "Error: screenshot failed: " + ex.Message;
            }
        }

        private static void PreparePcbView(string zoomTo)
        {
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) { ServerLog.Write("SDK", "Capture.PreparePcbView: " + err); return; }
            FocusPcbBoard(board);

            if (string.IsNullOrWhiteSpace(zoomTo)) return;
            const long margin = 400000;
            long minX = long.MaxValue, minY = long.MaxValue, maxX = long.MinValue, maxY = long.MinValue;
            bool any = false;
            foreach (string des in ParseStringList(zoomTo))
            {
                IPCB_Component comp = FindPcbComponent(board, des);
                if (comp == null) continue;
                try { comp.SetState_Selected(true); } catch (Exception ex) { Catch.Log(ex); }
                try
                {
                    ICoordRect rect = comp.Internal_BoundingRectangleNoNameComment();
                    if (rect != null)
                    {
                        minX = Math.Min(minX, rect.GetX1()); minY = Math.Min(minY, rect.GetY1());
                        maxX = Math.Max(maxX, rect.GetX2()); maxY = Math.Max(maxY, rect.GetY2());
                        any = true;
                    }
                }
                catch (Exception ex) { Catch.Log(ex); }
            }
            if (any)
            {
                try
                {
                    board.GraphicalView_ZoomOnRect((int)(minX - margin), (int)(minY - margin), (int)(maxX + margin), (int)(maxY + margin));
                    board.GraphicalView_ZoomRedraw();
                }
                catch (Exception ex) { LogCatch("Capture.Zoom", ex); }
            }
        }

        private static void PrepareSchView()
        {
            foreach (var doc in GetProjectDocuments())
            {
                string kind = doc.TryGetValue("Kind", out object k) ? k?.ToString() : "";
                string path = doc.TryGetValue("FullPath", out object p) ? p?.ToString() : "";
                if (kind != null && kind.StartsWith("SCH", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(path))
                {
                    OpenDocument(path);
                    return;
                }
            }
        }

        private static IntPtr FindMainWindow()
        {
            try
            {
                IntPtr h = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
                // Altium may expose a small/zero-sized helper as Process.MainWindowHandle.
                IntPtr largest = IntPtr.Zero;
                long largestArea = 0;
                uint processId = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
                EnumWindows((window, ignored) =>
                {
                    GetWindowThreadProcessId(window, out uint owner);
                    if (owner == processId && IsWindowVisible(window) && GetWindowRect(window, out NativeRect bounds))
                    {
                        long area = (long)(bounds.Right - bounds.Left) * (bounds.Bottom - bounds.Top);
                        if (bounds.Right > bounds.Left && bounds.Bottom > bounds.Top && area > largestArea)
                        { largestArea = area; largest = window; }
                    }
                    return true;
                }, IntPtr.Zero);
                if (largest != IntPtr.Zero) return largest;
                if (HasCaptureBounds(h)) return h;
            }
            catch (Exception ex) { Catch.Log(ex); }
            try
            {
                var form = Commands.Panel?.PanelForm?.FindForm();
                if (form != null && HasCaptureBounds(form.Handle)) return form.Handle;
            }
            catch (Exception ex) { Catch.Log(ex); }
            return IntPtr.Zero;
        }

        private static bool HasCaptureBounds(IntPtr handle)
        {
            return handle != IntPtr.Zero && GetWindowRect(handle, out NativeRect rect) &&
                rect.Right > rect.Left && rect.Bottom > rect.Top;
        }

        private delegate bool EnumWindowsCallback(IntPtr window, IntPtr parameter);
        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr parameter);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr window, int command);
    }
}
