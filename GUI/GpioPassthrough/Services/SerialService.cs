using System.IO.Ports;

namespace GpioPassthrough.Services;

/// <summary>
/// Service for serial communication with the ESP32-S3 GPIO controller.
/// </summary>
public class SerialService : IDisposable
{
    private SerialPort? _serialPort;
    private readonly object _lock = new();
    private bool _disposed;
    private string _receiveBuffer = "";
    private Thread? _pollingThread;
    private volatile bool _stopPolling;

    public event Action<string>? DataReceived;
    public event Action<bool>? ConnectionStateChanged;
    public event Action<string>? ErrorOccurred;
    public event Action<string>? DebugMessage;

    public bool IsConnected => _serialPort?.IsOpen ?? false;

    public Task ConnectAsync(string portName, int baudRate = 115200)
    {
        return Task.Run(() =>
        {
            lock (_lock)
            {
                if (_serialPort != null)
                {
                    DebugMessage?.Invoke("Closing existing port before reconnect");
                    Disconnect();
                }

                DebugMessage?.Invoke($"Creating SerialPort: {portName} @ {baudRate}");
                _serialPort = new SerialPort(portName, baudRate)
                {
                    DataBits = 8,
                    Parity = Parity.None,
                    StopBits = StopBits.One,
                    Handshake = Handshake.None,
                    ReadTimeout = 100,
                    WriteTimeout = 1000,
                    NewLine = "\n",
                    // ESP32-S3 USB CDC - enable both DTR and RTS
                    DtrEnable = true,
                    RtsEnable = true
                };

                _serialPort.DataReceived += SerialPort_DataReceived;
                _serialPort.ErrorReceived += SerialPort_ErrorReceived;

                DebugMessage?.Invoke("Opening port...");
                _serialPort.Open();
                DebugMessage?.Invoke($"Port opened. IsOpen={_serialPort.IsOpen}");
                
                // Start polling thread for USB CDC (events may not fire reliably)
                _stopPolling = false;
                _pollingThread = new Thread(PollingLoop) { IsBackground = true };
                _pollingThread.Start();
                DebugMessage?.Invoke("Polling thread started");
                
                // Give ESP32 USB CDC time to initialize
                Thread.Sleep(200);
                DebugMessage?.Invoke("Post-open delay complete, firing ConnectionStateChanged(true)");
                
                ConnectionStateChanged?.Invoke(true);
            }
        });
    }

    public void Disconnect()
    {
        // Stop polling thread first
        _stopPolling = true;
        _pollingThread?.Join(500);
        _pollingThread = null;
        
        lock (_lock)
        {
            if (_serialPort != null)
            {
                try
                {
                    if (_serialPort.IsOpen)
                    {
                        _serialPort.Close();
                    }
                    _serialPort.DataReceived -= SerialPort_DataReceived;
                    _serialPort.ErrorReceived -= SerialPort_ErrorReceived;
                    _serialPort.Dispose();
                }
                catch
                {
                    // Ignore disposal errors
                }
                finally
                {
                    _serialPort = null;
                    _receiveBuffer = "";
                    ConnectionStateChanged?.Invoke(false);
                }
            }
        }
    }

    public void SendCommand(string command)
    {
        lock (_lock)
        {
            if (_serialPort?.IsOpen != true)
            {
                DebugMessage?.Invoke($"SendCommand failed: port not open");
                ErrorOccurred?.Invoke("Not connected");
                return;
            }

            try
            {
                DebugMessage?.Invoke($"TX: {command}");
                _serialPort.WriteLine(command);
                DebugMessage?.Invoke($"TX complete, bytes in buffer: {_serialPort.BytesToWrite}");
            }
            catch (Exception ex)
            {
                DebugMessage?.Invoke($"TX exception: {ex.Message}");
                ErrorOccurred?.Invoke($"Send error: {ex.Message}");
            }
        }
    }

    private void SerialPort_DataReceived(object sender, SerialDataReceivedEventArgs e)
    {
        try
        {
            if (_serialPort == null || !_serialPort.IsOpen) 
            {
                DebugMessage?.Invoke("DataReceived: port null or closed");
                return;
            }

            int bytesAvailable = _serialPort.BytesToRead;
            DebugMessage?.Invoke($"DataReceived event: {bytesAvailable} bytes available");
            
            // Read all available data into buffer
            string data = _serialPort.ReadExisting();
            if (string.IsNullOrEmpty(data)) 
            {
                DebugMessage?.Invoke("DataReceived: ReadExisting returned empty");
                return;
            }
            
            DebugMessage?.Invoke($"RX raw ({data.Length} chars): [{EscapeForLog(data)}]");
            _receiveBuffer += data;
            
            // Process complete lines
            int newlineIndex;
            while ((newlineIndex = _receiveBuffer.IndexOf('\n')) >= 0)
            {
                var line = _receiveBuffer.Substring(0, newlineIndex).Trim('\r', '\n', ' ');
                _receiveBuffer = _receiveBuffer.Substring(newlineIndex + 1);
                
                if (!string.IsNullOrEmpty(line))
                {
                    DebugMessage?.Invoke($"RX line: {line}");
                    DataReceived?.Invoke(line);
                }
            }
            
            if (_receiveBuffer.Length > 0)
            {
                DebugMessage?.Invoke($"Buffer remainder ({_receiveBuffer.Length} chars): [{EscapeForLog(_receiveBuffer)}]");
            }
        }
        catch (Exception ex)
        {
            DebugMessage?.Invoke($"DataReceived exception: {ex.Message}");
            ErrorOccurred?.Invoke($"Read error: {ex.Message}");
        }
    }
    
    private static string EscapeForLog(string s)
    {
        return s.Replace("\r", "\\r").Replace("\n", "\\n");
    }
    
    private void PollingLoop()
    {
        DebugMessage?.Invoke("Polling loop started");
        while (!_stopPolling)
        {
            try
            {
                Thread.Sleep(50); // Poll every 50ms
                
                if (_serialPort == null || !_serialPort.IsOpen)
                    continue;
                
                int bytesToRead = _serialPort.BytesToRead;
                if (bytesToRead > 0)
                {
                    DebugMessage?.Invoke($"POLL: {bytesToRead} bytes available");
                    string data;
                    lock (_lock)
                    {
                        if (_serialPort == null || !_serialPort.IsOpen)
                            continue;
                        data = _serialPort.ReadExisting();
                    }
                    
                    if (!string.IsNullOrEmpty(data))
                    {
                        DebugMessage?.Invoke($"POLL RX ({data.Length} chars): [{EscapeForLog(data)}]");
                        
                        lock (_lock)
                        {
                            _receiveBuffer += data;
                            
                            // Process complete lines
                            int newlineIndex;
                            while ((newlineIndex = _receiveBuffer.IndexOf('\n')) >= 0)
                            {
                                var line = _receiveBuffer.Substring(0, newlineIndex).Trim('\r', '\n', ' ');
                                _receiveBuffer = _receiveBuffer.Substring(newlineIndex + 1);
                                
                                if (!string.IsNullOrEmpty(line))
                                {
                                    DebugMessage?.Invoke($"POLL line: {line}");
                                    DataReceived?.Invoke(line);
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                DebugMessage?.Invoke($"POLL exception: {ex.Message}");
            }
        }
        DebugMessage?.Invoke("Polling loop ended");
    }

    private void SerialPort_ErrorReceived(object sender, SerialErrorReceivedEventArgs e)
    {
        ErrorOccurred?.Invoke($"Serial error: {e.EventType}");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Disconnect();
        GC.SuppressFinalize(this);
    }
}
