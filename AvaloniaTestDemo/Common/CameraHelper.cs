using System;
using System.Threading;
using OpenCvSharp;

namespace AvaloniaTestDemo.Common;

/// <summary>
/// 摄像头打开辅助。
/// </summary>
internal static class CameraHelper
{
    /// <summary>
    /// 打开摄像头。部分摄像头（尤其是笔记本/Windows Hello 摄像头）在 MSMF 后端下能打开却读不到帧，
    /// 因此依次尝试 ANY / DSHOW / MSMF，直到真正能读到一帧为止。
    /// </summary>
    /// <param name="cameraIndex">摄像头序号，0 通常是前置摄像头。</param>
    /// <returns>已就绪的 <see cref="VideoCapture"/>；全部后端都失败时返回 null。</returns>
    public static VideoCapture? Open(int cameraIndex)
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
}
