using System;
using System.IO.Ports;
using System.Threading;

namespace Safety_MotorControl.Services
{
    public class ModbusRtuService : IDisposable
    {
        private SerialPort? _serial;
        private readonly object _lock = new();
        private bool _disposed;

        public bool IsConnected => _serial?.IsOpen == true;
        public event Action<string>? LogReceived;

        public bool Connect(string portName, int baudRate, byte dataBits = 8,
                            Parity parity = Parity.None, StopBits stopBits = StopBits.One)
        {
            try
            {
                Disconnect();
                _serial = new SerialPort
                {
                    PortName = portName,
                    BaudRate = baudRate,
                    DataBits = dataBits,
                    Parity = parity,
                    StopBits = stopBits,
                    ReadTimeout = 1000,
                    WriteTimeout = 1000
                };
                _serial.Open();
                _serial.DiscardInBuffer();
                _serial.DiscardOutBuffer();
                Log($"[Connected] {portName} / {baudRate}bps");
                return true;
            }
            catch (Exception ex) { Log($"[Connect Failed] {ex.Message}"); return false; }
        }

        public void Disconnect()
        {
            if (_serial?.IsOpen == true)
            { try { _serial.Close(); Log("[Disconnected]"); } catch { } }
            _serial?.Dispose(); _serial = null;
        }

        public bool WriteSingleRegister(byte slaveId, ushort register, ushort value)
        {
            lock (_lock)
            {
                if (!IsConnected) return false;
                try
                {
                    byte[] frame = new byte[6];
                    frame[0] = slaveId; frame[1] = 0x06;
                    frame[2] = (byte)(register >> 8); frame[3] = (byte)(register & 0xFF);
                    frame[4] = (byte)(value >> 8); frame[5] = (byte)(value & 0xFF);
                    byte[] crc = CalculateCRC16(frame);
                    byte[] msg = new byte[8];
                    Array.Copy(frame, msg, 6); msg[6] = crc[0]; msg[7] = crc[1];

                    _serial!.DiscardInBuffer();
                    _serial.Write(msg, 0, msg.Length);
                    Log($"  TX: {BitConverter.ToString(msg).Replace("-", " ")}");

                    Thread.Sleep(50);
                    byte[] resp = new byte[8];
                    int bytesRead = 0, timeout = 0;
                    while (bytesRead < 8 && timeout < 20)
                    {
                        if (_serial.BytesToRead > 0)
                            bytesRead += _serial.Read(resp, bytesRead, 8 - bytesRead);
                        else { Thread.Sleep(50); timeout++; }
                    }
                    if (bytesRead == 8)
                    {
                        Log($"  RX: {BitConverter.ToString(resp, 0, bytesRead).Replace("-", " ")}");
                        bool match = true;
                        for (int i = 0; i < 8; i++)
                            if (msg[i] != resp[i]) { match = false; break; }
                        Log(match ? "  OK Response Match" : "  NG Response Mismatch");
                        return match;
                    }
                    Log($"  Response incomplete ({bytesRead} bytes)"); return false;
                }
                catch (Exception ex) { Log($"  [Write Error] {ex.Message}"); return false; }
            }
        }

        public ushort[]? ReadHoldingRegisters(byte slaveId, ushort startRegister, ushort quantity)
        {
            lock (_lock)
            {
                if (!IsConnected) return null;
                try
                {
                    byte[] frame = new byte[6];
                    frame[0] = slaveId; frame[1] = 0x03;
                    frame[2] = (byte)(startRegister >> 8);
                    frame[3] = (byte)(startRegister & 0xFF);
                    frame[4] = (byte)(quantity >> 8);
                    frame[5] = (byte)(quantity & 0xFF);
                    byte[] crc = CalculateCRC16(frame);
                    byte[] msg = new byte[8];
                    Array.Copy(frame, msg, 6); msg[6] = crc[0]; msg[7] = crc[1];

                    _serial!.DiscardInBuffer();
                    _serial.Write(msg, 0, msg.Length);

                    Thread.Sleep(50);
                    int expectedBytes = 3 + (quantity * 2) + 2;
                    byte[] resp = new byte[expectedBytes];
                    int bytesRead = 0, timeout = 0;
                    while (bytesRead < expectedBytes && timeout < 20)
                    {
                        if (_serial.BytesToRead > 0)
                            bytesRead += _serial.Read(resp, bytesRead, expectedBytes - bytesRead);
                        else { Thread.Sleep(50); timeout++; }
                    }
                    if (bytesRead < expectedBytes) return null;

                    byte[] respData = new byte[bytesRead - 2];
                    Array.Copy(resp, respData, respData.Length);
                    byte[] respCrc = CalculateCRC16(respData);
                    if (resp[bytesRead - 2] != respCrc[0] || resp[bytesRead - 1] != respCrc[1])
                    { Log("  [Read] CRC Error"); return null; }

                    ushort[] values = new ushort[quantity];
                    for (int i = 0; i < quantity; i++)
                        values[i] = (ushort)((resp[3 + i * 2] << 8) | resp[4 + i * 2]);
                    return values;
                }
                catch (Exception ex) { Log($"  [Read Error] {ex.Message}"); return null; }
            }
        }

        private static byte[] CalculateCRC16(byte[] data)
        {
            ushort crc = 0xFFFF;
            foreach (byte b in data)
            {
                crc ^= b;
                for (int i = 0; i < 8; i++)
                    crc = (crc & 0x0001) != 0
                        ? (ushort)((crc >> 1) ^ 0xA001)
                        : (ushort)(crc >> 1);
            }
            return new byte[] { (byte)(crc & 0xFF), (byte)(crc >> 8) };
        }

        public static string[] GetAvailablePorts() => SerialPort.GetPortNames();

        private void Log(string message) =>
            LogReceived?.Invoke($"[{DateTime.Now:HH:mm:ss.fff}] {message}");

        public void Dispose()
        {
            if (!_disposed) { Disconnect(); _disposed = true; }
            GC.SuppressFinalize(this);
        }
    }
}