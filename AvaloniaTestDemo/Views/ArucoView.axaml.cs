using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using OpenCvSharp;
using OpenCvSharp.Aruco;
using OpenCvSharp.AvaloniaExtensions;

namespace AvaloniaTestDemo.Views;

/// <summary>
/// 调用摄像头（默认前置），用 ArUco 检测画面中的标记，并在预览画面上绘制标记轮廓与 ID。
/// </summary>
public partial class ArucoView : UserControl
{
    private static readonly string[] DictionaryNames =
    [
        "4x4 (50)", "4x4 (100)", "5x5 (100)", "6x6 (250)", "ArUco Original", "AprilTag 36h11",
    ];

    private static readonly PredefinedDictionaryType[] DictionaryTypes =
    [
        PredefinedDictionaryType.Dict4X4_50,
        PredefinedDictionaryType.Dict4X4_100,
        PredefinedDictionaryType.Dict5X5_100,
        PredefinedDictionaryType.Dict6X6_250,
        PredefinedDictionaryType.DictArucoOriginal,
        PredefinedDictionaryType.DictAprilTag_36h11,
    ];

    // OpenCV 使用 BGR 顺序：绿色轮廓、红色角点、白色文字。
    private static readonly Scalar OutlineColor = new(0, 255, 0);
    private static readonly Scalar CornerColor = new(0, 0, 255);
    private static readonly Scalar TextColor = new(255, 255, 255);
    private static readonly Scalar TextShadowColor = new(0, 0, 0);

    private CaptureSession? _session;
    private Thread? _workerThread;
    private bool _isInitializing;

    public ArucoView()
    {
        InitializeComponent();
        InitializeControls();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>
    /// 初始化摄像头/字典下拉框。
    /// </summary>
    private void InitializeControls()
    {
        _isInitializing = true;

        DictionaryComboBox.ItemsSource = DictionaryNames;
        DictionaryComboBox.SelectedIndex = 0;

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

        StartCapture();
    }

    private void OnUnloaded(object? sender, RoutedEventArgs e) => StopCapture();

    private void OnToggleClick(object? sender, RoutedEventArgs e)
    {
        if (_session is null)
        {
            StartCapture();
        }
        else
        {
            StopCapture();
        }
    }

    private void OnDictionaryChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        RestartCapture();
    }

    private void OnCameraChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        RestartCapture();
    }

    /// <summary>
    /// 运行中切换字典/摄像头时，重启采集。
    /// </summary>
    private void RestartCapture()
    {
        if (_session is null)
        {
            // 还没启动过：下次启动时自然使用新选择。
            return;
        }

        StopCapture();
        StartCapture();
    }

    /// <summary>
    /// 在后台线程打开摄像头并开始识别；UI 线程不做任何视频/原生资源操作。
    /// </summary>
    private void StartCapture()
    {
        if (_session is not null)
        {
            return;
        }

        var cameraIndex = Math.Max(0, CameraComboBox.SelectedIndex);
        var dictionaryType = GetSelectedDictionary();
        var previousThread = _workerThread;

        var session = new CaptureSession();
        _session = session;

        var thread = new Thread(() =>
        {
            // 上一个会话可能还在释放摄像头，先等它退出。
            previousThread?.Join(2000);
            CaptureLoop(session, cameraIndex, dictionaryType);
        })
        {
            IsBackground = true,
            Name = "ArUcoCapture",
        };

        _workerThread = thread;
        thread.Start();

        PlaceholderText.Text = "正在打开摄像头...";
        PlaceholderText.IsVisible = true;
        UpdateToggleButton();
        SetStatus($"正在打开摄像头 {cameraIndex} ...");
    }

    /// <summary>
    /// 请求停止；资源由采集线程自己释放，避免 UI 线程等待时与帧回调互相阻塞。
    /// </summary>
    private void StopCapture()
    {
        var session = _session;
        if (session is null)
        {
            return;
        }

        _session = null;
        session.Cancellation.Cancel();

        UpdateToggleButton();
        SetStatus("已停止");
    }

    /// <summary>
    /// 采集线程主循环：读帧 → 灰度化 → ArUco 检测 → 绘制轮廓 → 显示。
    /// </summary>
    private void CaptureLoop(CaptureSession session, int cameraIndex, PredefinedDictionaryType dictionaryType)
    {
        var token = session.Cancellation.Token;

        try
        {
            using var capture = OpenCamera(cameraIndex);
            if (capture is null || !capture.IsOpened())
            {
                SetStatus($"无法打开摄像头 {cameraIndex}，请确认设备存在且未被其他程序占用。");
                return;
            }

            // 只缓存最新一帧，降低预览延迟。
            capture.Set(VideoCaptureProperties.BufferSize, 1);

            using var markerDictionary = Cv2.Aruco.GetPredefinedDictionary(dictionaryType);
            var detectorParameters = new DetectorParameters
            {
                // 亚像素角点细化可以让轮廓更贴合标记边缘。
                CornerRefinementMethod = CornerRefineMethod.Subpix,
            };
            using var detector = new ArucoDetector(markerDictionary, detectorParameters, new RefineParameters());

            using var frame = new Mat();
            using var gray = new Mat();

            var stopwatch = Stopwatch.StartNew();
            var frameCounter = 0;
            var fps = 0d;
            var failedReads = 0;
            var firstFrameReported = false;

            while (!token.IsCancellationRequested)
            {
                if (!capture.Read(frame) || frame.Empty())
                {
                    if (++failedReads > 100)
                    {
                        SetStatus("摄像头读取失败，已停止。");
                        return;
                    }

                    Thread.Sleep(10);
                    continue;
                }

                failedReads = 0;

                if (!firstFrameReported)
                {
                    firstFrameReported = true;
                    SetStatus($"摄像头 {cameraIndex} 已打开，正在识别 ArUco 标记...");
                }

                // ArUco 检测在灰度图上进行。
                Cv2.CvtColor(frame, gray, ColorConversionCodes.BGR2GRAY);
                detector.DetectMarkers(gray, out var corners, out var ids, out _);

                // 在彩色画面上绘制检测到的标记轮廓与 ID。
                DrawMarkers(frame, corners, ids);
                DrawHud(frame, fps, ids?.Length ?? 0);

                frameCounter++;
                if (stopwatch.Elapsed.TotalSeconds >= 1d)
                {
                    fps = frameCounter / stopwatch.Elapsed.TotalSeconds;
                    frameCounter = 0;
                    stopwatch.Restart();
                }

                ShowFrame(frame);
            }
        }
        catch (ObjectDisposedException)
        {
            // 视图/资源已经释放，正常退出。
        }
        catch (Exception ex)
        {
            SetStatus("识别线程异常：" + ex.Message);
        }
        finally
        {
            session.Cancellation.Dispose();
            Dispatcher.UIThread.Post(() => OnCaptureFinished(session));
        }
    }

    /// <summary>
    /// 打开摄像头。部分摄像头（尤其是笔记本/Windows Hello 摄像头）在 MSMF 后端下能打开却读不到帧，
    /// 因此依次尝试 ANY / DSHOW / MSMF，直到真正能读到一帧为止。
    /// </summary>
    private static VideoCapture? OpenCamera(int cameraIndex)
    {
        foreach (var api in new[] { VideoCaptureAPIs.ANY, VideoCaptureAPIs.DSHOW, VideoCaptureAPIs.MSMF })
        {
            var capture = new VideoCapture();
            try
            {
                if (!capture.Open(cameraIndex, api))
                {
                    capture.Dispose();
                    continue;
                }

                using var probeFrame = new Mat();
                for (var attempt = 0; attempt < 10; attempt++)
                {
                    if (capture.Read(probeFrame) && !probeFrame.Empty())
                    {
                        return capture;
                    }

                    Thread.Sleep(20);
                }
            }
            catch
            {
                // 该后端不可用，尝试下一个。
            }

            capture.Dispose();
        }

        return null;
    }

    /// <summary>
    /// 绘制每个 ArUco 标记的轮廓、角点和 ID。
    /// </summary>
    private static void DrawMarkers(Mat frame, Point2f[][]? corners, int[]? ids)
    {
        if (corners is null)
        {
            return;
        }

        for (var i = 0; i < corners.Length; i++)
        {
            var markerCorners = corners[i];
            if (markerCorners is null || markerCorners.Length == 0)
            {
                continue;
            }

            var contour = markerCorners.Select(point => (Point)point).ToArray();

            // 标记外轮廓。
            Cv2.Polylines(frame, [contour], true, OutlineColor, 3, LineTypes.AntiAlias);

            // 四个角点。
            foreach (var point in contour)
            {
                Cv2.Circle(frame, point, 5, CornerColor, -1, LineTypes.AntiAlias);
            }

            // ID 标注（先画黑色描边再画白字，保证在浅色背景上也清晰）。
            var label = ids is not null && i < ids.Length ? $"ID {ids[i]}" : "Marker";
            var labelOrigin = new Point(contour.Min(point => point.X), Math.Max(20, contour.Min(point => point.Y) - 12));
            Cv2.PutText(frame, label, labelOrigin, HersheyFonts.HersheySimplex, 0.7, TextShadowColor, 4, LineTypes.AntiAlias);
            Cv2.PutText(frame, label, labelOrigin, HersheyFonts.HersheySimplex, 0.7, TextColor, 1, LineTypes.AntiAlias);
        }
    }

    /// <summary>
    /// 左上角显示帧率与识别到的标记数量。
    /// </summary>
    private static void DrawHud(Mat frame, double fps, int markerCount)
    {
        var text = $"FPS {fps,4:0.0}   ArUco {markerCount}";
        var origin = new Point(12, 32);
        Cv2.PutText(frame, text, origin, HersheyFonts.HersheySimplex, 0.7, TextShadowColor, 4, LineTypes.AntiAlias);
        Cv2.PutText(frame, text, origin, HersheyFonts.HersheySimplex, 0.7, TextColor, 1, LineTypes.AntiAlias);
    }

    /// <summary>
    /// 把当前帧显示到 Image 上。WriteableBitmap 必须在 UI 线程创建。
    /// </summary>
    private void ShowFrame(Mat frame)
    {
        try
        {
            Dispatcher.UIThread.Invoke(() =>
            {
                FrameImage.Source = frame.ToWriteableBitmap();
                PlaceholderText.IsVisible = false;
            });
        }
        catch (ObjectDisposedException)
        {
            // 应用正在关闭。
        }
    }

    private void OnCaptureFinished(CaptureSession session)
    {
        if (!ReferenceEquals(_session, session))
        {
            // 已经被新的会话取代。
            return;
        }

        _session = null;
        UpdateToggleButton();

        if (PlaceholderText.IsVisible)
        {
            PlaceholderText.Text = "没有可用的摄像头画面";
        }
    }

    private PredefinedDictionaryType GetSelectedDictionary()
    {
        var index = DictionaryComboBox.SelectedIndex;
        return index >= 0 && index < DictionaryTypes.Length
            ? DictionaryTypes[index]
            : PredefinedDictionaryType.Dict4X4_50;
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

    /// <summary>
    /// 一次摄像头采集会话。
    /// </summary>
    private sealed class CaptureSession
    {
        public CancellationTokenSource Cancellation { get; } = new();
    }
}
