# GPIO Passthrough API Documentation

REST API for controlling GPIO pins on a target device via the ESP32-S3 GPIO Passthrough application.

## Base URL

```
http://<host>:<port>/
```

Default port: `5000`

Example: `http://192.168.1.100:5000/`

---

## Authentication

No authentication required. The API is open to all clients on the network.

> **Security Note**: Only run on trusted networks. Consider firewall rules to restrict access.

---

## Response Format

All responses are JSON with the following structure:

**Success:**
```json
{
  "status": "ok",
  ...
}
```

**Error:**
```json
{
  "error": "Error message description"
}
```

---

## Endpoints

### GET `/` or `/status`

Get API status, connection state, and list of available endpoints.

**Request:**
```bash
curl http://192.168.1.100:5000/status
```

**Response:**
```json
{
  "status": "ok",
  "connected": true,
  "endpoints": [
    "GET  /status - API and connection status",
    "GET  /pins - Get all pin states",
    "POST /mode/download - Set download mode (BOOT0=HIGH, BOOT1=LOW)",
    "POST /mode/normal - Set normal mode (BOOT0=LOW, BOOT1=LOW)",
    "POST /reset - Pulse reset line",
    "POST /pin/boot0/{state} - Set BOOT0 (state: high/low or 1/0)",
    "POST /pin/boot1/{state} - Set BOOT1 (state: high/low or 1/0)",
    "POST /pin/reset/{state} - Set RESET (state: high/low or 1/0)"
  ]
}
```

**Status Codes:**
- `200` - Success

---

### GET `/pins`

Get the current state of all GPIO pins.

**Request:**
```bash
curl http://192.168.1.100:5000/pins
```

**Response:**
```json
{
  "status": "ok",
  "boot0": false,
  "boot1": false,
  "reset": true
}
```

**Pin Values:**
- `true` = HIGH (3.3V)
- `false` = LOW (0V)

**Status Codes:**
- `200` - Success
- `503` - Device not connected
- `504` - Device timeout

---

### POST `/mode/download`

Set the target device into download/programming mode.

Sets: `BOOT0 = HIGH`, `BOOT1 = LOW`

**Request:**
```bash
curl -X POST http://192.168.1.100:5000/mode/download
```

**Response:**
```json
{
  "status": "ok",
  "mode": "download"
}
```

**Status Codes:**
- `200` - Success
- `503` - Device not connected
- `504` - Device timeout

---

### POST `/mode/normal`

Set the target device into normal boot mode.

Sets: `BOOT0 = LOW`, `BOOT1 = LOW`

**Request:**
```bash
curl -X POST http://192.168.1.100:5000/mode/normal
```

**Response:**
```json
{
  "status": "ok",
  "mode": "normal"
}
```

**Status Codes:**
- `200` - Success
- `503` - Device not connected
- `504` - Device timeout

---

### POST `/reset`

Pulse the reset line LOW for 100ms, then release.

**Request:**
```bash
curl -X POST http://192.168.1.100:5000/reset
```

**Response:**
```json
{
  "status": "ok",
  "action": "reset_pulse"
}
```

**Status Codes:**
- `200` - Success
- `503` - Device not connected
- `504` - Device timeout

---

### POST `/pin/{pin}/{state}`

Set an individual pin to a specific state.

**Path Parameters:**

| Parameter | Values | Description |
|-----------|--------|-------------|
| `pin` | `boot0`, `boot1`, `reset` | Pin to control |
| `state` | `high`, `low`, `1`, `0`, `true`, `false` | Desired state |

**Request:**
```bash
# Set BOOT0 HIGH
curl -X POST http://192.168.1.100:5000/pin/boot0/high

# Set BOOT1 LOW
curl -X POST http://192.168.1.100:5000/pin/boot1/0

# Assert RESET (pull LOW)
curl -X POST http://192.168.1.100:5000/pin/reset/low

# Release RESET (let pull-up bring HIGH)
curl -X POST http://192.168.1.100:5000/pin/reset/high
```

**Response:**
```json
{
  "status": "ok",
  "pin": "boot0",
  "state": true
}
```

**Status Codes:**
- `200` - Success
- `400` - Invalid pin or state
- `503` - Device not connected
- `504` - Device timeout

---

## Common Workflows

### Enter Download Mode and Reset

```bash
# Set download mode pins
curl -X POST http://192.168.1.100:5000/mode/download

# Pulse reset to enter download mode
curl -X POST http://192.168.1.100:5000/reset
```

### Return to Normal Mode

```bash
# Set normal mode pins
curl -X POST http://192.168.1.100:5000/mode/normal

# Pulse reset to boot normally
curl -X POST http://192.168.1.100:5000/reset
```

### Manual Boot Sequence

```bash
# Set BOOT0 HIGH
curl -X POST http://192.168.1.100:5000/pin/boot0/high

# Set BOOT1 LOW
curl -X POST http://192.168.1.100:5000/pin/boot1/low

# Assert reset
curl -X POST http://192.168.1.100:5000/pin/reset/low

# Wait briefly
sleep 0.1

# Release reset
curl -X POST http://192.168.1.100:5000/pin/reset/high
```

---

## Code Examples

### Python

```python
import requests
import time

class GpioPassthrough:
    def __init__(self, host: str, port: int = 5000):
        self.base_url = f"http://{host}:{port}"
    
    def status(self) -> dict:
        """Get API and connection status."""
        return requests.get(f"{self.base_url}/status").json()
    
    def get_pins(self) -> dict:
        """Get current state of all pins."""
        return requests.get(f"{self.base_url}/pins").json()
    
    def set_download_mode(self) -> dict:
        """Set target to download mode (BOOT0=HIGH, BOOT1=LOW)."""
        return requests.post(f"{self.base_url}/mode/download").json()
    
    def set_normal_mode(self) -> dict:
        """Set target to normal mode (BOOT0=LOW, BOOT1=LOW)."""
        return requests.post(f"{self.base_url}/mode/normal").json()
    
    def reset(self) -> dict:
        """Pulse reset line (100ms LOW pulse)."""
        return requests.post(f"{self.base_url}/reset").json()
    
    def set_pin(self, pin: str, state: bool) -> dict:
        """Set individual pin state."""
        state_str = "high" if state else "low"
        return requests.post(f"{self.base_url}/pin/{pin}/{state_str}").json()
    
    def enter_download_mode(self):
        """Enter download mode with reset."""
        self.set_download_mode()
        time.sleep(0.05)
        self.reset()
    
    def boot_normal(self):
        """Boot normally with reset."""
        self.set_normal_mode()
        time.sleep(0.05)
        self.reset()


# Usage
gpio = GpioPassthrough("192.168.1.100")

# Check connection
print(gpio.status())

# Enter download mode
gpio.enter_download_mode()

# Do programming...

# Boot normally
gpio.boot_normal()
```

### PowerShell

```powershell
$BaseUrl = "http://192.168.1.100:5000"

function Get-GpioStatus {
    Invoke-RestMethod -Uri "$BaseUrl/status"
}

function Get-GpioPins {
    Invoke-RestMethod -Uri "$BaseUrl/pins"
}

function Set-GpioDownloadMode {
    Invoke-RestMethod -Uri "$BaseUrl/mode/download" -Method Post
}

function Set-GpioNormalMode {
    Invoke-RestMethod -Uri "$BaseUrl/mode/normal" -Method Post
}

function Send-GpioReset {
    Invoke-RestMethod -Uri "$BaseUrl/reset" -Method Post
}

function Set-GpioPin {
    param(
        [ValidateSet("boot0", "boot1", "reset")]
        [string]$Pin,
        [ValidateSet("high", "low")]
        [string]$State
    )
    Invoke-RestMethod -Uri "$BaseUrl/pin/$Pin/$State" -Method Post
}

function Enter-DownloadMode {
    Set-GpioDownloadMode
    Start-Sleep -Milliseconds 50
    Send-GpioReset
}

function Start-NormalBoot {
    Set-GpioNormalMode
    Start-Sleep -Milliseconds 50
    Send-GpioReset
}

# Usage
Get-GpioStatus
Enter-DownloadMode
# ... do programming ...
Start-NormalBoot
```

### C# / .NET

```csharp
using System.Net.Http;
using System.Text.Json;

public class GpioPassthroughClient : IDisposable
{
    private readonly HttpClient _client;
    private readonly string _baseUrl;

    public GpioPassthroughClient(string host, int port = 5000)
    {
        _baseUrl = $"http://{host}:{port}";
        _client = new HttpClient();
    }

    public async Task<JsonDocument> GetStatusAsync()
        => await GetAsync("/status");

    public async Task<JsonDocument> GetPinsAsync()
        => await GetAsync("/pins");

    public async Task<JsonDocument> SetDownloadModeAsync()
        => await PostAsync("/mode/download");

    public async Task<JsonDocument> SetNormalModeAsync()
        => await PostAsync("/mode/normal");

    public async Task<JsonDocument> ResetAsync()
        => await PostAsync("/reset");

    public async Task<JsonDocument> SetPinAsync(string pin, bool state)
        => await PostAsync($"/pin/{pin}/{(state ? "high" : "low")}");

    public async Task EnterDownloadModeAsync()
    {
        await SetDownloadModeAsync();
        await Task.Delay(50);
        await ResetAsync();
    }

    public async Task BootNormalAsync()
    {
        await SetNormalModeAsync();
        await Task.Delay(50);
        await ResetAsync();
    }

    private async Task<JsonDocument> GetAsync(string path)
    {
        var response = await _client.GetStringAsync($"{_baseUrl}{path}");
        return JsonDocument.Parse(response);
    }

    private async Task<JsonDocument> PostAsync(string path)
    {
        var response = await _client.PostAsync($"{_baseUrl}{path}", null);
        var content = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(content);
    }

    public void Dispose() => _client.Dispose();
}

// Usage
using var gpio = new GpioPassthroughClient("192.168.1.100");
await gpio.EnterDownloadModeAsync();
// ... do programming ...
await gpio.BootNormalAsync();
```

### JavaScript / Node.js

```javascript
const http = require('http');

class GpioPassthrough {
    constructor(host, port = 5000) {
        this.baseUrl = `http://${host}:${port}`;
    }

    async request(method, path) {
        return new Promise((resolve, reject) => {
            const url = new URL(path, this.baseUrl);
            const req = http.request(url, { method }, (res) => {
                let data = '';
                res.on('data', chunk => data += chunk);
                res.on('end', () => resolve(JSON.parse(data)));
            });
            req.on('error', reject);
            req.end();
        });
    }

    status() { return this.request('GET', '/status'); }
    getPins() { return this.request('GET', '/pins'); }
    setDownloadMode() { return this.request('POST', '/mode/download'); }
    setNormalMode() { return this.request('POST', '/mode/normal'); }
    reset() { return this.request('POST', '/reset'); }
    setPin(pin, state) { 
        return this.request('POST', `/pin/${pin}/${state ? 'high' : 'low'}`); 
    }

    async enterDownloadMode() {
        await this.setDownloadMode();
        await new Promise(r => setTimeout(r, 50));
        await this.reset();
    }

    async bootNormal() {
        await this.setNormalMode();
        await new Promise(r => setTimeout(r, 50));
        await this.reset();
    }
}

// Usage
const gpio = new GpioPassthrough('192.168.1.100');

(async () => {
    console.log(await gpio.status());
    await gpio.enterDownloadMode();
    // ... do programming ...
    await gpio.bootNormal();
})();
```

### Bash Script

```bash
#!/bin/bash

GPIO_HOST="${GPIO_HOST:-192.168.1.100}"
GPIO_PORT="${GPIO_PORT:-5000}"
BASE_URL="http://${GPIO_HOST}:${GPIO_PORT}"

gpio_status() {
    curl -s "${BASE_URL}/status"
}

gpio_pins() {
    curl -s "${BASE_URL}/pins"
}

gpio_download_mode() {
    curl -s -X POST "${BASE_URL}/mode/download"
}

gpio_normal_mode() {
    curl -s -X POST "${BASE_URL}/mode/normal"
}

gpio_reset() {
    curl -s -X POST "${BASE_URL}/reset"
}

gpio_set_pin() {
    local pin=$1
    local state=$2
    curl -s -X POST "${BASE_URL}/pin/${pin}/${state}"
}

enter_download_mode() {
    gpio_download_mode
    sleep 0.05
    gpio_reset
}

boot_normal() {
    gpio_normal_mode
    sleep 0.05
    gpio_reset
}

# Usage example
case "$1" in
    status) gpio_status ;;
    pins) gpio_pins ;;
    download) enter_download_mode ;;
    normal) boot_normal ;;
    reset) gpio_reset ;;
    *) echo "Usage: $0 {status|pins|download|normal|reset}" ;;
esac
```

---

## Error Codes

| HTTP Code | Description |
|-----------|-------------|
| `200` | Success |
| `400` | Bad request - invalid pin name or state value |
| `404` | Endpoint not found |
| `503` | Service unavailable - ESP32-S3 device not connected |
| `504` | Gateway timeout - device did not respond in time |

---

## CORS

The API includes CORS headers for cross-origin requests:

```
Access-Control-Allow-Origin: *
Access-Control-Allow-Methods: GET, POST, OPTIONS
Access-Control-Allow-Headers: Content-Type
```

---

## Troubleshooting

### "Device not connected" (503)

1. Ensure the GPIO Passthrough GUI is running
2. Check that the ESP32-S3 is connected via USB
3. Verify the COM port connection in the GUI

### "Device timeout" (504)

1. Check USB cable connection
2. Verify ESP32-S3 firmware is uploaded and running
3. Try disconnecting and reconnecting in the GUI

### API server won't start

1. Run the application as Administrator, or
2. Grant URL reservation:
   ```powershell
   # Run as Administrator:
   netsh http add urlacl url=http://+:5000/ user=Everyone
   ```

### Can't connect from network

1. Allow the application through Windows Firewall
2. Verify the correct IP address is displayed in the GUI
3. Ensure client and server are on the same network
