using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;
using OpenCvSharp.Dnn;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Safety_MotorControl.Services
{
    public class YoloDetectionService : IDisposable
    {
        private InferenceSession? _session;
        private bool _disposed;
        private bool _isGpu;

        private const int InputSize = 640;
        private const int PersonClassId = 0;
        private const int NumClasses = 80;

        public bool IsLoaded => _session != null;
        public bool IsGpuMode => _isGpu;
        public float ConfidenceThreshold { get; set; } = 0.45f;
        public float NmsThreshold { get; set; } = 0.45f;

        public event Action<string>? LogReceived;

        public bool LoadModel(string modelPath)
        {
            try
            {
                _session?.Dispose();
                _session = null;
                _isGpu = false;

                try
                {
                    var gpuOptions = new SessionOptions();
                    gpuOptions.GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL;
                    gpuOptions.AppendExecutionProvider_CUDA(0);
                    _session = new InferenceSession(modelPath, gpuOptions);
                    _isGpu = true;
                    Log($"[YOLO] Model loaded (GPU CUDA): {System.IO.Path.GetFileName(modelPath)}");
                    return true;
                }
                catch (Exception gpuEx)
                {
                    Log($"[YOLO] GPU failed -> CPU fallback: {gpuEx.Message}");
                    _session?.Dispose();
                    _session = null;
                }

                var cpuOptions = new SessionOptions();
                cpuOptions.GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL;
                _session = new InferenceSession(modelPath, cpuOptions);
                _isGpu = false;
                Log($"[YOLO] Model loaded (CPU): {System.IO.Path.GetFileName(modelPath)}");
                return true;
            }
            catch (Exception ex)
            {
                Log($"[YOLO] Model load failed: {ex.Message}");
                _session = null;
                return false;
            }
        }

        public List<DetectionResult> DetectPersons(Mat frame)
        {
            var results = new List<DetectionResult>();
            if (_session == null || frame.Empty()) return results;

            try
            {
                int origW = frame.Width;
                int origH = frame.Height;

                float ratioW = (float)InputSize / origW;
                float ratioH = (float)InputSize / origH;
                float ratio = Math.Min(ratioW, ratioH);

                int newW = (int)(origW * ratio);
                int newH = (int)(origH * ratio);
                int padX = (InputSize - newW) / 2;
                int padY = (InputSize - newH) / 2;

                using var resized = new Mat();
                Cv2.Resize(frame, resized, new Size(newW, newH));

                using var padded = new Mat(InputSize, InputSize, MatType.CV_8UC3,
                    new Scalar(114, 114, 114));
                resized.CopyTo(padded[new Rect(padX, padY, newW, newH)]);

                var inputTensor = new DenseTensor<float>(new[] { 1, 3, InputSize, InputSize });

                unsafe
                {
                    byte* ptr = (byte*)padded.Data;
                    for (int y = 0; y < InputSize; y++)
                    {
                        for (int x = 0; x < InputSize; x++)
                        {
                            int idx = (y * InputSize + x) * 3;
                            inputTensor[0, 2, y, x] = ptr[idx + 0] / 255f;
                            inputTensor[0, 1, y, x] = ptr[idx + 1] / 255f;
                            inputTensor[0, 0, y, x] = ptr[idx + 2] / 255f;
                        }
                    }
                }

                var inputName = _session.InputNames[0];
                var inputs = new List<NamedOnnxValue>
                {
                    NamedOnnxValue.CreateFromTensor(inputName, inputTensor)
                };

                using var outputResults = _session.Run(inputs);
                var outputTensor = outputResults.First().AsTensor<float>();

                int numDetections = outputTensor.Dimensions[2];

                var boxes = new List<Rect2d>();
                var confidences = new List<float>();

                for (int i = 0; i < numDetections; i++)
                {
                    float maxConf = 0f;
                    int maxClassId = 0;
                    for (int c = 0; c < NumClasses; c++)
                    {
                        float conf = outputTensor[0, 4 + c, i];
                        if (conf > maxConf)
                        {
                            maxConf = conf;
                            maxClassId = c;
                        }
                    }

                    if (maxClassId != PersonClassId || maxConf < ConfidenceThreshold)
                        continue;

                    float cx = outputTensor[0, 0, i];
                    float cy = outputTensor[0, 1, i];
                    float bw = outputTensor[0, 2, i];
                    float bh = outputTensor[0, 3, i];

                    double x1 = (cx - bw / 2 - padX) / ratio;
                    double y1 = (cy - bh / 2 - padY) / ratio;
                    double x2 = (cx + bw / 2 - padX) / ratio;
                    double y2 = (cy + bh / 2 - padY) / ratio;

                    x1 = Math.Clamp(x1, 0, origW);
                    y1 = Math.Clamp(y1, 0, origH);
                    x2 = Math.Clamp(x2, 0, origW);
                    y2 = Math.Clamp(y2, 0, origH);

                    boxes.Add(new Rect2d(x1, y1, x2 - x1, y2 - y1));
                    confidences.Add(maxConf);
                }

                if (boxes.Count > 0)
                {
                    var rectBoxes = boxes.Select(b =>
                        new Rect((int)b.X, (int)b.Y, (int)b.Width, (int)b.Height)).ToArray();

                    CvDnn.NMSBoxes(rectBoxes, confidences.ToArray(),
                        ConfidenceThreshold, NmsThreshold, out int[] indices);

                    foreach (int idx in indices)
                    {
                        results.Add(new DetectionResult
                        {
                            BoundingBox = rectBoxes[idx],
                            Confidence = confidences[idx],
                            ClassName = "person"
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                Log($"[YOLO] Detection error: {ex.Message}");
            }

            return results;
        }

        public static void DrawDetections(Mat frame, List<DetectionResult> detections,
            bool safetyStopActive)
        {
            var color = safetyStopActive
                ? new Scalar(0, 0, 255)
                : new Scalar(0, 255, 0);

            foreach (var det in detections)
            {
                Cv2.Rectangle(frame, det.BoundingBox, color, 2);
                string label = $"PERSON {det.Confidence:P0}";
                var textSize = Cv2.GetTextSize(label, HersheyFonts.HersheySimplex, 0.6, 2, out int baseline);
                var textOrg = new Point(det.BoundingBox.X,
                    Math.Max(det.BoundingBox.Y - 6, textSize.Height + 4));
                Cv2.PutText(frame, label, textOrg,
                    HersheyFonts.HersheySimplex, 0.6, color, 2);
            }

            if (safetyStopActive && detections.Count > 0)
            {
                string warning = "!! SAFETY STOP !!";
                var wSize = Cv2.GetTextSize(warning, HersheyFonts.HersheySimplex, 1.2, 3, out _);
                int wx = (frame.Width - wSize.Width) / 2;
                int wy = 40;
                Cv2.PutText(frame, warning, new Point(wx, wy),
                    HersheyFonts.HersheySimplex, 1.2, new Scalar(0, 0, 255), 3);
            }
        }

        private void Log(string msg) =>
            LogReceived?.Invoke($"[{DateTime.Now:HH:mm:ss.fff}] {msg}");

        public void Dispose()
        {
            if (!_disposed)
            {
                _session?.Dispose();
                _session = null;
                _disposed = true;
            }
            GC.SuppressFinalize(this);
        }
    }

    public class DetectionResult
    {
        public Rect BoundingBox { get; set; }
        public float Confidence { get; set; }
        public string ClassName { get; set; } = string.Empty;
    }
}