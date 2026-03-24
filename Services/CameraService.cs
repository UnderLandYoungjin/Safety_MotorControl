using System;
using System.Threading;
using System.Threading.Tasks;
using OpenCvSharp;

namespace Safety_MotorControl.Services
{
    public class CameraService : IDisposable
    {
        private VideoCapture? _capture;
        private CancellationTokenSource? _cts;
        private Task? _captureTask;
        private bool _disposed;

        public bool IsRunning => _capture?.IsOpened() == true && _captureTask != null;
        public int FrameWidth { get; private set; }
        public int FrameHeight { get; private set; }

        public event Action<Mat>? FrameCaptured;
        public event Action<string>? LogReceived;

        public bool Start(int cameraIndex = 0, int width = 640, int height = 480)
        {
            try
            {
                Stop();
                _capture = new VideoCapture(cameraIndex);
                if (!_capture.IsOpened())
                {
                    Log($"[CAM] Camera {cameraIndex} open failed");
                    _capture.Dispose();
                    _capture = null;
                    return false;
                }

                _capture.Set(VideoCaptureProperties.FrameWidth, width);
                _capture.Set(VideoCaptureProperties.FrameHeight, height);
                _capture.Set(VideoCaptureProperties.Fps, 30);

                FrameWidth = (int)_capture.Get(VideoCaptureProperties.FrameWidth);
                FrameHeight = (int)_capture.Get(VideoCaptureProperties.FrameHeight);

                Log($"[CAM] Camera {cameraIndex} opened ({FrameWidth}x{FrameHeight})");

                _cts = new CancellationTokenSource();
                _captureTask = Task.Run(() => CaptureLoop(_cts.Token));
                return true;
            }
            catch (Exception ex)
            {
                Log($"[CAM] Start failed: {ex.Message}");
                return false;
            }
        }

        private void CaptureLoop(CancellationToken token)
        {
            using var frame = new Mat();
            while (!token.IsCancellationRequested)
            {
                try
                {
                    if (_capture == null || !_capture.IsOpened()) break;
                    if (!_capture.Read(frame) || frame.Empty())
                    {
                        Thread.Sleep(10);
                        continue;
                    }
                    var cloned = frame.Clone();
                    FrameCaptured?.Invoke(cloned);
                    Thread.Sleep(30);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    Log($"[CAM] Capture error: {ex.Message}");
                    Thread.Sleep(100);
                }
            }
        }

        public void Stop()
        {
            _cts?.Cancel();
            try { _captureTask?.Wait(2000); } catch { }
            _cts?.Dispose(); _cts = null;
            _captureTask = null;
            if (_capture?.IsOpened() == true)
            {
                _capture.Release();
                Log("[CAM] Camera stopped");
            }
            _capture?.Dispose(); _capture = null;
        }

        private void Log(string msg) =>
            LogReceived?.Invoke($"[{DateTime.Now:HH:mm:ss.fff}] {msg}");

        public void Dispose()
        {
            if (!_disposed) { Stop(); _disposed = true; }
            GC.SuppressFinalize(this);
        }
    }
}