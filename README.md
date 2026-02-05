# GPIO Passthrough Controller

A GPIO passthrough device with a Windows GUI for controlling a target device's boot mode and reset via an ESP32-S3.

## Overview

This project provides:
- **ESP32-S3 Firmware**: Controls GPIO pins via USB serial commands
- **Windows GUI Application**: .NET 8 WPF app with dark theme and neon accents
- **Network API**: HTTP REST API for remote control from other applications

### GPIO Pin Functions

| Pin | Function | Description |
|-----|----------|-------------|
| BOOT0 | Boot Mode Select | HIGH = Download Mode |
| BOOT1 | Boot Mode Select | LOW = Download Mode |
| RESET | Device Reset | Active LOW (external 1.8V pull-up) |

### Operating Modes

| Mode | BOOT0 | BOOT1 | Description |
|------|-------|-------|-------------|
| Download | HIGH | LOW | Target enters download/programming mode |
| Normal | LOW | LOW | Target boots normally |

---

## Project Structure

```
GPIO_PASSTHROUGH/
├── ESP32_Firmware/          # PlatformIO project for ESP32-S3
│   ├── platformio.ini       # PlatformIO configuration
│   └── src/
│       └── main.cpp         # Firmware source code
│
├── GUI/
│   └── GpioPassthrough/     # .NET WPF application
│       ├── GpioPassthrough.csproj
│       ├── App.xaml
│       ├── MainWindow.xaml      # Main UI
│       ├── MainWindow.xaml.cs   # UI logic
│       ├── Services/
│       │   ├── SerialService.cs # Serial communication
│       │   └── ApiServer.cs     # HTTP REST API server
│       └── Themes/
│           └── DarkTheme.xaml   # Dark theme with neon accents
│
└── README.md
```

---

## Hardware Setup

### Requirements
- ESP32-S3 DevKitC-1 (or compatible board)
- USB cable for ESP32-S3 connection
- Target device with BOOT0, BOOT1, and RESET pins

### Wiring

| ESP32-S3 GPIO | Target Pin | Notes |
|---------------|------------|-------|
| GPIO 4 | BOOT0 | Boot mode selection |
| GPIO 5 | BOOT1 | Boot mode selection |
| GPIO 6 | RESET | Active LOW, external 1.8V pull-up |
| GND | GND | Common ground |

> **Note**: GPIO pin assignments can be modified in the firmware at lines 20-22 of `main.cpp`.

### Important Considerations
- Ensure voltage level compatibility between ESP32-S3 (3.3V) and target device (1.8V)
- Consider using level shifters if interfacing with 1.8V logic
- The RESET pin uses an open-drain configuration with external pull-up

---

## ESP32-S3 Firmware

### Prerequisites
- [PlatformIO](https://platformio.org/) (VS Code extension or CLI)

### Building & Flashing

1. Open the `ESP32_Firmware` folder in VS Code with PlatformIO
2. Build the project: `Ctrl+Alt+B` or `pio run`
3. Upload to ESP32-S3: `Ctrl+Alt+U` or `pio run --target upload`

### Serial Protocol

The firmware communicates via JSON commands over USB CDC serial at 115200 baud.

#### Commands

**Set Pin State**
```json
{"cmd": "set", "pin": "boot0", "state": true}
{"cmd": "set", "pin": "boot1", "state": false}
{"cmd": "set", "pin": "reset", "state": true}
```

**Get Pin States**
```json
{"cmd": "get", "pin": "all"}
{"cmd": "get", "pin": "boot0"}
```

**Set Mode**
```json
{"cmd": "mode", "mode": "download"}
{"cmd": "mode", "mode": "normal"}
```

**Reset Pulse**
```json
{"cmd": "reset"}
```

**Health Check**
```json
{"cmd": "ping"}
```

#### Responses

```json
{"status": "ok", "pin": "boot0", "state": true}
{"status": "ok", "boot0": true, "boot1": false, "reset": true}
{"status": "ok", "mode": "download"}
{"status": "ok", "action": "reset_pulse"}
{"status": "error", "message": "Invalid command"}
```

---

## Windows GUI Application

### Prerequisites
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Windows 10/11

### Building

```bash
cd GUI/GpioPassthrough
dotnet build
```

### Running

```bash
dotnet run
```

Or build a release:

```bash
dotnet publish -c Release -r win-x64 --self-contained
```

### Features

- **Dark Theme**: Black and grey color scheme with neon accents
- **Mode Controls**: One-click buttons for Download Mode and Normal Mode
- **Reset Pulse**: Send a 100ms reset pulse to the target
- **Individual GPIO Control**: Toggle BOOT0, BOOT1, and RESET manually
- **Network API**: HTTP REST server for remote access from other applications
- **Communication Log**: View all serial communication
- **Auto Port Detection**: Scan and select available COM ports

### User Interface

```
┌─────────────────────────────────────────┐
│  GPIO PASSTHROUGH                       │
│  ESP32-S3 GPIO Controller               │
├─────────────────────────────────────────┤
│  ● Connected    [COM3 ▼] [⟳] [Connect] │
├─────────────────────────────────────────┤
│  MODE CONTROLS                          │
│  [⬇ DOWNLOAD MODE]  [⟲ RESET DEVICE]   │
│  [⬆ NORMAL MODE]                        │
├─────────────────────────────────────────┤
│  INDIVIDUAL GPIO CONTROL                │
│     BOOT0      BOOT1      RESET         │
│     [LOW]      [LOW]      [HIGH]        │
├─────────────────────────────────────────┤
│  Current Mode: NORMAL                   │
│  Last Action: Device Ready              │
├─────────────────────────────────────────┤
│  NETWORK API  ● Running                 │
│  Port: [5000]  http://192.168.1.5:5000/ │
│                             [Stop API]  │
├─────────────────────────────────────────┤
│  COMMUNICATION LOG            [Clear]   │
│  [12:34:56.789] Connected...            │
└─────────────────────────────────────────┘
```

---

## Network API (REST)

The application includes a built-in HTTP API server for remote control from other applications on the network.

### Starting the API Server

1. Connect to the ESP32-S3 device first
2. In the **NETWORK API** section, set the port (default: 5000)
3. Click **Start API**
4. The server URL will be displayed (e.g., `http://192.168.1.100:5000/`)

> **Note**: On first run, Windows may prompt for firewall permissions. Allow access for network connectivity.

### API Endpoints

| Method | Endpoint | Description |
|--------|----------|-------------|
| GET | `/` or `/status` | API status and available endpoints |
| GET | `/pins` | Get current state of all pins |
| POST | `/mode/download` | Set download mode (BOOT0=HIGH, BOOT1=LOW) |
| POST | `/mode/normal` | Set normal mode (BOOT0=LOW, BOOT1=LOW) |
| POST | `/reset` | Pulse reset line low for 100ms |
| POST | `/pin/boot0/{state}` | Set BOOT0 (state: `high`/`low` or `1`/`0`) |
| POST | `/pin/boot1/{state}` | Set BOOT1 (state: `high`/`low` or `1`/`0`) |
| POST | `/pin/reset/{state}` | Set RESET (state: `high`/`low` or `1`/`0`) |

### Example Usage

**Check API Status:**
```bash
curl http://192.168.1.100:5000/status
```

**Get All Pin States:**
```bash
curl http://192.168.1.100:5000/pins
```
Response:
```json
{"status": "ok", "boot0": false, "boot1": false, "reset": true}
```

**Set Download Mode:**
```bash
curl -X POST http://192.168.1.100:5000/mode/download
```

**Set Normal Mode:**
```bash
curl -X POST http://192.168.1.100:5000/mode/normal
```

**Pulse Reset:**
```bash
curl -X POST http://192.168.1.100:5000/reset
```

**Set Individual Pin:**
```bash
curl -X POST http://192.168.1.100:5000/pin/boot0/high
curl -X POST http://192.168.1.100:5000/pin/boot1/low
curl -X POST http://192.168.1.100:5000/pin/reset/0
```

### Python Example

```python
import requests

BASE_URL = "http://192.168.1.100:5000"

# Check connection
response = requests.get(f"{BASE_URL}/status")
print(response.json())

# Enter download mode and reset
requests.post(f"{BASE_URL}/mode/download")
requests.post(f"{BASE_URL}/reset")

# Get pin states
pins = requests.get(f"{BASE_URL}/pins").json()
print(f"BOOT0: {pins['boot0']}, BOOT1: {pins['boot1']}, RESET: {pins['reset']}")

# Return to normal mode
requests.post(f"{BASE_URL}/mode/normal")
requests.post(f"{BASE_URL}/reset")
```

### PowerShell Example

```powershell
$BaseUrl = "http://192.168.1.100:5000"

# Get status
Invoke-RestMethod -Uri "$BaseUrl/status"

# Set download mode
Invoke-RestMethod -Uri "$BaseUrl/mode/download" -Method Post

# Pulse reset
Invoke-RestMethod -Uri "$BaseUrl/reset" -Method Post

# Get pins
$pins = Invoke-RestMethod -Uri "$BaseUrl/pins"
Write-Host "BOOT0: $($pins.boot0), BOOT1: $($pins.boot1), RESET: $($pins.reset)"
```

---

## Usage Guide

### Putting Target into Download Mode

1. Connect ESP32-S3 to PC via USB
2. Launch the GPIO Passthrough application
3. Select the COM port and click **Connect**
4. Click **⬇ DOWNLOAD MODE** to set BOOT0=HIGH, BOOT1=LOW
5. Click **⟲ RESET DEVICE** to reset the target
6. Target should now be in download mode

### Returning to Normal Mode

1. Click **⬆ NORMAL MODE** to set BOOT0=LOW, BOOT1=LOW
2. Click **⟲ RESET DEVICE** to reset the target
3. Target will boot normally

---

## Customization

### Changing GPIO Pins

Edit `ESP32_Firmware/src/main.cpp`:
```cpp
#define PIN_BOOT0   4   // Change to your desired GPIO
#define PIN_BOOT1   5   // Change to your desired GPIO
#define PIN_RESET   6   // Change to your desired GPIO
```

### Changing Reset Pulse Duration

Edit the `pulseReset()` function in `main.cpp`:
```cpp
delay(100);  // Change from 100ms to desired duration
```

### Modifying Theme Colors

Edit `GUI/GpioPassthrough/Themes/DarkTheme.xaml` to customize:
- Background colors
- Neon accent colors
- Button styles
- Glow effects

---

## Troubleshooting

| Issue | Solution |
|-------|----------|
| COM port not showing | Check USB connection, install ESP32-S3 USB drivers |
| Connection fails | Ensure no other application is using the COM port |
| Commands not responding | Check firmware is uploaded, verify baud rate (115200) |
| Target not resetting | Verify RESET wiring and external pull-up resistor |
| API server won't start | Run as Administrator, or grant URL reservation (see below) |
| API not accessible from network | Allow through Windows Firewall, verify IP address |

### API Server URL Reservation (Non-Admin)

To run the API server without Administrator privileges:

```powershell
# Run as Administrator once:
netsh http add urlacl url=http://+:5000/ user=Everyone
```

---

## License

MIT License - Feel free to use and modify for your projects.
