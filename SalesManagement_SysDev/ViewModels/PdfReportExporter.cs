using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace SalesManagement_SysDev
{
    internal static class PdfReportExporter
    {
        private const double PageWidth = 793.71;
        private const double PageHeight = 1122.52;
        private const double RasterScale = 2;
        private static readonly CultureInfo Japanese = CultureInfo.GetCultureInfo("ja-JP");

        public static void Save(UserControl owner, string title, string fileName, DataGrid grid,
            params (string Label, string Value)[] fields)
        {
            if (grid.Items.Count == 0) return;

            Window? window = Window.GetWindow(owner);
            var dialog = new SaveFileDialog
            {
                Title = "PDFの保存先を選択",
                FileName = fileName,
                Filter = "PDF ファイル (*.pdf)|*.pdf",
                DefaultExt = ".pdf",
                AddExtension = true,
                OverwritePrompt = true
            };
            bool? accepted = window == null ? dialog.ShowDialog() : dialog.ShowDialog(window);
            if (accepted != true) return;

            try
            {
                FlowDocument document = CreateDocument(title, grid, fields);
                SavePdf(dialog.FileName, ((IDocumentPaginatorSource)document).DocumentPaginator);
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                MessageBox.Show("PDFを保存できませんでした。保存先とファイルの状態を確認してください。",
                    "PDF保存", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private static FlowDocument CreateDocument(string title, DataGrid grid,
            IReadOnlyList<(string Label, string Value)> fields)
        {
            var document = new FlowDocument
            {
                PageWidth = PageWidth,
                PageHeight = PageHeight,
                PagePadding = new Thickness(48),
                ColumnWidth = PageWidth,
                FontFamily = new FontFamily("Yu Gothic UI"),
                FontSize = 14,
                Foreground = Brushes.Black,
                Language = XmlLanguage.GetLanguage("ja-JP")
            };
            document.Blocks.Add(new Paragraph(new Run(title))
            {
                FontSize = 25,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 16)
            });
            foreach (var field in fields)
                document.Blocks.Add(new Paragraph(new Run($"{field.Label}　{field.Value}"))
                {
                    Margin = new Thickness(0, 0, 0, 5)
                });

            var columns = grid.Columns.OfType<DataGridTextColumn>()
                .Where(column => column.Visibility == Visibility.Visible && column.Binding is Binding)
                .OrderBy(column => column.DisplayIndex)
                .ToArray();

            document.Blocks.Add(new Paragraph(new Run($"件数：{grid.Items.Count}"))
            {
                Margin = new Thickness(0, 12, 0, 12)
            });

            foreach (object item in grid.Items)
            {
                var paragraph = new Paragraph
                {
                    BorderBrush = Brushes.LightGray,
                    BorderThickness = new Thickness(0, 1, 0, 0),
                    Padding = new Thickness(0, 8, 0, 0),
                    Margin = new Thickness(0, 0, 0, 8)
                };
                for (int i = 0; i < columns.Length; i++)
                {
                    if (i > 0) paragraph.Inlines.Add(new LineBreak());
                    var column = columns[i];
                    paragraph.Inlines.Add(new Bold(new Run($"{column.Header}　")));
                    paragraph.Inlines.Add(new Run(ReadText(item, (Binding)column.Binding)));
                }
                document.Blocks.Add(paragraph);
            }

            return document;
        }

        private static string ReadText(object item, Binding original)
        {
            var text = new TextBlock { Language = XmlLanguage.GetLanguage("ja-JP") };
            text.SetBinding(TextBlock.TextProperty, new Binding
            {
                Path = original.Path,
                Source = item,
                Mode = BindingMode.OneWay,
                StringFormat = original.StringFormat,
                TargetNullValue = original.TargetNullValue,
                Converter = original.Converter,
                ConverterParameter = original.ConverterParameter,
                ConverterCulture = original.ConverterCulture ?? Japanese
            });
            return text.Text ?? "";
        }

        private static void SavePdf(string destination, DocumentPaginator paginator)
        {
            string temporary = Path.Combine(Path.GetDirectoryName(destination)!, Path.GetRandomFileName());
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                    WritePdf(stream, paginator);
                File.Move(temporary, destination, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        // WPF lays out Japanese text and wraps it before each page is rendered.
        // The PDF stores each rendered page as a JPEG image.
        private static void WritePdf(Stream stream, DocumentPaginator paginator)
        {
            paginator.PageSize = new Size(PageWidth, PageHeight);
            paginator.ComputePageCount();
            int pages = paginator.PageCount;
            var offsets = new long[3 + 3 * pages];
            void Write(string value) => stream.Write(Encoding.ASCII.GetBytes(value));
            void Begin(int number)
            {
                offsets[number] = stream.Position;
                Write(FormattableString.Invariant($"{number} 0 obj\n"));
            }
            void End() => Write("endobj\n");

            Write("%PDF-1.4\n");
            stream.Write(new byte[] { 37, 226, 227, 207, 211, 10 });
            Begin(1);
            Write("<< /Type /Catalog /Pages 2 0 R >>\n");
            End();
            Begin(2);
            string children = string.Join(" ", Enumerable.Range(0, pages)
                .Select(index => FormattableString.Invariant($"{3 + 3 * index} 0 R")));
            Write(FormattableString.Invariant($"<< /Type /Pages /Count {pages} /Kids [{children}] >>\n"));
            End();

            int width = (int)Math.Ceiling(PageWidth * RasterScale);
            int height = (int)Math.Ceiling(PageHeight * RasterScale);
            const string content = "q\n595.28 0 0 841.89 0 0 cm\n/PageImage Do\nQ\n";
            for (int index = 0; index < pages; index++)
            {
                int pageNumber = 3 + 3 * index;
                Begin(pageNumber);
                Write(FormattableString.Invariant(
                    $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595.28 841.89] /Resources << /XObject << /PageImage {pageNumber + 1} 0 R >> >> /Contents {pageNumber + 2} 0 R >>\n"));
                End();

                using DocumentPage page = paginator.GetPage(index);
                byte[] jpeg = RenderPage(page, width, height);
                Begin(pageNumber + 1);
                Write(FormattableString.Invariant(
                    $"<< /Type /XObject /Subtype /Image /Width {width} /Height {height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpeg.Length} >>\nstream\n"));
                stream.Write(jpeg);
                Write("\nendstream\n");
                End();

                Begin(pageNumber + 2);
                Write(FormattableString.Invariant($"<< /Length {content.Length} >>\nstream\n{content}endstream\n"));
                End();
            }

            long xref = stream.Position;
            Write(FormattableString.Invariant($"xref\n0 {offsets.Length}\n0000000000 65535 f \n"));
            foreach (long offset in offsets.Skip(1))
                Write(FormattableString.Invariant($"{offset:D10} 00000 n \n"));
            Write(FormattableString.Invariant(
                $"trailer\n<< /Size {offsets.Length} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n"));
        }

        private static byte[] RenderPage(DocumentPage page, int width, int height)
        {
            var visual = new DrawingVisual();
            var bounds = new Rect(0, 0, PageWidth, PageHeight);
            using (DrawingContext drawing = visual.RenderOpen())
            {
                drawing.DrawRectangle(Brushes.White, null, new Rect(0, 0, PageWidth + 1, PageHeight + 1));
                var pageBrush = new VisualBrush(page.Visual)
                {
                    ViewboxUnits = BrushMappingMode.Absolute,
                    Viewbox = bounds,
                    Stretch = Stretch.Fill
                };
                drawing.DrawRectangle(pageBrush, null, bounds);
            }

            var bitmap = new RenderTargetBitmap(width, height, 96 * RasterScale, 96 * RasterScale, PixelFormats.Pbgra32);
            bitmap.Render(visual);

            var rgb = new FormatConvertedBitmap(bitmap, PixelFormats.Bgr24, null, 0);
            var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
            encoder.Frames.Add(BitmapFrame.Create(rgb));
            using var buffer = new MemoryStream();
            encoder.Save(buffer);
            return buffer.ToArray();
        }
    }
}
