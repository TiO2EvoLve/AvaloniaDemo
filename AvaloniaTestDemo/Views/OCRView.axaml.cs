using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using AvaloniaTestDemo.Common;
using OpenCvSharp;
using Tesseract;

namespace AvaloniaTestDemo.Views;

/// <summary>
/// 打开前置摄像头，用 Tesseract OCR 识别画面中带数字的物体，并把识别到的数字显示到界面上。
/// </summary>
public partial class OCRView : UserControl
{
    private static readonly Regex DigitRun = new(@"\d+", RegexOptions.Compiled);

    // 送给 OCR 的帧间隔，以及送识别前缩放到的目标宽度（避免高分辨率摄像头拖慢识别）。
    private const int OcrFrameIntervalMs = 400;
    private const double OcrTargetWidth = 1600;

    private static readonly Scalar BoxColor = new(0, 170, 255);
    private static readonly Scalar TextColor = new(255, 255, 255);
    private static readonly Scalar TextShadowColor = new(0, 0, 0);

    private OcrSession? _session;
    private Thread? _lastCaptureThread;
    private Thread? _lastOcrThread;
    private bool _isInitializing;

    public OCRView()
    {
        InitializeComponent();
        InitializeControls();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void InitializeControls()
    {
        _isInitializing = true;

        CameraComboBox.ItemsSource = Enumerable.Range(0, 4).Select(index => $"摄像头 {index}").ToArray();
        CameraComboBox.SelectedIndex = 0;

        _isInitializing = false;
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        // 设计器里不启动摄像头。
        if (Design.IsDesignMode)
        {
            return;
        }

        StartOcr();
    }

    private void OnUnloaded(object? sender, RoutedEventArgs e) => StopOcr();

    private void OnToggleClick(object? sender, RoutedEventArgs e)
    {
        if (_session is null)
        {
            StartOcr();
        }
        else
        {
            StopOcr();
        }
    }

    private void OnCameraChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || _session is null)
        {
            return;
        }

        StopOcr();
        StartOcr();
    }

    /// <summary>
    /// 启动摄像头预览线程和 OCR 识别线程。
    /// </summary>
    private void StartOcr()
    {
        if (_session is not null)
        {
            return;
        }

        var cameraIndex = Math.Max(0, CameraComboBox.SelectedIndex);
        var session = new OcrSession();
        _session = session;

        var previousCapture = _lastCaptureThread;
        var previousOcr = _lastOcrThread;

        var captureThread = new Thread(() =>
        {
            // 上一个会话可能还在释放摄像头，先等它退出。
            previousCapture?.Join(2000);
            CaptureLoop(session, cameraIndex);
        })
        {
            IsBackground = true,
            Name = "OcrCapture",
        };

        var ocrThread = new Thread(() =>
        {
            // 避免两个 Tesseract 引擎同时存在。
            previousOcr?.Join(2000);
            OcrLoop(session);
        })
        {
            IsBackground = true,
            Name = "OcrWorker",
        };

        _lastCaptureThread = captureThread;
        _lastOcrThread = ocrThread;

        captureThread.Start();
        ocrThread.Start();

        PlaceholderText.Text = "正在打开摄像头...";
        PlaceholderText.IsVisible = true;
        UpdateToggleButton();
        SetStatus($"正在打开摄像头 {cameraIndex} ...");
    }

    /// <summary>
    /// 请求停止；线程自己释放资源，UI 线程不做任何等待，避免与帧回调互相阻塞。
    /// </summary>
    private void StopOcr(string message = "已停止")
    {
        var session = _session;
        if (session is null)
        {
            return;
        }

        _session = null;
        session.Cancellation.Cancel();

        UpdateToggleButton();
        SetStatus(message);
    }

    /// <summary>
    /// 采集线程：读帧 → 保存最新帧给 OCR → 绘制最近一次识别结果 → 显示预览。
    /// </summary>
    private void CaptureLoop(OcrSession session, int cameraIndex)
    {
        var token = session.Cancellation.Token;

        try
        {
            using var capture = CameraHelper.Open(cameraIndex);
            if (capture is null || !capture.IsOpened())
            {
                RequestStop(session, $"无法打开摄像头 {cameraIndex}，请确认设备存在且未被其他程序占用。");
                return;
            }

            capture.Set(VideoCaptureProperties.BufferSize, 1);

            using var frame = new Mat();
            var snapshotWatch = Stopwatch.StartNew();
            var failedReads = 0;
            var firstFrameReported = false;

            while (!token.IsCancellationRequested)
            {
                if (!capture.Read(frame) || frame.Empty())
                {
                    if (++failedReads > 100)
                    {
                        RequestStop(session, "摄像头读取失败，已停止。");
                        return;
                    }

                    Thread.Sleep(10);
                    continue;
                }

                failedReads = 0;

                if (!firstFrameReported)
                {
                    firstFrameReported = true;
                    SetStatus($"摄像头 {cameraIndex} 已打开，正在识别数字...");
                }

                // 只把最新一帧交给 OCR，识别慢时自动丢帧，不会积压。
                if (snapshotWatch.ElapsedMilliseconds >= OcrFrameIntervalMs)
                {
                    snapshotWatch.Restart();
                    var snapshot = frame.Clone();
                    lock (session.Sync)
                    {
                        session.PendingFrame?.Dispose();
                        session.PendingFrame = snapshot;
                    }
                }

                OcrResult? latest;
                lock (session.Sync)
                {
                    latest = session.Latest;
                }

                DrawBoxes(frame, latest);
                CameraPreview.Show(FrameImage, PlaceholderText, frame);
            }
        }
        catch (ObjectDisposedException)
        {
            // 视图/资源已经释放，正常退出。
        }
        catch (Exception ex)
        {
            RequestStop(session, "预览线程异常：" + ex.Message);
        }
    }

    /// <summary>
    /// OCR 线程：初始化 Tesseract 引擎，持续识别最新一帧并更新结果。
    /// </summary>
    private void OcrLoop(OcrSession session)
    {
        var token = session.Cancellation.Token;
        TesseractEngine? engine = null;

        try
        {
            engine = CreateEngine();
            // 数字通常散落在物体各处，用稀疏文本模式更合适。
            engine.DefaultPageSegMode = PageSegMode.SparseText;

            while (!token.IsCancellationRequested)
            {
                Mat? frame;
                lock (session.Sync)
                {
                    frame = session.PendingFrame;
                    session.PendingFrame = null;
                }

                if (frame is null)
                {
                    Thread.Sleep(50);
                    continue;
                }

                try
                {
                    var result = Recognize(engine, frame);
                    lock (session.Sync)
                    {
                        session.Latest = result;
                    }

                    Dispatcher.UIThread.Post(() => UpdateResultUi(session, result));
                }
                catch (Exception ex)
                {
                    SetStatus("OCR 识别失败：" + ex.Message);
                }
                finally
                {
                    frame.Dispose();
                }
            }
        }
        catch (Exception ex)
        {
            SetStatus("OCR 初始化失败：" + ex.Message);
        }
        finally
        {
            engine?.Dispose();

            lock (session.Sync)
            {
                session.PendingFrame?.Dispose();
                session.PendingFrame = null;
            }

            Dispatcher.UIThread.Post(() => OnSessionFinished(session));
        }
    }

    /// <summary>
    /// 创建 Tesseract 引擎（英文语言包由 Tesseract.Data.English 包复制到输出目录的 tessdata 下）。
    /// </summary>
    private static TesseractEngine CreateEngine()
    {
        var tessdata = Path.Combine(AppContext.BaseDirectory, "tessdata");
        var languageFile = Path.Combine(tessdata, "eng.traineddata");
        if (!File.Exists(languageFile))
        {
            throw new FileNotFoundException($"找不到 Tesseract 语言数据：{languageFile}");
        }

        var engine = new TesseractEngine(tessdata, "eng", EngineMode.LstmOnly);
        engine.SetVariable("user_defined_dpi", "300");
        engine.SetVariable("preserve_interword_spaces", "1");
        return engine;
    }

    /// <summary>
    /// 对一帧做 OCR，提取数字和包围盒。
    /// </summary>
    private static OcrResult Recognize(TesseractEngine engine, Mat frame)
    {
        var stopwatch = Stopwatch.StartNew();

        using var prepared = PrepareForOcr(frame, out var scale);
        using var pix = Pix.LoadFromMemory(prepared.ToBytes(".png"));
        using var page = engine.Process(pix);

        var boxes = new List<OcrBox>();
        var numbers = new List<string>();
        var words = new List<string>();

        using var iterator = page.GetIterator();
        iterator.Begin();
        do
        {
            var word = iterator.GetText(PageIteratorLevel.Word)?.Trim();
            if (string.IsNullOrEmpty(word))
            {
                continue;
            }

            words.Add(word);

            var matches = DigitRun.Matches(word);
            if (matches.Count == 0)
            {
                continue;
            }

            foreach (Match match in matches)
            {
                numbers.Add(match.Value);
            }

            if (!iterator.TryGetBoundingBox(PageIteratorLevel.Word, out var rect))
            {
                continue;
            }

            var bounds = new OpenCvSharp.Rect(
                (int)Math.Round(rect.X1 / scale),
                (int)Math.Round(rect.Y1 / scale),
                (int)Math.Round((rect.X2 - rect.X1) / scale),
                (int)Math.Round((rect.Y2 - rect.Y1) / scale));

            boxes.Add(new OcrBox(bounds, string.Join(" ", matches.Select(match => match.Value))));
        }
        while (iterator.Next(PageIteratorLevel.Word));

        stopwatch.Stop();

        return new OcrResult(
            Digits: string.Join("   ", numbers.Distinct()),
            RawText: string.Join(" ", words),
            Confidence: page.GetMeanConfidence(),
            ElapsedMilliseconds: stopwatch.ElapsedMilliseconds,
            Boxes: boxes);
    }

    /// <summary>
    /// OCR 前的预处理：灰度化、深底浅字反相、按宽度放大。
    /// </summary>
    private static Mat PrepareForOcr(Mat frame, out double scale)
    {
        var gray = new Mat();
        Cv2.CvtColor(frame, gray, ColorConversionCodes.BGR2GRAY);

        // Tesseract 对“深字浅底”最稳定，整体偏暗时先反相（例如 LED 数字、深色瓶身）。
        if (Cv2.Mean(gray).Val0 < 100)
        {
            Cv2.BitwiseNot(gray, gray);
        }

        // 小字放大后再识别能明显提高准确率，同时限制最大宽度避免 OCR 过慢。
        scale = Math.Clamp(OcrTargetWidth / frame.Width, 1d, 2d);
        if (Math.Abs(scale - 1d) < 0.01)
        {
            return gray;
        }

        var resized = new Mat();
        Cv2.Resize(gray, resized, new Size(0, 0), scale, scale, InterpolationFlags.Cubic);
        gray.Dispose();
        return resized;
    }

    /// <summary>
    /// 在预览画面上框出识别到数字的区域。
    /// </summary>
    private static void DrawBoxes(Mat frame, OcrResult? result)
    {
        if (result is null)
        {
            return;
        }

        foreach (var box in result.Boxes)
        {
            var rect = box.Bounds;

            // 裁剪到画面内，避免 OCR 坐标越界时绘制异常。
            var left = Math.Max(0, rect.X);
            var top = Math.Max(0, rect.Y);
            var right = Math.Min(frame.Width, rect.X + rect.Width);
            var bottom = Math.Min(frame.Height, rect.Y + rect.Height);

            if (right <= left || bottom <= top)
            {
                continue;
            }

            var clamped = new OpenCvSharp.Rect(left, top, right - left, bottom - top);
            Cv2.Rectangle(frame, clamped, BoxColor, 2, LineTypes.AntiAlias);

            var origin = new Point(clamped.X, Math.Max(18, clamped.Y - 6));
            Cv2.PutText(frame, box.Digits, origin, HersheyFonts.HersheySimplex, 0.7, TextShadowColor, 4, LineTypes.AntiAlias);
            Cv2.PutText(frame, box.Digits, origin, HersheyFonts.HersheySimplex, 0.7, TextColor, 1, LineTypes.AntiAlias);
        }
    }

    private void UpdateResultUi(OcrSession session, OcrResult result)
    {
        if (!ReferenceEquals(_session, session))
        {
            return;
        }

        DigitsText.Text = string.IsNullOrEmpty(result.Digits) ? "未识别到数字" : result.Digits;
        RawText.Text = string.IsNullOrEmpty(result.RawText) ? "（画面中未识别到文字）" : result.RawText;
        InfoText.Text = $"置信度 {result.Confidence:0%} · 识别耗时 {result.ElapsedMilliseconds} ms";
    }

    private void OnSessionFinished(OcrSession session)
    {
        if (!ReferenceEquals(_session, session))
        {
            return;
        }

        _session = null;
        UpdateToggleButton();

        if (PlaceholderText.IsVisible)
        {
            PlaceholderText.Text = "没有可用的摄像头画面";
        }
    }

    /// <summary>
    /// 工作线程发现无法继续时，回到 UI 线程结束会话。
    /// </summary>
    private void RequestStop(OcrSession session, string message)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(_session, session))
            {
                return;
            }

            _session = null;
            session.Cancellation.Cancel();

            UpdateToggleButton();
            SetStatus(message);
        });
    }

    private void UpdateToggleButton() => ToggleButton.Content = _session is null ? "开始" : "停止";

    private void SetStatus(string message)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            StatusText.Text = message;
        }
        else
        {
            Dispatcher.UIThread.Post(() => StatusText.Text = message);
        }
    }

    private sealed record OcrResult(
        string Digits,
        string RawText,
        float Confidence,
        long ElapsedMilliseconds,
        IReadOnlyList<OcrBox> Boxes);

    private sealed record OcrBox(OpenCvSharp.Rect Bounds, string Digits);

    /// <summary>
    /// 一次摄像头 + OCR 会话，线程间共享的数据都放在这里。
    /// </summary>
    private sealed class OcrSession
    {
        public object Sync { get; } = new();

        public CancellationTokenSource Cancellation { get; } = new();

        /// <summary>等待 OCR 处理的帧（始终只保留最新一帧）。</summary>
        public Mat? PendingFrame { get; set; }

        /// <summary>最近一次 OCR 结果，供预览线程绘制。</summary>
        public OcrResult? Latest { get; set; }
    }
}
