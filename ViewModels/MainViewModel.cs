using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using OpenCvSharp;
using OpenCvSharp.WpfExtensions;
using Safety_MotorControl.Models;
using Safety_MotorControl.Services;

namespace Safety_MotorControl.ViewModels
{
    public class MainViewModel : INotifyPropertyChanged, IDisposable
    {
        private readonly ModbusRtuService _modbus;
        private readonly DispatcherTimer _monitorTimer;
        private readonly CameraService _camera;
        private readonly YoloDetectionService _yolo;
        private bool _safetyStopSent;
        private DateTime _lastDetectionTime = DateTime.MinValue;
        private bool _disposed;
        private const double SafetyClearSeconds = 2.0;

        public MainViewModel()
        {
            _modbus = new ModbusRtuService();
            _modbus.LogReceived += OnLogReceived;

            _monitorTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(500)
            };
            _monitorTimer.Tick += MonitorTimer_Tick;

            _camera = new CameraService();
            _camera.LogReceived += OnLogReceived;
            _camera.FrameCaptured += OnFrameCaptured;

            _yolo = new YoloDetectionService();
            _yolo.LogReceived += OnLogReceived;

            ConnectCommand = new RelayCommand(ExecuteConnect, () => !IsConnected);
            DisconnectCommand = new RelayCommand(ExecuteDisconnect, () => IsConnected);
            RunForwardCommand = new RelayCommand(ExecuteRunForward, () => IsConnected && !SafetyStopActive);
            RunReverseCommand = new RelayCommand(ExecuteRunReverse, () => IsConnected && !SafetyStopActive);
            StopCommand = new RelayCommand(ExecuteStop, () => IsConnected);
            SetFrequencyCommand = new RelayCommand(ExecuteSetFrequency, () => IsConnected);
            ClearLogCommand = new RelayCommand(() => LogMessages.Clear());

            StartCameraCommand = new RelayCommand(ExecuteStartCamera, () => !IsCameraRunning);
            StopCameraCommand = new RelayCommand(ExecuteStopCamera, () => IsCameraRunning);
            LoadModelCommand = new RelayCommand(ExecuteLoadModel);

            RefreshPorts();
            SelectedBaudRate = 9600;
            SlaveId = 1;
            TargetFrequency = 30.0;
            DetectionEnabled = true;
            ConfidenceThreshold = 0.45;
            CameraIndex = 0;
            ModelPath = "yolov8n.onnx";
        }

        #region Connection Properties

        private string[] _availablePorts = Array.Empty<string>();
        public string[] AvailablePorts
        {
            get => _availablePorts;
            set => SetField(ref _availablePorts, value);
        }

        private string? _selectedPort;
        public string? SelectedPort
        {
            get => _selectedPort;
            set => SetField(ref _selectedPort, value);
        }

        private int _selectedBaudRate;
        public int SelectedBaudRate
        {
            get => _selectedBaudRate;
            set => SetField(ref _selectedBaudRate, value);
        }

        public int[] BaudRates { get; } = { 4800, 9600, 19200, 38400, 115200 };

        private byte _slaveId;
        public byte SlaveId
        {
            get => _slaveId;
            set => SetField(ref _slaveId, value);
        }

        private bool _isConnected;
        public bool IsConnected
        {
            get => _isConnected;
            set
            {
                if (SetField(ref _isConnected, value))
                    OnPropertyChanged(nameof(ConnectionStatusText));
            }
        }

        public string ConnectionStatusText => IsConnected ? "ONLINE" : "OFFLINE";

        #endregion

        #region Monitor Properties

        private double _outputFrequency;
        public double OutputFrequency
        {
            get => _outputFrequency;
            set => SetField(ref _outputFrequency, value);
        }

        private double _outputCurrent;
        public double OutputCurrent
        {
            get => _outputCurrent;
            set => SetField(ref _outputCurrent, value);
        }

        private double _targetFrequency;
        public double TargetFrequency
        {
            get => _targetFrequency;
            set => SetField(ref _targetFrequency, Math.Clamp(value, 0.0, 60.0));
        }

        private InverterState _currentState = InverterState.Disconnected;
        public InverterState CurrentState
        {
            get => _currentState;
            set
            {
                if (SetField(ref _currentState, value))
                {
                    OnPropertyChanged(nameof(StateDisplayText));
                    OnPropertyChanged(nameof(IsRunning));
                }
            }
        }

        public string StateDisplayText => CurrentState switch
        {
            InverterState.Disconnected => "OFFLINE",
            InverterState.Stopped => "STOP",
            InverterState.RunningForward => "FWD",
            InverterState.RunningReverse => "REV",
            InverterState.Error => "ERROR",
            _ => "UNKNOWN"
        };

        public bool IsRunning =>
            CurrentState is InverterState.RunningForward or InverterState.RunningReverse;

        #endregion

        #region Camera + YOLO Properties

        private ImageSource? _cameraFrame;
        public ImageSource? CameraFrame
        {
            get => _cameraFrame;
            set => SetField(ref _cameraFrame, value);
        }

        private bool _isCameraRunning;
        public bool IsCameraRunning
        {
            get => _isCameraRunning;
            set => SetField(ref _isCameraRunning, value);
        }

        private bool _isModelLoaded;
        public bool IsModelLoaded
        {
            get => _isModelLoaded;
            set
            {
                if (SetField(ref _isModelLoaded, value))
                    OnPropertyChanged(nameof(GpuModeText));
            }
        }

        public string GpuModeText => IsModelLoaded
            ? (_yolo.IsGpuMode ? "GPU (CUDA)" : "CPU")
            : "NOT LOADED";

        private bool _detectionEnabled;
        public bool DetectionEnabled
        {
            get => _detectionEnabled;
            set => SetField(ref _detectionEnabled, value);
        }

        private bool _safetyStopActive;
        public bool SafetyStopActive
        {
            get => _safetyStopActive;
            set
            {
                if (SetField(ref _safetyStopActive, value))
                    OnPropertyChanged(nameof(SafetyStatusText));
            }
        }

        public string SafetyStatusText => SafetyStopActive
            ? "!! PERSON DETECTED - SAFETY STOP !!"
            : "Safety Monitor Active";

        private int _detectedPersonCount;
        public int DetectedPersonCount
        {
            get => _detectedPersonCount;
            set => SetField(ref _detectedPersonCount, value);
        }

        private double _confidenceThreshold;
        public double ConfidenceThreshold
        {
            get => _confidenceThreshold;
            set
            {
                if (SetField(ref _confidenceThreshold, Math.Clamp(value, 0.1, 1.0)))
                    _yolo.ConfidenceThreshold = (float)_confidenceThreshold;
            }
        }

        private int _cameraIndex;
        public int CameraIndex
        {
            get => _cameraIndex;
            set => SetField(ref _cameraIndex, value);
        }

        private string _modelPath = "yolov8n.onnx";
        public string ModelPath
        {
            get => _modelPath;
            set => SetField(ref _modelPath, value);
        }

        #endregion

        #region Commands

        public ObservableCollection<string> LogMessages { get; } = new();

        public RelayCommand ConnectCommand { get; }
        public RelayCommand DisconnectCommand { get; }
        public RelayCommand RunForwardCommand { get; }
        public RelayCommand RunReverseCommand { get; }
        public RelayCommand StopCommand { get; }
        public RelayCommand SetFrequencyCommand { get; }
        public RelayCommand ClearLogCommand { get; }
        public RelayCommand StartCameraCommand { get; }
        public RelayCommand StopCameraCommand { get; }
        public RelayCommand LoadModelCommand { get; }

        #endregion

        #region Inverter Control

        private void ExecuteConnect()
        {
            if (string.IsNullOrEmpty(SelectedPort))
            { AddLog("Select COM port first."); return; }

            bool ok = _modbus.Connect(SelectedPort, SelectedBaudRate);
            IsConnected = ok;
            if (ok)
            {
                CurrentState = InverterState.Stopped;
                _monitorTimer.Start();
                AddLog($"Inverter connected - {SelectedPort} / {SelectedBaudRate}bps / ID={SlaveId}");
            }
            else CurrentState = InverterState.Disconnected;
        }

        private void ExecuteDisconnect()
        {
            _monitorTimer.Stop();
            _modbus.WriteSingleRegister(SlaveId, InverterRegisters.REG_CMD,
                                        InverterRegisters.CMD_STOP);
            _modbus.Disconnect();
            IsConnected = false;
            CurrentState = InverterState.Disconnected;
            OutputFrequency = 0;
            OutputCurrent = 0;
            SafetyStopActive = false;
            _safetyStopSent = false;
            AddLog("Inverter disconnected (STOP sent)");
        }

        private void ExecuteRunForward()
        {
            if (SafetyStopActive)
            { AddLog("[WARNING] Safety stop active - cannot run"); return; }
            AddLog("[FWD RUN]");
            if (_modbus.WriteSingleRegister(SlaveId, InverterRegisters.REG_CMD,
                                            InverterRegisters.CMD_FWD))
                CurrentState = InverterState.RunningForward;
        }

        private void ExecuteRunReverse()
        {
            if (SafetyStopActive)
            { AddLog("[WARNING] Safety stop active - cannot run"); return; }
            AddLog("[REV RUN]");
            if (_modbus.WriteSingleRegister(SlaveId, InverterRegisters.REG_CMD,
                                            InverterRegisters.CMD_REV))
                CurrentState = InverterState.RunningReverse;
        }

        private void ExecuteStop()
        {
            AddLog("[STOP]");
            if (_modbus.WriteSingleRegister(SlaveId, InverterRegisters.REG_CMD,
                                            InverterRegisters.CMD_STOP))
                CurrentState = InverterState.Stopped;
        }

        private void ExecuteSetFrequency()
        {
            ushort rawValue = (ushort)(TargetFrequency * 100);
            AddLog($"[Set Freq] {TargetFrequency:F2} Hz (raw={rawValue})");
            _modbus.WriteSingleRegister(SlaveId, InverterRegisters.REG_FREQ_SET, rawValue);
        }

        private void MonitorTimer_Tick(object? sender, EventArgs e)
        {
            if (!IsConnected) return;
            try
            {
                var freqData = _modbus.ReadHoldingRegisters(
                    SlaveId, InverterRegisters.REG_FREQ_OUT, 1);
                if (freqData is { Length: > 0 })
                    OutputFrequency = freqData[0] / 100.0;

                var currData = _modbus.ReadHoldingRegisters(
                    SlaveId, InverterRegisters.REG_CURR_OUT, 1);
                if (currData is { Length: > 0 })
                    OutputCurrent = currData[0] / 1000.0;
            }
            catch (Exception ex) { AddLog($"[Monitor Error] {ex.Message}"); }
        }

        #endregion

        #region Camera + YOLO

        private void ExecuteStartCamera()
        {
            bool ok = _camera.Start(CameraIndex, 640, 480);
            IsCameraRunning = ok;
            if (ok) AddLog($"[CAM] Camera {CameraIndex} started");
        }

        private void ExecuteStopCamera()
        {
            _camera.Stop();
            IsCameraRunning = false;
            CameraFrame = null;
            SafetyStopActive = false;
            _safetyStopSent = false;
            AddLog("[CAM] Camera stopped");
        }

        private void ExecuteLoadModel()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Select YOLOv8 ONNX Model",
                Filter = "ONNX Model (*.onnx)|*.onnx",
                InitialDirectory = AppDomain.CurrentDomain.BaseDirectory
            };

            if (dialog.ShowDialog() == true)
            {
                ModelPath = dialog.FileName;
                IsModelLoaded = _yolo.LoadModel(ModelPath);
                OnPropertyChanged(nameof(GpuModeText));
            }
        }

        private void OnFrameCaptured(Mat frame)
        {
            try
            {
                List<DetectionResult> detections = new();
                bool safetyStop = false;

                if (DetectionEnabled && _yolo.IsLoaded)
                {
                    detections = _yolo.DetectPersons(frame);

                    if (detections.Count > 0)
                    {
                        _lastDetectionTime = DateTime.Now;
                        safetyStop = true;

                        if (IsConnected && IsRunning && !_safetyStopSent)
                        {
                            _safetyStopSent = true;
                            Application.Current?.Dispatcher.Invoke(() =>
                            {
                                AddLog($"[SAFETY STOP] {detections.Count} person(s) detected -> STOP!");
                                _modbus.WriteSingleRegister(SlaveId,
                                    InverterRegisters.REG_CMD, InverterRegisters.CMD_STOP);
                                CurrentState = InverterState.Stopped;
                            });
                        }
                    }
                    else
                    {
                        double elapsed = (DateTime.Now - _lastDetectionTime).TotalSeconds;
                        if (elapsed > SafetyClearSeconds)
                        {
                            safetyStop = false;
                            _safetyStopSent = false;
                        }
                        else
                        {
                            safetyStop = true;
                        }
                    }

                    YoloDetectionService.DrawDetections(frame, detections, safetyStop);
                }

                Application.Current?.Dispatcher.Invoke(() =>
                {
                    try
                    {
                        CameraFrame = frame.ToBitmapSource();
                        DetectedPersonCount = detections.Count;
                        SafetyStopActive = safetyStop;
                    }
                    catch { }
                    finally { frame.Dispose(); }
                });
            }
            catch { frame.Dispose(); }
        }

        #endregion

        #region Utilities

        public void RefreshPorts()
        {
            AvailablePorts = ModbusRtuService.GetAvailablePorts();
            if (AvailablePorts.Length > 0 && SelectedPort == null)
                SelectedPort = AvailablePorts[0];
        }

        private void OnLogReceived(string message)
        {
            Application.Current?.Dispatcher.Invoke(() =>
            {
                LogMessages.Add(message);
                while (LogMessages.Count > 500)
                    LogMessages.RemoveAt(0);
            });
        }

        private void AddLog(string msg) =>
            OnLogReceived($"[{DateTime.Now:HH:mm:ss.fff}] {msg}");

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? n = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));

        protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? n = null)
        {
            if (Equals(field, value)) return false;
            field = value;
            OnPropertyChanged(n);
            return true;
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _monitorTimer.Stop();
                _camera.Dispose();
                _yolo.Dispose();
                _modbus.Dispose();
                _disposed = true;
            }
            GC.SuppressFinalize(this);
        }

        #endregion
    }
}