using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AI.Assistant;
using AI.Assistant.Controls;
using AI.Assistant.Controls.Behaviors;
using AI.Assistant.Controls.ViewModels;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

public static class AttachmentContractTests
{
    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }

    private static ChatAttachment Import(string file, string storage)
    {
        return (ChatAttachment)typeof(ChatAttachment).GetMethod("Import", BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { file, storage });
    }

    private static void Archive(string file, Dictionary<string, string> entries)
    {
        using (var stream = File.Create(file))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            foreach (var entry in entries)
                using (var writer = new StreamWriter(zip.CreateEntry(entry.Key).Open())) writer.Write(entry.Value);
    }

    private static void ValidPdf(string path)
    {
        using (var stream = File.Create(path))
        {
            Action<string> write = s => { byte[] bytes = Encoding.ASCII.GetBytes(s); stream.Write(bytes, 0, bytes.Length); };
            write("%PDF-1.4\n");
            var offsets = new List<long> { 0 };
            string[] objects = {
                "<< /Type /Catalog /Pages 2 0 R >>",
                "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
                "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 400] /Contents 4 0 R /Resources << >> >>",
                "<< /Length 19 >>\nstream\n10 20 m 100 20 l S\nendstream" };
            for (int i = 0; i < objects.Length; i++)
            { offsets.Add(stream.Position); write((i + 1) + " 0 obj\n" + objects[i] + "\nendobj\n"); }
            long xref = stream.Position;
            write("xref\n0 5\n0000000000 65535 f \n");
            foreach (long offset in offsets.Skip(1)) write(offset.ToString("D10") + " 00000 n \n");
            write("trailer\n<< /Size 5 /Root 1 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
        }
    }

    private static IEnumerable<T> Descendants<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T) yield return (T)child;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static void DrainDispatcher()
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,
            new Action(() => frame.Continue = false));
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }

    private static int TestChatScroll()
    {
        var box = new RichTextBox { IsReadOnly = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var window = new Window { Width = 400, Height = 220, ShowInTaskbar = false, WindowStyle = WindowStyle.None,
            ShowActivated = false, Opacity = 0, Content = box };
        try
        {
            var first = new SessionViewModel("first", "First");
            for (int i = 0; i < 30; i++) first.AddUserMessage("Message " + i + " - text to create a long conversation.");
            ChatDocument.SetSession(box, first);
            window.Show();
            DrainDispatcher();
            Check(box.ExtentHeight > box.ViewportHeight && box.VerticalOffset >= box.ExtentHeight - box.ViewportHeight - 2,
                "Restored conversation did not open at the bottom.");
            box.ScrollToHome(); DrainDispatcher();
            first.AddUserMessage("Newest message"); DrainDispatcher();
            Check(box.VerticalOffset >= box.ExtentHeight - box.ViewportHeight - 2,
                "New message did not return to the bottom.");
            first.AppendAnswer("A streamed response"); first.FlushAll(); DrainDispatcher();
            Check(box.VerticalOffset >= box.ExtentHeight - box.ViewportHeight - 2,
                "Streaming answer did not stay at the bottom.");
            var second = new SessionViewModel("second", "Second");
            for (int i = 0; i < 25; i++) second.AddUserMessage("Second conversation " + i);
            ChatDocument.SetSession(box, second); DrainDispatcher();
            Check(box.ExtentHeight > box.ViewportHeight && box.VerticalOffset >= box.ExtentHeight - box.ViewportHeight - 2,
                "Switching conversations did not show the bottom.");
            box.ScrollToHome(); DrainDispatcher();
            Check(box.VerticalOffset < box.ExtentHeight - box.ViewportHeight - 2, "User cannot scroll up to read older messages.");
            return 5;
        }
        finally { ChatDocument.SetSession(box, null); window.Close(); }
    }

    public static int Run()
    {
        string directory = Path.Combine(Path.GetTempPath(), "AI.Assistant.Attachments.Tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string storage = Path.Combine(directory, "stored");
        try
        {
            string source = Path.Combine(directory, "notes.txt");
            File.WriteAllText(source, "R1 = 10 kohm; verify pin 1.", Encoding.Unicode);
            var document = Import(source, storage);
            File.Delete(source);
            Check(document.Text.Contains("10 kohm") && File.Exists(document.FilePath), "Attachment was not copied/decoded independently of source.");
            string docx = Path.Combine(directory, "notes.docx");
            Archive(docx, new Dictionary<string, string> { { "word/document.xml", "<document><p><r><t>Supply 3.3 V</t></r></p></document>" } });
            var office = Import(docx, storage);
            Check(office.Text.Contains("Supply 3.3 V"), "DOCX text was not extracted.");
            string pdf = Path.Combine(directory, "notes.pdf");
            File.WriteAllText(pdf, "%PDF-1.4\n1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n" +
                "2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n" +
                "3 0 obj\n<< /Type /Page /Parent 2 0 R /Contents 4 0 R >>\nendobj\n" +
                "4 0 obj\n<< /Length 37 >>\nstream\nBT /F1 12 Tf (R2 is 100 ohm) Tj ET\nendstream\nendobj\n%%EOF", Encoding.ASCII);
            var pdfAttachment = Import(pdf, storage);
            Check(pdfAttachment.Text.Contains("R2 is 100 ohm") && pdfAttachment.IsPdf, "PDF text/type was not extracted.");
            var pdfMessage = new ChatMessage { Role = "user", Content = "Trace connections", Attachments = new List<ChatAttachment> { pdfAttachment } };
            var pdfOpenAi = (JArray)pdfMessage.ToJson()["content"];
            string pdfData = Convert.ToBase64String(File.ReadAllBytes(pdf));
            Check(pdfOpenAi.Any(b => (string)b["type"] == "file" &&
                (string)b["file"]["file_data"] == "data:application/pdf;base64," + pdfData) &&
                pdfOpenAi.Any(b => (string)b["type"] == "text" && ((string)b["text"]).Contains("R2 is 100 ohm")), "Original PDF or supplemental text was lost in OpenAI payload.");
            object[] pdfArgs = { new List<ChatMessage> { pdfMessage }, null };
            var pdfAnthropic = (JArray)typeof(LLMClient).GetMethod("BuildAnthropicMessages", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, pdfArgs);
            Check(((JArray)pdfAnthropic[0]["content"]).Any(b => (string)b["type"] == "document" &&
                (string)b["source"]["media_type"] == "application/pdf" &&
                (string)b["source"]["data"] == pdfData), "Original PDF was lost in Anthropic payload.");
            string graphicalPdf = Path.Combine(directory, "drawing.pdf");
            File.WriteAllText(graphicalPdf, "%PDF-1.4\n1 0 obj\n<< /Type /Page /Contents 2 0 R >>\nendobj\n" +
                "2 0 obj\n<< /Length 30 >>\nstream\n10 20 m 100 20 l S 100 20 m 100 80 l S\nendstream\nendobj\n%%EOF", Encoding.ASCII);
            var drawing = Import(graphicalPdf, storage);
            Check(drawing.IsPdf && File.ReadAllBytes(drawing.FilePath).SequenceEqual(File.ReadAllBytes(graphicalPdf)),
                "Graphics-only PDF was rejected or its drawing stream changed.");
            var restoredPdf = JsonConvert.DeserializeObject<ChatMessage>(JsonConvert.SerializeObject(pdfMessage));
            Check(((JArray)restoredPdf.ToJson()["content"]).Any(b => (string)b["type"] == "file" && (string)b["file"]["file_data"] == "data:application/pdf;base64," + pdfData),
                "PDF attachment could not be retransmitted after session restore.");
            string validPdf = Path.Combine(directory, "valid.pdf");
            ValidPdf(validPdf);
            var validAttachment = Import(validPdf, storage);
            Check(validAttachment.PdfPageCount == 1 && validAttachment.PdfPageImages != null && validAttachment.PdfPageImages.Count == 1,
                "Windows PDF page rendering failed: " + validAttachment.PdfRenderError);
            var validMessage = new ChatMessage { Role = "user", Content = "Inspect the drawing", Attachments = new List<ChatAttachment> { validAttachment } };
            Check(((JArray)validMessage.ToJson()["content"]).Any(b => (string)b["type"] == "image_url"),
                "Rendered page was not sent as an image.");
            object[] validArgs = { new List<ChatMessage> { validMessage }, null };
            var validAnthropic = (JArray)typeof(LLMClient).GetMethod("BuildAnthropicMessages", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, validArgs);
            Check(((JArray)validAnthropic[0]["content"]).Any(b => (string)b["type"] == "image"), "Anthropic did not receive the page image.");
            string cropResult = AltiumHelper.PdfRenderPage(validPdf, 1, "[0,0,0.5,0.5]");
            string cropPath = cropResult.StartsWith("Error") ? null : (string)JObject.Parse(cropResult)["imagePath"];
            try
            {
                Check(cropPath != null && File.Exists(cropPath), "PDF crop failed: " + cropResult);
                var crop = new ChatAttachment { Name = "crop", FilePath = cropPath, MediaType = "image/png" };
                Check(crop.Preview != null, "Rendered crop is not a valid PNG image.");
            }
            finally { if (cropPath != null && File.Exists(cropPath)) File.Delete(cropPath); }
            Check(AltiumHelper.PdfRenderPage(validPdf, 1, "[0.8,0,0.5,1]").StartsWith("Error:"), "Invalid crop was accepted.");
            File.Delete(validAttachment.PdfPageImages[0]);
            Check(((JArray)validMessage.ToJson()["content"]).Any(b => (string)b["type"] == "file"),
                "Missing page image did not fall back to the original PDF.");
            string pptx = Path.Combine(directory, "slides.pptx");
            Archive(pptx, new Dictionary<string, string> {
                { "ppt/slides/slide10.xml", "<slide><p><r><t>Last slide</t></r></p></slide>" },
                { "ppt/slides/slide2.xml", "<slide><p><r><t>Earlier slide</t></r></p></slide>" } });
            string slides = Import(pptx, storage).Text;
            Check(slides.IndexOf("Earlier slide") < slides.IndexOf("Last slide"), "Slide reading order was lost.");
            string xlsx = Path.Combine(directory, "bom.xlsx");
            Archive(xlsx, new Dictionary<string, string> {
                { "xl/sharedStrings.xml", "<sst><si><t>R1</t></si></sst>" },
                { "xl/worksheets/sheet1.xml", "<worksheet><row><c r='A1' t='s'><v>0</v></c><c r='B1'><v>10</v></c></row></worksheet>" } });
            Check(Import(xlsx, storage).Text.Contains("A1=R1\tB1=10"), "Spreadsheet shared strings/cell coordinates were lost.");
            string png = Path.Combine(directory, "board.png");
            var pixels = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, new byte[16], 8);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(pixels));
            using (var output = File.Create(png)) encoder.Save(output);
            var image = Import(png, storage);
            Check(image.Preview != null && image.MediaType == "image/png", "Image import/preview failed.");
            var message = new ChatMessage { Role = "user", Content = "Inspect", Attachments = new List<ChatAttachment> { document, image } };
            var openai = (JArray)message.ToJson()["content"];
            Check(openai.Count == 3 && (string)openai[2]["image_url"]["url"] ==
                "data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(image.FilePath)), "OpenAI image content was not transmitted.");
            object[] args = { new List<ChatMessage> { message, new ChatMessage { Role = "assistant", Content = "Previous result" } }, null };
            var anthropic = (JArray)typeof(LLMClient).GetMethod("BuildAnthropicMessages", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, args);
            Check((string)anthropic[0]["content"][2]["source"]["media_type"] == "image/png" &&
                (string)anthropic[1]["role"] == "assistant", "Anthropic image content or assistant history role was lost.");
            object[] batchArgs = { new List<ChatMessage> {
                new ChatMessage { Role = "assistant", ToolCalls = new List<ToolCallInfo> {
                    new ToolCallInfo { Id = "a", FunctionName = "one", FunctionArguments = "{}" },
                    new ToolCallInfo { Id = "b", FunctionName = "two", FunctionArguments = "{}" } } },
                new ChatMessage { Role = "tool", ToolCallId = "a", Content = "first" },
                new ChatMessage { Role = "tool", ToolCallId = "b", Content = "second" } }, null };
            var batchPayload = (JArray)typeof(LLMClient).GetMethod("BuildAnthropicMessages", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, batchArgs);
            Check(batchPayload.Count == 2 && ((JArray)batchPayload[1]["content"]).Count == 2 &&
                (string)batchPayload[1]["content"][1]["tool_use_id"] == "b", "Anthropic batch results must share one user turn with both call IDs.");
            string serialized = JsonConvert.SerializeObject(message);
            var restored = JsonConvert.DeserializeObject<ChatMessage>(serialized);
            Check(restored.Attachments.Count == 2 && restored.Attachments[0].Text.Contains("10 kohm") && !serialized.Contains("base64"),
                "Attachment persistence stored base64 or lost document content.");
            var session = new SessionViewModel("attachments", "Attachments");
            session.AddUserMessage("Inspect", message.Attachments);
            var display = new SessionViewModel("restored", "Attachments");
            display.RestoreMessages(session.GetDisplayMessages());
            Check(display.GetDisplayMessages()[0].Attachments.Count == 2, "Display history lost attachments.");
            var textbox = new TextBox();
            bool invoked = false;
            AttachmentPaste.SetCommand(textbox, new RelayCommand(_ => invoked = true));
            var files = new DataObject(DataFormats.FileDrop, new[] { png });
            var paste = new DataObjectPastingEventArgs(files, false, DataFormats.FileDrop);
            textbox.RaiseEvent(paste);
            Check(invoked && paste.CommandCancelled, "File paste did not route to the attachment command.");
            invoked = false;
            var plain = new DataObjectPastingEventArgs(new DataObject(DataFormats.UnicodeText, "plain text"), false, DataFormats.UnicodeText);
            textbox.RaiseEvent(plain);
            Check(!invoked && !plain.CommandCancelled, "Normal text paste was intercepted.");
            string invalid = Path.Combine(directory, "binary.exe"); File.WriteAllBytes(invalid, new byte[4]);
            bool rejected = false;
            try { Import(invalid, storage); } catch (TargetInvocationException ex) { rejected = ex.InnerException is IOException; }
            Check(rejected, "Unsupported binary attachment was silently accepted.");
            string oversized = Path.Combine(directory, "large.txt");
            using (var output = File.Create(oversized)) output.SetLength(ChatAttachment.MaxFileBytes + 1L);
            rejected = false;
            try { Import(oversized, storage); } catch (TargetInvocationException ex) { rejected = ex.InnerException is IOException; }
            Check(rejected, "Oversized attachment was accepted.");
            File.WriteAllText(source, new string('a', 61000));
            Check(Import(source, storage).Text.Contains("truncated"), "Document truncation was not disclosed.");
            List<ChatAttachment> sent = null;
            string sentPrompt = null;
            using (var vm = new AIAssistantViewModel(null, attachmentExecutor: (prompt, attached, output, ct) =>
            {
                sent = attached; sentPrompt = prompt;
                return System.Threading.Tasks.Task.FromResult(0);
            }))
            {
                vm.PendingAttachments.Add(image);
                using (var stream = typeof(AIAssistantViewModel).Assembly.GetManifestResourceStream("AI.Assistant.UI.AIAssistantControl.xaml"))
                {
                    var root = (Grid)System.Windows.Markup.XamlReader.Load(stream);
                    var host = new UserControl { Content = root, DataContext = vm };
                    foreach (double width in new[] { 360.0, 600.0 })
                    {
                        host.Measure(new Size(width, 420)); host.Arrange(new Rect(0, 0, width, 420)); host.UpdateLayout();
                        var input = Descendants<TextBox>(host).First(t => t.Name == "Input" && t.ActualWidth > 0);
                        Check(input.ActualWidth > 120, "Attachment button left insufficient width for chat input.");
                        var attach = Descendants<Button>(host).First(b => b.Command == vm.AttachFilesCommand && b.ActualWidth > 0);
                        Check(attach.ActualWidth >= 27 && attach.IsEnabled, "Paperclip is missing or disabled in an idle composer: " + attach.ActualWidth);
                        Check(attach.TranslatePoint(new Point(), host).X < input.TranslatePoint(new Point(), host).X &&
                            Descendants<System.Windows.Shapes.Path>(attach).Any(), "Paperclip must be a visible vector icon to the left of the input.");
                    }
                    host.Content = null;
                }
                Check(vm.SendCommand.CanExecute(null), "Attachment-only message cannot be sent.");
                vm.SendCommand.Execute(null);
                Check(sent != null && sent.Count == 1 && sentPrompt == "Analyze the attached files." &&
                    vm.PendingAttachments.Count == 0 && vm.ActiveSession.GetDisplayMessages()[0].Attachments.Count == 1,
                    "Attachment-only send dropped files or did not clear the draft.");
            }
            return 34 + TestChatScroll();
        }
        finally { Directory.Delete(directory, true); }
    }
}
