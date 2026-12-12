using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace WtOverlay.Views;

/// <summary>
/// Оффлайн-анализатор скриншотов боя: YOLOv8 ONNX находит технику на изображении.
/// Не подключён к игре в реальном времени — только разбор файлов (записи боя, тренировка).
/// </summary>
public partial class AnalyzeWindow : Window
{
    private string? _imagePath;
    private InferenceSession? _session;
    private string[]? _classNames;

    // Стандартные классы COCO — при использовании своей модели под_war замените на classes.txt
    private static readonly string[] CocoNames =
    {
        "person","bicycle","car","motorcycle","airplane","bus","train","truck","boat",
        "traffic light","fire hydrant","stop sign","parking meter","bench","bird","cat","dog",
        "horse","sheep","cow","elephant","bear","zebra","giraffe","backpack","umbrella",
        "handbag","tie","suitcase","frisbee","skis","snowboard","sports ball","kite",
        "baseball bat","baseball glove","skateboard","surfboard","tennis racket","bottle",
        "wine glass","cup","fork","knife","spoon","bowl","banana","apple","sandwich","orange",
        "broccoli","carrot","hot dog","pizza","donut","cake","chair","couch","potted plant",
        "bed","dining table","toilet","tv","laptop","mouse","remote","keyboard","cell phone",
        "microwave","oven","toaster","sink","refrigerator","book","clock","vase","scissors",
        "teddy bear","hair drier","toothbrush",
    };

    public AnalyzeWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await TryLoadModelAsync();
    }

    private async Task TryLoadModelAsync()
    {
        try
        {
            var modelPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "yolov8n.onnx");
            if (!File.Exists(modelPath))
            {
                StatusText.Text = "Модель yolov8n.onnx не найдена рядом с exe — скачайте ultralytics YOLOv8n и положите рядом";
                return;
            }
            StatusText.Text = "Загрузка модели…";
            var classesPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "classes.txt");
            _classNames = File.Exists(classesPath) ? File.ReadAllLines(classesPath) : CocoNames;

            await Task.Run(() => _session = new InferenceSession(modelPath));
            StatusText.Text = "Модель готова ✓";
            UpdateButtons();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Ошибка загрузки модели";
            App.Log($"Analyze model: {ex.Message}");
        }
    }

    private void UpdateButtons()
    {
        AnalyzeBtn.IsEnabled = _imagePath is not null && _session is not null;
    }

    private void Pick_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Изображения|*.png;*.jpg;*.jpeg;*.bmp",
            Title = "Скриншот боя",
        };
        if (dlg.ShowDialog(this) != true) return;

        _imagePath = dlg.FileName;
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.UriSource = new Uri(_imagePath);
            img.EndInit();
            img.Freeze();
            Preview.Source = img;
        }
        catch (Exception ex)
        {
            App.Log($"Analyze pick: {ex.Message}");
            return;
        }
        UpdateButtons();
    }

    private async void Analyze_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null || _imagePath is null) return;
        AnalyzeBtn.IsEnabled = false;
        StatusText.Text = "Анализ…";

        try
        {
            var path = _imagePath;
            var (boxes, labels, scores) = await Task.Run(() => RunInference(path));
            DrawBoxes(boxes, labels, scores);
            var lines = boxes.Select((b, i) =>
                $"[{labels[i]}]  score={scores[i]:0.00}  ({b[0]:0},{b[1]:0})-({b[2]:0},{b[3]:0})");
            ResultBox.Text = boxes.Count == 0
                ? "Объектов не найдено."
                : string.Join(Environment.NewLine, lines);
            StatusText.Text = $"Готово: {boxes.Count} объектов";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Ошибка анализа";
            ResultBox.Text = ex.ToString();
            App.Log($"Analyze run: {ex}");
        }
        finally
        {
            UpdateButtons();
        }
    }

    private (List<float[]> Boxes, List<string> Labels, List<float> Scores) RunInference(string imagePath)
    {
        const int inputSize = 640;
        using var bitmap = new System.Drawing.Bitmap(imagePath);
        var (rw, rh) = (bitmap.Width, bitmap.Height);
        var scale = Math.Min((float)inputSize / rw, (float)inputSize / rh);
        var nw = (int)(rw * scale);
        var nh = (int)(rh * scale);

        // letterbox в 640x640
        using var resized = new System.Drawing.Bitmap(nw, nh);
        using (var g = System.Drawing.Graphics.FromImage(resized))
            g.DrawImage(bitmap, 0, 0, nw, nh);
        using var canvas = new System.Drawing.Bitmap(inputSize, inputSize);
        using (var g2 = System.Drawing.Graphics.FromImage(canvas))
        {
            g2.Clear(System.Drawing.Color.Black);
            g2.DrawImage(resized, (inputSize - nw) / 2, (inputSize - nh) / 2);
        }

        // NHWC float 0..1
        var input = new DenseTensor<float>(new[] { 1, inputSize, inputSize, 3 });
        var rect = new System.Drawing.Rectangle(0, 0, inputSize, inputSize);
        var bd = canvas.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            unsafe
            {
                var ptr = (byte*)bd.Scan0;
                for (var y = 0; y < inputSize; y++)
                for (var x = 0; x < inputSize; x++)
                {
                    var o = y * bd.Stride + x * 4;
                    input[0, y, x, 0] = ptr[o + 2] / 255f; // R
                    input[0, y, x, 1] = ptr[o + 1] / 255f; // G
                    input[0, y, x, 2] = ptr[o] / 255f;     // B
                }
            }
        }
        finally { canvas.UnlockBits(bd); }

        var inputs = new List<NamedOnnxValue> { NamedOnnxValue.CreateFromTensor("images", input) };
        using var results = _session!.Run(inputs);
        var output = results.First().AsEnumerable<NamedOnnxValue>().First().Value as DenseTensor<float>
                     ?? throw new InvalidOperationException("Неожиданный выход модели");

        // YOLOv8: [1, 84, 8400] — 4 box + 80 классов
        var numBoxes = output.Dimensions[2];
        var numClasses = output.Dimensions[1] - 4;
        var boxes = new List<float[]>();
        var labels = new List<string>();
        var scores = new List<float>();

        for (var i = 0; i < numBoxes; i++)
        {
            var bestCls = 0;
            var bestScore = 0f;
            for (var c = 0; c < numClasses; c++)
            {
                var sc = output[0, 4 + c, i];
                if (sc > bestScore) { bestScore = sc; bestCls = c; }
            }
            if (bestScore < 0.35f) continue;

            var cx = output[0, 0, i]; var cy = output[0, 1, i];
            var w = output[0, 2, i]; var hh = output[0, 3, i];
            // обратно к координатам оригинала
            var x1 = (cx - w / 2 - (inputSize - nw) / 2f) / scale;
            var y1 = (cy - hh / 2 - (inputSize - nh) / 2f) / scale;
            var x2 = (cx + w / 2 - (inputSize - nw) / 2f) / scale;
            var y2 = (cy + hh / 2 - (inputSize - nh) / 2f) / scale;
            boxes.Add(new[] { x1, y1, x2, y2 });
            labels.Add(bestCls < _classNames!.Length ? _classNames[bestCls] : $"class_{bestCls}");
            scores.Add(bestScore);
        }

        return (boxes, labels, scores);
    }

    private void DrawBoxes(IReadOnlyList<float[]> boxes, IReadOnlyList<string> labels, IReadOnlyList<float> scores)
    {
        if (Preview.Source is not BitmapImage src) return;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(Preview.Source, new Rect(0, 0, src.PixelWidth, src.PixelHeight));
            var pen = new Pen(new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x30)), 3);
            var textBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xE0, 0x40));
            var bg = new SolidColorBrush(Color.FromArgb(180, 0, 0, 0));
            var ft = new Typeface(new FontFamily("Consolas"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

            for (var i = 0; i < boxes.Count; i++)
            {
                var b = boxes[i];
                var rect = new Rect(b[0], b[1], b[2] - b[0], b[3] - b[1]);
                dc.DrawRectangle(null, pen, rect);
                var label = $"{labels[i]} {scores[i]:0.00}";
                var formatted = new FormattedText(label, CultureInfo.InvariantCulture,
                    System.Windows.FlowDirection.LeftToRight, ft, 18, textBrush, 1.25);
                dc.DrawRectangle(bg, null, new Rect(b[0], b[1] - 22, formatted.Width + 8, 22));
                dc.DrawText(formatted, new Point(b[0] + 4, b[1] - 20));
            }
        }
        var rendered = new RenderTargetBitmap(src.PixelWidth, src.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        rendered.Render(visual);
        rendered.Freeze();
        Preview.Source = rendered;
    }
}
