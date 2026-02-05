/**
 * GPIO Passthrough Device - ESP32-S3 Firmware
 * 
 * Controls GPIO pins via serial commands for controlling external device:
 * - BOOT0: GPIO pin for boot mode selection (HIGH = download mode)
 * - BOOT1: GPIO pin for boot mode selection (LOW = download mode)  
 * - RESET: GPIO pin for device reset (active LOW, external pull-up to 1.8V)
 * 
 * Serial Protocol (JSON):
 * Commands:
 *   {"cmd": "set", "pin": "boot0", "state": true/false}
 *   {"cmd": "set", "pin": "boot1", "state": true/false}
 *   {"cmd": "set", "pin": "reset", "state": true/false}
 *   {"cmd": "get", "pin": "all"}
 *   {"cmd": "mode", "mode": "download"}  // Sets BOOT0=HIGH, BOOT1=LOW
 *   {"cmd": "mode", "mode": "normal"}    // Sets BOOT0=LOW, BOOT1=LOW
 *   {"cmd": "reset"}                      // Pulses reset LOW for 100ms
 *   {"cmd": "ping"}                       // Health check
 *   {"cmd": "config", "boot0": 4, "boot1": 5, "reset": 6}  // Configure GPIO pins
 *   {"cmd": "getconfig"}                  // Get current GPIO pin configuration
 * 
 * Responses:
 *   {"status": "ok", "pin": "boot0", "state": true}
 *   {"status": "ok", "boot0": true, "boot1": false, "reset": true}
 *   {"status": "error", "message": "..."}
 */

#include <Arduino.h>
#include <ArduinoJson.h>

// GPIO Pin Definitions - Dynamic, can be changed at runtime
uint8_t pinBoot0 = 4;   // Default: GPIO 4 for BOOT0
uint8_t pinBoot1 = 5;   // Default: GPIO 5 for BOOT1
uint8_t pinReset = 6;   // Default: GPIO 6 for RESET

// Pin states
bool boot0State = false;
bool boot1State = false;
bool resetState = true;  // HIGH = not in reset (external pull-up)

// Serial buffer
String inputBuffer = "";
const int BUFFER_SIZE = 256;

// Startup message timing
unsigned long lastStartupMessage = 0;
int startupMessageCount = 0;
const int MAX_STARTUP_MESSAGES = 5;

// Function prototypes
void processCommand(const String& json);
void sendResponse(const char* status, const char* message = nullptr);
void sendPinState(const char* pin, bool state);
void sendAllStates();
void sendPinConfig(bool updated = false);
void setPin(uint8_t pin, bool state, bool& stateVar);
void setResetPin(bool released);
void setDownloadMode();
void setNormalMode();
void pulseReset();
void configurePins(uint8_t boot0, uint8_t boot1, uint8_t reset);
void initializePins();

void setup() {
    // Initialize Serial
    Serial.begin(115200);
    
    // Wait for serial connection
    unsigned long startTime = millis();
    while (!Serial && (millis() - startTime) < 3000) {
        delay(10);
    }
    
    // Extra delay for serial to stabilize
    delay(500);
    
    // Initialize GPIO pins with default values
    initializePins();
    
    // Send startup message and initialize timing for repeat messages
    lastStartupMessage = millis();
    startupMessageCount = 1;
    Serial.println("{\"status\":\"ready\",\"device\":\"GPIO_PASSTHROUGH\",\"version\":\"1.1.0\"}");
    Serial.flush();
}

void initializePins() {
    // Configure GPIO pins
    pinMode(pinBoot0, OUTPUT);
    pinMode(pinBoot1, OUTPUT);
    
    // Set initial states (normal operation)
    digitalWrite(pinBoot0, LOW);
    digitalWrite(pinBoot1, LOW);
    
    // Reset pin: INPUT (floating) = not in reset, external pull-up brings it high
    // This is safe for targets with different voltage levels (e.g., 1.8V)
    pinMode(pinReset, INPUT);
    
    boot0State = false;
    boot1State = false;
    resetState = true;  // true = released (floating), false = held low
}

void loop() {
    // Periodically resend startup message for first few seconds
    // This helps when USB CDC resets cause host to miss initial message
    if (startupMessageCount < MAX_STARTUP_MESSAGES && 
        (millis() - lastStartupMessage) > 500) {
        Serial.println("{\"status\":\"ready\",\"device\":\"GPIO_PASSTHROUGH\",\"version\":\"1.1.0\"}");
        Serial.flush();
        lastStartupMessage = millis();
        startupMessageCount++;
    }
    
    // Read serial data
    while (Serial.available()) {
        char c = Serial.read();
        
        if (c == '\n' || c == '\r') {
            if (inputBuffer.length() > 0) {
                processCommand(inputBuffer);
                inputBuffer = "";
            }
        } else {
            if (inputBuffer.length() < BUFFER_SIZE) {
                inputBuffer += c;
            }
        }
    }
}

void processCommand(const String& json) {
    StaticJsonDocument<256> doc;
    DeserializationError error = deserializeJson(doc, json);
    
    if (error) {
        sendResponse("error", "Invalid JSON");
        return;
    }
    
    const char* cmd = doc["cmd"];
    if (!cmd) {
        sendResponse("error", "Missing command");
        return;
    }
    
    if (strcmp(cmd, "ping") == 0) {
        // Respond with pong and device info for validation
        Serial.println("{\"status\":\"ok\",\"message\":\"pong\",\"device\":\"GPIO_PASSTHROUGH\",\"version\":\"1.1.0\"}");
        Serial.flush();
    }
    else if (strcmp(cmd, "config") == 0) {
        // Configure GPIO pins dynamically
        int newBoot0 = doc["boot0"] | -1;
        int newBoot1 = doc["boot1"] | -1;
        int newReset = doc["reset"] | -1;
        
        if (newBoot0 < 0 || newBoot1 < 0 || newReset < 0) {
            sendResponse("error", "Missing pin numbers");
            return;
        }
        
        if (newBoot0 > 48 || newBoot1 > 48 || newReset > 48) {
            sendResponse("error", "Invalid GPIO number (0-48)");
            return;
        }
        
        configurePins((uint8_t)newBoot0, (uint8_t)newBoot1, (uint8_t)newReset);
        sendPinConfig(true);
    }
    else if (strcmp(cmd, "getconfig") == 0) {
        sendPinConfig();
    }
    else if (strcmp(cmd, "set") == 0) {
        const char* pin = doc["pin"];
        bool state = doc["state"];
        
        if (!pin) {
            sendResponse("error", "Missing pin");
            return;
        }
        
        if (strcmp(pin, "boot0") == 0) {
            setPin(pinBoot0, state, boot0State);
            sendPinState("boot0", boot0State);
        }
        else if (strcmp(pin, "boot1") == 0) {
            setPin(pinBoot1, state, boot1State);
            sendPinState("boot1", boot1State);
        }
        else if (strcmp(pin, "reset") == 0) {
            setResetPin(state);
            sendPinState("reset", resetState);
        }
        else {
            sendResponse("error", "Unknown pin");
        }
    }
    else if (strcmp(cmd, "get") == 0) {
        const char* pin = doc["pin"];
        
        if (!pin || strcmp(pin, "all") == 0) {
            sendAllStates();
        }
        else if (strcmp(pin, "boot0") == 0) {
            sendPinState("boot0", boot0State);
        }
        else if (strcmp(pin, "boot1") == 0) {
            sendPinState("boot1", boot1State);
        }
        else if (strcmp(pin, "reset") == 0) {
            sendPinState("reset", resetState);
        }
        else {
            sendResponse("error", "Unknown pin");
        }
    }
    else if (strcmp(cmd, "mode") == 0) {
        const char* mode = doc["mode"];
        
        if (!mode) {
            sendResponse("error", "Missing mode");
            return;
        }
        
        if (strcmp(mode, "download") == 0) {
            setDownloadMode();
            Serial.println("{\"status\":\"ok\",\"mode\":\"download\"}");
            Serial.flush();
        }
        else if (strcmp(mode, "normal") == 0) {
            setNormalMode();
            Serial.println("{\"status\":\"ok\",\"mode\":\"normal\"}");
            Serial.flush();
        }
        else {
            sendResponse("error", "Unknown mode");
        }
    }
    else if (strcmp(cmd, "reset") == 0) {
        pulseReset();
        Serial.println("{\"status\":\"ok\",\"action\":\"reset_pulse\"}");
        Serial.flush();
    }
    else {
        sendResponse("error", "Unknown command");
    }
}

void sendResponse(const char* status, const char* message) {
    StaticJsonDocument<128> doc;
    doc["status"] = status;
    if (message) {
        doc["message"] = message;
    }
    serializeJson(doc, Serial);
    Serial.println();
    Serial.flush();
}

void sendPinState(const char* pin, bool state) {
    StaticJsonDocument<128> doc;
    doc["status"] = "ok";
    doc["pin"] = pin;
    doc["state"] = state;
    serializeJson(doc, Serial);
    Serial.println();
    Serial.flush();
}

void sendAllStates() {
    StaticJsonDocument<128> doc;
    doc["status"] = "ok";
    doc["boot0"] = boot0State;
    doc["boot1"] = boot1State;
    doc["reset"] = resetState;
    serializeJson(doc, Serial);
    Serial.println();
    Serial.flush();
}

void sendPinConfig(bool updated) {
    StaticJsonDocument<128> doc;
    doc["status"] = "ok";
    doc["config"] = updated ? "updated" : "current";
    doc["pinBoot0"] = pinBoot0;
    doc["pinBoot1"] = pinBoot1;
    doc["pinReset"] = pinReset;
    serializeJson(doc, Serial);
    Serial.println();
    Serial.flush();
}

void setPin(uint8_t pin, bool state, bool& stateVar) {
    digitalWrite(pin, state ? HIGH : LOW);
    stateVar = state;
}

void setResetPin(bool released) {
    // Reset pin toggles between LOW (output, active reset) and floating (input, released)
    // This allows external pull-up to bring reset high at target's voltage level
    if (released) {
        // Release reset - set to INPUT (floating/high-Z)
        pinMode(pinReset, INPUT);
        resetState = true;
    } else {
        // Assert reset - set to OUTPUT LOW
        pinMode(pinReset, OUTPUT);
        digitalWrite(pinReset, LOW);
        resetState = false;
    }
}

void setDownloadMode() {
    // Download mode: BOOT0 = HIGH, BOOT1 = LOW
    setPin(pinBoot0, true, boot0State);
    setPin(pinBoot1, false, boot1State);
}

void setNormalMode() {
    // Normal mode: BOOT0 = LOW, BOOT1 = LOW
    setPin(pinBoot0, false, boot0State);
    setPin(pinBoot1, false, boot1State);
}

void pulseReset() {
    // Pull reset LOW, wait, then release (floating)
    pinMode(pinReset, OUTPUT);
    digitalWrite(pinReset, LOW);
    resetState = false;
    delay(100);  // 100ms reset pulse
    pinMode(pinReset, INPUT);  // Release to floating (external pull-up)
    resetState = true;
}

void configurePins(uint8_t boot0, uint8_t boot1, uint8_t reset) {
    // Store current states
    bool savedBoot0 = boot0State;
    bool savedBoot1 = boot1State;
    bool savedReset = resetState;
    
    // Set old pins to safe state (input, high-impedance)
    pinMode(pinBoot0, INPUT);
    pinMode(pinBoot1, INPUT);
    pinMode(pinReset, INPUT);  // Reset already uses floating for released state
    
    // Update pin assignments
    pinBoot0 = boot0;
    pinBoot1 = boot1;
    pinReset = reset;
    
    // Configure new pins as outputs (except reset which uses special handling)
    pinMode(pinBoot0, OUTPUT);
    pinMode(pinBoot1, OUTPUT);
    
    // Restore states to new pins
    digitalWrite(pinBoot0, savedBoot0 ? HIGH : LOW);
    digitalWrite(pinBoot1, savedBoot1 ? HIGH : LOW);
    setResetPin(savedReset);  // Use proper floating/low handling for reset
}
