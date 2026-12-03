using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace AI.Assistant
{
    /// <summary>Renders PDF pages using the Windows Runtime PDF engine.</summary>
    internal static class PdfPageRenderer
    {
        private static Type WinType(string name, string assembly)
        {
            return Type.GetType(name + ", " + assembly + ", ContentType=WindowsRuntime", true);
        }

        private static object Await(object operation, Type resultType = null)
        {
            Type actionType = WinType("Windows.Foundation.IAsyncAction", "Windows.Foundation");
            Type extensions = Type.GetType("System.WindowsRuntimeSystemExtensions, System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089", true);
            var bridge = extensions.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.Name == "AsTask" && m.GetParameters().Length == 1);
            Task task;
            if (resultType == null)
                task = (Task)bridge.First(m => !m.IsGenericMethod && m.GetParameters()[0].ParameterType == actionType).Invoke(null, new[] { operation });
            else
            {
                var method = bridge.First(m => m.IsGenericMethodDefinition && m.GetParameters()[0].ParameterType.Name.StartsWith("IAsyncOperation`1", StringComparison.Ordinal));
                task = (Task)method.MakeGenericMethod(resultType).Invoke(null, new[] { operation });
            }
            task.GetAwaiter().GetResult();
            return task.GetType().GetProperty("Result")?.GetValue(task);
        }

        internal static int PageCount(string path)
        {
            object document = Open(path);
            return Convert.ToInt32(document.GetType().GetProperty("PageCount").GetValue(document));
        }

        private static object Open(string path)
        {
            Type storage = WinType("Windows.Storage.StorageFile", "Windows.Storage");
            Type pdf = WinType("Windows.Data.Pdf.PdfDocument", "Windows.Data");
            object file = Await(storage.GetMethod("GetFileFromPathAsync").Invoke(null, new object[] { Path.GetFullPath(path) }), storage);
            MethodInfo load = pdf.GetMethods().First(m => m.Name == "LoadFromFileAsync" && m.GetParameters().Length == 1);
            return Await(load.Invoke(null, new[] { file }), pdf);
        }

        internal static byte[] Render(string path, int pageNumber, double x, double y, double width, double height, int pixels)
        {
            if (pageNumber < 1 || double.IsNaN(x) || double.IsNaN(y) || double.IsNaN(width) || double.IsNaN(height) ||
                x < 0 || y < 0 || width <= 0 || height <= 0 || x + width > 1 || y + height > 1 || pixels < 256 || pixels > 3000)
                throw new ArgumentException("Invalid page, normalized crop or output resolution.");
            object document = Open(path);
            int count = Convert.ToInt32(document.GetType().GetProperty("PageCount").GetValue(document));
            if (pageNumber > count) throw new ArgumentOutOfRangeException("pageNumber", "PDF has " + count + " pages.");
            object page = document.GetType().GetMethod("GetPage").Invoke(document, new object[] { (uint)(pageNumber - 1) });
            object stream = null;
            object reader = null;
            try
            {
                object size = page.GetType().GetProperty("Size").GetValue(page);
                double pageWidth = Convert.ToDouble(size.GetType().GetProperty("Width").GetValue(size));
                double pageHeight = Convert.ToDouble(size.GetType().GetProperty("Height").GetValue(size));
                Type optionsType = WinType("Windows.Data.Pdf.PdfPageRenderOptions", "Windows.Data");
                object options = Activator.CreateInstance(optionsType);
                Type rectType = optionsType.GetProperty("SourceRect").PropertyType;
                object rect = Activator.CreateInstance(rectType);
                rectType.GetProperty("X").SetValue(rect, x * pageWidth);
                rectType.GetProperty("Y").SetValue(rect, y * pageHeight);
                rectType.GetProperty("Width").SetValue(rect, width * pageWidth);
                rectType.GetProperty("Height").SetValue(rect, height * pageHeight);
                optionsType.GetProperty("SourceRect").SetValue(options, rect);
                optionsType.GetProperty("IsIgnoringHighContrast").SetValue(options, true);
                double ratio = width * pageWidth / (height * pageHeight);
                optionsType.GetProperty("DestinationWidth").SetValue(options, (uint)Math.Max(1, ratio >= 1 ? pixels : Math.Round(pixels * ratio)));
                optionsType.GetProperty("DestinationHeight").SetValue(options, (uint)Math.Max(1, ratio >= 1 ? Math.Round(pixels / ratio) : pixels));
                Type streamType = WinType("Windows.Storage.Streams.InMemoryRandomAccessStream", "Windows.Storage");
                stream = Activator.CreateInstance(streamType);
                MethodInfo render = page.GetType().GetMethods().First(m => m.Name == "RenderToStreamAsync" && m.GetParameters().Length == 2);
                Await(render.Invoke(page, new[] { stream, options }));
                ulong length = Convert.ToUInt64(streamType.GetProperty("Size").GetValue(stream));
                if (length == 0 || length > 16 * 1024 * 1024) throw new IOException("Rendered page is empty or exceeds 16 MB.");
                object input = streamType.GetMethod("GetInputStreamAt").Invoke(stream, new object[] { 0UL });
                Type readerType = WinType("Windows.Storage.Streams.DataReader", "Windows.Storage");
                reader = Activator.CreateInstance(readerType, input);
                uint loaded = Convert.ToUInt32(Await(readerType.GetMethod("LoadAsync").Invoke(reader, new object[] { (uint)length }), typeof(uint)));
                if (loaded != length) throw new IOException("Incomplete PDF page image.");
                var bytes = new byte[loaded];
                readerType.GetMethod("ReadBytes").Invoke(reader, new object[] { bytes });
                return bytes;
            }
            finally
            {
                (reader as IDisposable)?.Dispose();
                (stream as IDisposable)?.Dispose();
                (page as IDisposable)?.Dispose();
            }
        }
    }
}
