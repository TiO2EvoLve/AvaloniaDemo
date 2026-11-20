using System;
using Avalonia.Controls;
using Avalonia.Threading;
using OpenCvSharp;
using OpenCvSharp.AvaloniaExtensions;

namespace AvaloniaTestDemo.Common;

/// <summary>
/// 摄像头预览辅助。
/// </summary>
internal static class CameraPreview
{
    /// <summary>
    /// 把 OpenCV 帧显示到 Avalonia <see cref="Image"/> 上。WriteableBitmap 必须在 UI 线程创建。
    /// </summary>
    /// <param name="image">预览控件。</param>
    /// <param name="placeholder">首次出帧后需要隐藏的占位文本，可为 null。</param>
    /// <param name="frame">当前帧。</param>
    public static void Show(Image image, Control? placeholder, Mat frame)
    {
        try
        {
            Dispatcher.UIThread.Invoke(() =>
            {
                image.Source = frame.ToWriteableBitmap();
                if (placeholder is not null)
                {
                    placeholder.IsVisible = false;
                }
            });
        }
        catch (ObjectDisposedException)
        {
            // 应用正在关闭。
        }
    }
}
