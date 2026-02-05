using System.IO.Ports;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using GpioPassthrough.Services;

namespace GpioPassthrough;

public partial class MainWindow : Window
{
    private readonly SerialService _serialService;
    private readonly ApiServer _apiServer;
    private bool _isConnected;
    private bool _updatingToggles;
    private bool _updatingPinConfig;
    private bool _awaitingConfigVerify;
    private bool _awaitingDeviceValidation;
    private bool _deviceValidated;
    private int _expectedBoot0Pin;
    private int _expectedBoot1Pin;
    private int _expectedResetPin;
    
    // ESP32-S3 GPIO pins that are safe to use (avoiding strapping pins and flash pins)
    private static readonly int[] AvailableGpioPins = 
    { 
        0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 
        21, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48 
    };

    public MainWindow()
    {
        InitializeComponent();
        
        _serialService = new SerialService();
        _serialService.DataReceived += OnSerialDataReceived;
        _serialService.ConnectionStateChanged += OnConnectionStateChanged;
        _serialService.ErrorOccurred += OnSerialError;
        _serialService.DebugMessage += OnSerialDebug;

        _apiServer = new ApiServer(_serialService);
        _apiServer.RequestReceived += OnApiRequest;
        _apiServer.ErrorOccurred += OnApiError;
        
        PopulatePinDropdowns();
        RefreshPorts();
        Log("Application started. Select a COM port and connect.");
        Log("API server available on port 5000 (Start API to enable network access).");
        SetStatus("Ready - Select a COM port and connect", StatusType.Info);
    }
    
    private void OnSerialDebug(string message)
    {
        Dispatcher.Invoke(() =>
        {
            Log($"[DEBUG] {message}");
        });
    }
    
    private void PopulatePinDropdowns()
    {
        foreach (var pin in AvailableGpioPins)
        {
            Boot0PinCombo.Items.Add($"GPIO {pin}");
            Boot1PinCombo.Items.Add($"GPIO {pin}");
            ResetPinCombo.Items.Add($"GPIO {pin}");
        }
        
        // Set default selections (GPIO 4, 5, 6)
        SetPinComboSelection(Boot0PinCombo, 4);
        SetPinComboSelection(Boot1PinCombo, 5);
        SetPinComboSelection(ResetPinCombo, 6);
    }
    
    private void SetPinComboSelection(System.Windows.Controls.ComboBox combo, int gpioPin)
    {
        _updatingPinConfig = true;
        for (int i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i]?.ToString() == $"GPIO {gpioPin}")
            {
                combo.SelectedIndex = i;
                break;
            }
        }
        _updatingPinConfig = false;
    }
    
    private int GetSelectedPin(System.Windows.Controls.ComboBox combo)
    {
        if (combo.SelectedItem is string selected && selected.StartsWith("GPIO "))
        {
            if (int.TryParse(selected[5..], out int pin))
                return pin;
        }
        return -1;
    }
    
    private void PinCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_updatingPinConfig) return;
        // Just allow selection, apply button will send the config
    }
    
    private async void ApplyPinsButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isConnected) return;
        
        var boot0Pin = GetSelectedPin(Boot0PinCombo);
        var boot1Pin = GetSelectedPin(Boot1PinCombo);
        var resetPin = GetSelectedPin(ResetPinCombo);
        
        if (boot0Pin < 0 || boot1Pin < 0 || resetPin < 0)
        {
            Log("ERROR: Invalid pin selection.");
            return;
        }
        
        // Check for duplicate pins
        if (boot0Pin == boot1Pin || boot0Pin == resetPin || boot1Pin == resetPin)
        {
            Log("ERROR: Each pin must be unique. Cannot use the same GPIO for multiple functions.");
            return;
        }
        
        // Store expected values for verification
        _expectedBoot0Pin = boot0Pin;
        _expectedBoot1Pin = boot1Pin;
        _expectedResetPin = resetPin;
        _awaitingConfigVerify = true;
        
        ApplyPinsButton.IsEnabled = false;
        var cmd = $"{{\"cmd\":\"config\",\"boot0\":{boot0Pin},\"boot1\":{boot1Pin},\"reset\":{resetPin}}}";
        Log($">> Configuring pins: BOOT0=GPIO{boot0Pin}, BOOT1=GPIO{boot1Pin}, RESET=GPIO{resetPin}");
        _serialService.SendCommand(cmd);
        LastActionText.Text = "Applying pin configuration...";
        
        // Wait for response with timeout
        await Task.Delay(2000);
        
        if (_awaitingConfigVerify)
        {
            _awaitingConfigVerify = false;
            Log("WARNING: No confirmation received. Requesting current config...");
            _serialService.SendCommand("{\"cmd\":\"getconfig\"}");
        }
        
        ApplyPinsButton.IsEnabled = _isConnected;
    }

    private void OnApiRequest(string message)
    {
        Dispatcher.Invoke(() => Log($"[API] {message}"));
    }

    private void OnApiError(string error)
    {
        Dispatcher.Invoke(() => Log($"[API ERROR] {error}"));
    }

    private void ApiServerButton_Click(object sender, RoutedEventArgs e)
    {
        if (_apiServer.IsRunning)
        {
            _apiServer.Stop();
            ApiIndicator.Fill = new SolidColorBrush(Color.FromRgb(64, 64, 64));
            ApiStatus.Text = "Stopped";
            ApiServerButton.Content = "Start API";
            ApiUrlText.Text = "";
            PortTextBox.IsEnabled = true;
        }
        else
        {
            if (!int.TryParse(PortTextBox.Text, out int port) || port < 1 || port > 65535)
            {
                Log("[API ERROR] Invalid port number.");
                return;
            }

            try
            {
                _apiServer.Start(port);
                ApiIndicator.Fill = new SolidColorBrush(Color.FromRgb(51, 102, 255));
                ApiStatus.Text = "Running";
                ApiServerButton.Content = "Stop API";
                var localIp = GetLocalIPAddress();
                ApiUrlText.Text = $"http://{localIp}:{port}/";
                PortTextBox.IsEnabled = false;
                Log($"[API] Server started. Access at http://{localIp}:{port}/");
            }
            catch (Exception ex)
            {
                Log($"[API ERROR] {ex.Message}");
            }
        }
    }

    private static string GetLocalIPAddress()
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0);
            socket.Connect("8.8.8.8", 65530);
            if (socket.LocalEndPoint is IPEndPoint endPoint)
                return endPoint.Address.ToString();
        }
        catch { }
        return "localhost";
    }

    private void RefreshPorts()
    {
        PortComboBox.Items.Clear();
        var ports = SerialPort.GetPortNames();
        
        foreach (var port in ports.OrderBy(p => p))
        {
            PortComboBox.Items.Add(port);
        }

        if (PortComboBox.Items.Count > 0)
        {
            PortComboBox.SelectedIndex = 0;
        }

        Log($"Found {ports.Length} COM port(s).");
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        RefreshPorts();
    }

    private async void ConnectButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isConnected)
        {
            _deviceValidated = false;
            _awaitingDeviceValidation = false;
            _serialService.Disconnect();
        }
        else
        {
            if (PortComboBox.SelectedItem == null)
            {
                Log("ERROR: Please select a COM port.");
                return;
            }

            var port = PortComboBox.SelectedItem.ToString()!;
            Log($"Connecting to {port}...");
            SetStatus($"Connecting to {port}...", StatusType.Info);
            
            try
            {
                ConnectButton.IsEnabled = false;
                _deviceValidated = false;
                _awaitingDeviceValidation = true;
                
                await _serialService.ConnectAsync(port);
                
                SetStatus("Validating device...", StatusType.Info);
                Log("Waiting for device to boot (ESP32 resets on connect)...");
                
                // Wait longer for ESP32 to boot after USB reset
                // The device resets when the serial port opens, so we need to wait
                await Task.Delay(1500);
                
                Log($"After boot wait: validated={_deviceValidated}, awaiting={_awaitingDeviceValidation}");
                
                if (!_deviceValidated)
                {
                    Log("Sending ping command...");
                    _serialService.SendCommand("{\"cmd\":\"ping\"}");
                }
                
                // Wait for validation with timeout (3 more seconds)
                for (int i = 0; i < 30 && _awaitingDeviceValidation && !_deviceValidated; i++)
                {
                    await Task.Delay(100);
                }
                
                Log($"After validation loop: validated={_deviceValidated}");
                
                if (!_deviceValidated)
                {
                    _awaitingDeviceValidation = false;
                    Log("ERROR: Device did not respond as GPIO Passthrough. Disconnecting...");
                    Log("Make sure the connected device has GPIO Passthrough firmware.");
                    SetStatus("Connection failed: Not a GPIO Passthrough device", StatusType.Error);
                    _serialService.Disconnect();
                    ConnectButton.IsEnabled = true;
                    return;
                }
                
                Log("Device validated as GPIO Passthrough.");
                SetStatus("Device validated - Requesting state...", StatusType.Success);
                
                // Request initial state
                await Task.Delay(100);
                _serialService.SendCommand("{\"cmd\":\"getconfig\"}");
                await Task.Delay(100);
                _serialService.SendCommand("{\"cmd\":\"get\",\"pin\":\"all\"}");
                
                ConnectButton.IsEnabled = true;
            }
            catch (Exception ex)
            {
                _awaitingDeviceValidation = false;
                _deviceValidated = false;
                ConnectButton.IsEnabled = true;
                Log($"ERROR: Failed to connect - {ex.Message}");
                SetStatus($"Connection failed: {ex.Message}", StatusType.Error);
            }
        }
    }

    private void OnConnectionStateChanged(bool connected)
    {
        Dispatcher.Invoke(() =>
        {
            Log($">>> Connection state changed: {connected}");
            _isConnected = connected;
            
            if (connected)
            {
                ConnectionIndicator.Fill = new SolidColorBrush(Color.FromRgb(0, 255, 102));
                ConnectionStatus.Text = "Connected";
                ConnectButton.Content = "Disconnect";
                SetControlsEnabled(true);
                Log("Connected successfully.");
                SetStatus("Connected to GPIO Passthrough device", StatusType.Success);
            }
            else
            {
                ConnectionIndicator.Fill = new SolidColorBrush(Color.FromRgb(64, 64, 64));
                ConnectionStatus.Text = "Disconnected";
                ConnectButton.Content = "Connect";
                SetControlsEnabled(false);
                CurrentModeText.Text = "---";
                FirmwareVersionText.Text = "";
                Log("Disconnected.");
                SetStatus("Disconnected", StatusType.Info);
            }
        });
    }

    private void SetControlsEnabled(bool enabled)
    {
        DownloadModeButton.IsEnabled = enabled;
        NormalModeButton.IsEnabled = enabled;
        ResetButton.IsEnabled = enabled;
        Boot0Toggle.IsEnabled = enabled;
        Boot1Toggle.IsEnabled = enabled;
        ResetToggle.IsEnabled = enabled;
        ApplyPinsButton.IsEnabled = enabled;
        PortComboBox.IsEnabled = !enabled;
        RefreshButton.IsEnabled = !enabled;
    }

    private void OnSerialDataReceived(string data)
    {
        Dispatcher.Invoke(() =>
        {
            Log($"<< {data}");
            ProcessResponse(data);
        });
    }

    private void OnSerialError(string error)
    {
        Dispatcher.Invoke(() =>
        {
            Log($"ERROR: {error}");
            SetStatus($"Error: {error}", StatusType.Error);
        });
    }

    private void ProcessResponse(string json)
    {
        try
        {
            if (json.Contains("\"boot0\"") && json.Contains("\"boot1\"") && json.Contains("\"reset\""))
            {
                // All states response
                var boot0 = json.Contains("\"boot0\":true");
                var boot1 = json.Contains("\"boot1\":true");
                var reset = json.Contains("\"reset\":true");

                UpdateToggleStates(boot0, boot1, reset);
                UpdateModeDisplay(boot0, boot1);
            }
            else if (json.Contains("\"pin\":"))
            {
                // Single pin response
                var state = json.Contains("\"state\":true");
                
                if (json.Contains("\"boot0\""))
                {
                    UpdateSingleToggle(Boot0Toggle, Boot0State, state);
                }
                else if (json.Contains("\"boot1\""))
                {
                    UpdateSingleToggle(Boot1Toggle, Boot1State, state);
                }
                else if (json.Contains("\"reset\""))
                {
                    UpdateSingleToggle(ResetToggle, ResetState, state);
                }
            }
            else if (json.Contains("\"mode\":\"download\""))
            {
                LastActionText.Text = "Download Mode Set";
                CurrentModeText.Text = "DOWNLOAD";
                CurrentModeText.Foreground = (Brush)FindResource("NeonMagentaBrush");
                SetStatus("Download mode active - BOOT0=HIGH, BOOT1=LOW", StatusType.Success);
                // Request updated states
                _serialService.SendCommand("{\"cmd\":\"get\",\"pin\":\"all\"}");
            }
            else if (json.Contains("\"mode\":\"normal\""))
            {
                LastActionText.Text = "Normal Mode Set";
                CurrentModeText.Text = "NORMAL";
                CurrentModeText.Foreground = (Brush)FindResource("NeonCyanBrush");
                SetStatus("Normal mode active - BOOT0=LOW, BOOT1=LOW", StatusType.Success);
                _serialService.SendCommand("{\"cmd\":\"get\",\"pin\":\"all\"}");
            }
            else if (json.Contains("\"action\":\"reset_pulse\""))
            {
                LastActionText.Text = "Reset Pulse Sent";
                SetStatus("Reset pulse completed (100ms)", StatusType.Success);
                _serialService.SendCommand("{\"cmd\":\"get\",\"pin\":\"all\"}");
            }
            else if (json.Contains("\"message\":\"pong\""))
            {
                LastActionText.Text = "Device Ready";
                // Pong response also validates device if we're still waiting
                if (_awaitingDeviceValidation)
                {
                    _deviceValidated = true;
                    _awaitingDeviceValidation = false;
                }
            }
            else if (json.Contains("\"device\":\"GPIO_PASSTHROUGH\""))
            {
                // Device identification from startup message
                Log(">>> Device identification received!");
                _deviceValidated = true;
                _awaitingDeviceValidation = false;
                LastActionText.Text = "Device Identified";
                
                // Extract version if present
                var versionMatch = System.Text.RegularExpressions.Regex.Match(json, "\"version\":\"([^\"]+)\"");
                if (versionMatch.Success)
                {
                    var version = versionMatch.Groups[1].Value;
                    Log($"Firmware version: {version}");
                    FirmwareVersionText.Text = $"Firmware v{version}";
                }
            }
            else if (json.Contains("\"config\":") && json.Contains("\"pinBoot0\""))
            {
                // Pin configuration response from getconfig or config command
                ProcessPinConfig(json);
            }
        }
        catch (Exception ex)
        {
            Log($"Parse error: {ex.Message}");
        }
    }

    private void UpdateToggleStates(bool boot0, bool boot1, bool reset)
    {
        _updatingToggles = true;
        
        Boot0Toggle.IsChecked = boot0;
        Boot0State.Text = boot0 ? "HIGH" : "LOW";
        
        Boot1Toggle.IsChecked = boot1;
        Boot1State.Text = boot1 ? "HIGH" : "LOW";
        
        ResetToggle.IsChecked = reset;
        ResetState.Text = reset ? "HIGH" : "LOW";
        
        _updatingToggles = false;
        
        UpdateModeDisplay(boot0, boot1);
    }

    private void UpdateSingleToggle(ToggleButton toggle, System.Windows.Controls.TextBlock stateText, bool state)
    {
        _updatingToggles = true;
        toggle.IsChecked = state;
        stateText.Text = state ? "HIGH" : "LOW";
        _updatingToggles = false;
    }

    private void UpdateModeDisplay(bool boot0, bool boot1)
    {
        if (boot0 && !boot1)
        {
            CurrentModeText.Text = "DOWNLOAD";
            CurrentModeText.Foreground = (Brush)FindResource("NeonMagentaBrush");
        }
        else if (!boot0 && !boot1)
        {
            CurrentModeText.Text = "NORMAL";
            CurrentModeText.Foreground = (Brush)FindResource("NeonCyanBrush");
        }
        else
        {
            CurrentModeText.Text = "CUSTOM";
            CurrentModeText.Foreground = (Brush)FindResource("NeonOrangeBrush");
        }
    }
    
    private void ProcessPinConfig(string json)
    {
        try
        {
            // Parse pin numbers from JSON like {"status":"ok","config":"current","pinBoot0":4,"pinBoot1":5,"pinReset":6}
            var boot0Match = System.Text.RegularExpressions.Regex.Match(json, "\"pinBoot0\":(\\d+)");
            var boot1Match = System.Text.RegularExpressions.Regex.Match(json, "\"pinBoot1\":(\\d+)");
            var resetMatch = System.Text.RegularExpressions.Regex.Match(json, "\"pinReset\":(\\d+)");
            
            if (boot0Match.Success && boot1Match.Success && resetMatch.Success)
            {
                int boot0Pin = int.Parse(boot0Match.Groups[1].Value);
                int boot1Pin = int.Parse(boot1Match.Groups[1].Value);
                int resetPin = int.Parse(resetMatch.Groups[1].Value);
                
                SetPinComboSelection(Boot0PinCombo, boot0Pin);
                SetPinComboSelection(Boot1PinCombo, boot1Pin);
                SetPinComboSelection(ResetPinCombo, resetPin);
                
                bool isUpdate = json.Contains("\"config\":\"updated\"");
                
                if (isUpdate)
                {
                    // Verify the config matches what we sent
                    if (_awaitingConfigVerify)
                    {
                        _awaitingConfigVerify = false;
                        
                        if (boot0Pin == _expectedBoot0Pin && boot1Pin == _expectedBoot1Pin && resetPin == _expectedResetPin)
                        {
                            LastActionText.Text = "Pin Config Verified OK";
                            Log($"SUCCESS: Pin config verified: BOOT0=GPIO{boot0Pin}, BOOT1=GPIO{boot1Pin}, RESET=GPIO{resetPin}");
                            SetStatus($"Pin configuration applied: GPIO{boot0Pin}, GPIO{boot1Pin}, GPIO{resetPin}", StatusType.Success);
                        }
                        else
                        {
                            LastActionText.Text = "Pin Config Mismatch!";
                            Log($"ERROR: Pin config mismatch! Expected: BOOT0=GPIO{_expectedBoot0Pin}, BOOT1=GPIO{_expectedBoot1Pin}, RESET=GPIO{_expectedResetPin}");
                            Log($"ERROR: Device reports: BOOT0=GPIO{boot0Pin}, BOOT1=GPIO{boot1Pin}, RESET=GPIO{resetPin}");
                            SetStatus("Pin configuration mismatch - check device", StatusType.Error);
                        }
                    }
                    else
                    {
                        LastActionText.Text = "Pin Configuration Applied";
                        Log($"Pin config updated: BOOT0=GPIO{boot0Pin}, BOOT1=GPIO{boot1Pin}, RESET=GPIO{resetPin}");
                        SetStatus($"Pins configured: BOOT0=GPIO{boot0Pin}, BOOT1=GPIO{boot1Pin}, RESET=GPIO{resetPin}", StatusType.Success);
                    }
                }
                else
                {
                    _awaitingConfigVerify = false;
                    Log($"Current pin config: BOOT0=GPIO{boot0Pin}, BOOT1=GPIO{boot1Pin}, RESET=GPIO{resetPin}");
                }
            }
            else
            {
                Log($"ERROR: Could not parse pin config from response: {json}");
                SetStatus("Failed to parse pin configuration", StatusType.Warning);
            }
        }
        catch (Exception ex)
        {
            Log($"Failed to parse pin config: {ex.Message}");
        }
    }

    private void DownloadModeButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isConnected) return;
        
        Log(">> Setting Download Mode (BOOT0=HIGH, BOOT1=LOW)");
        _serialService.SendCommand("{\"cmd\":\"mode\",\"mode\":\"download\"}");
        LastActionText.Text = "Setting Download Mode...";
    }

    private void NormalModeButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isConnected) return;
        
        Log(">> Setting Normal Mode (BOOT0=LOW, BOOT1=LOW)");
        _serialService.SendCommand("{\"cmd\":\"mode\",\"mode\":\"normal\"}");
        LastActionText.Text = "Setting Normal Mode...";
    }

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isConnected) return;
        
        Log(">> Sending Reset Pulse");
        _serialService.SendCommand("{\"cmd\":\"reset\"}");
        LastActionText.Text = "Sending Reset...";
    }

    private void Boot0Toggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!_isConnected || _updatingToggles) return;
        
        var state = Boot0Toggle.IsChecked == true;
        Boot0State.Text = state ? "HIGH" : "LOW";
        var cmd = state ? "{\"cmd\":\"set\",\"pin\":\"boot0\",\"state\":true}" 
                        : "{\"cmd\":\"set\",\"pin\":\"boot0\",\"state\":false}";
        Log($">> BOOT0 = {(state ? "HIGH" : "LOW")}");
        _serialService.SendCommand(cmd);
        LastActionText.Text = $"BOOT0 -> {(state ? "HIGH" : "LOW")}";
    }

    private void Boot1Toggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!_isConnected || _updatingToggles) return;
        
        var state = Boot1Toggle.IsChecked == true;
        Boot1State.Text = state ? "HIGH" : "LOW";
        var cmd = state ? "{\"cmd\":\"set\",\"pin\":\"boot1\",\"state\":true}" 
                        : "{\"cmd\":\"set\",\"pin\":\"boot1\",\"state\":false}";
        Log($">> BOOT1 = {(state ? "HIGH" : "LOW")}");
        _serialService.SendCommand(cmd);
        LastActionText.Text = $"BOOT1 -> {(state ? "HIGH" : "LOW")}";
    }

    private void ResetToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!_isConnected || _updatingToggles) return;
        
        var state = ResetToggle.IsChecked == true;
        ResetState.Text = state ? "HIGH" : "LOW";
        var cmd = state ? "{\"cmd\":\"set\",\"pin\":\"reset\",\"state\":true}" 
                        : "{\"cmd\":\"set\",\"pin\":\"reset\",\"state\":false}";
        Log($">> RESET = {(state ? "HIGH (released)" : "LOW (asserted)")}");
        _serialService.SendCommand(cmd);
        LastActionText.Text = $"RESET -> {(state ? "HIGH" : "LOW")}";
    }

    private void ClearLogButton_Click(object sender, RoutedEventArgs e)
    {
        LogTextBox.Clear();
    }

    private void Log(string message)
    {
        var timestamp = DateTime.Now.ToString("HH:mm:ss.fff");
        LogTextBox.AppendText($"[{timestamp}] {message}\n");
        LogTextBox.ScrollToEnd();
    }
    
    private enum StatusType { Info, Success, Warning, Error }
    
    private void SetStatus(string message, StatusType type = StatusType.Info)
    {
        StatusMessage.Text = message;
        
        var color = type switch
        {
            StatusType.Success => Color.FromRgb(0, 255, 102),   // Neon green
            StatusType.Warning => Color.FromRgb(255, 170, 0),   // Neon orange
            StatusType.Error => Color.FromRgb(255, 51, 102),    // Neon red/pink
            _ => Color.FromRgb(51, 102, 255)                     // Neon blue (info)
        };
        
        StatusIndicator.Fill = new SolidColorBrush(color);
    }

    protected override void OnClosed(EventArgs e)
    {
        _apiServer.Dispose();
        _serialService.Dispose();
        base.OnClosed(e);
    }
}
