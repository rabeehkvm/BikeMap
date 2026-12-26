// BikeMap handlebar display: ESP32-C3 + GC9A01 round screen.
// The phone app does all navigation and writes one short JSON line per update.
#include <Arduino.h>
#include <NimBLEDevice.h>
#include "Ancs.h"
#include "Board.h"
#include "Screen.h"

// Must match Config.cs in the phone app
static const char* SERVICE_UUID = "7a1c0001-5b0e-4c57-9d2a-3f6b8e2d1a10";
static const char* WRITE_UUID = "7a1c0002-5b0e-4c57-9d2a-3f6b8e2d1a10";
constexpr uint32_t STALE_MS = 10000, FORGET_MS = 60000, CALL_MS = 45000, ALERT_MS = 6000;
constexpr int CLOSE_TURN_METRES = 200; // nearer than this, a call must not cover the turn

struct Packet { uint16_t length; char data[256]; };

static Display display;
static LGFX_Sprite canvas(&display);
static QueueHandle_t inbox, alertBox; // Bluetooth runs in another task: it only puts packets here
static volatile uint16_t connectionId = 0;
static volatile bool phoneConnected = false;

struct Connection : NimBLEServerCallbacks {
    void onConnect(NimBLEServer*, NimBLEConnInfo& info) override { connectionId = info.getConnHandle(); phoneConnected = true; }
    void onDisconnect(NimBLEServer*, NimBLEConnInfo&, int) override { phoneConnected = false; ancsStop(); }
} connection;

struct Writes : NimBLECharacteristicCallbacks {
    void onWrite(NimBLECharacteristic* c, NimBLEConnInfo&) override {
        const NimBLEAttValue value = c->getValue();
        static Packet p; // one Bluetooth task, so this is safe
        if (value.length() == 0 || value.length() > sizeof p.data) return;
        p.length = value.length();
        memcpy(p.data, value.data(), p.length);
        xQueueSend(inbox, &p, 0); // if full, the next update comes a second later
    }
} writes;

static void startBluetooth() {
    NimBLEDevice::init("BikeMap");
    NimBLEDevice::setMTU(247);
    NimBLEDevice::setSecurityAuth(true, false, true); // remember the iPhone after pairing
    NimBLEDevice::setSecurityIOCap(BLE_HS_IO_NO_INPUT_OUTPUT);
    auto server = NimBLEDevice::createServer();
    server->setCallbacks(&connection, false); // static object, must not be deleted
    server->advertiseOnDisconnect(true);
    auto service = server->createService(SERVICE_UUID);
    service->createCharacteristic(WRITE_UUID, NIMBLE_PROPERTY::WRITE | NIMBLE_PROPERTY::WRITE_NR)->setCallbacks(&writes);
    service->start();
    auto advertising = NimBLEDevice::getAdvertising();
    advertising->addServiceUUID(SERVICE_UUID); // the app searches for this
    advertising->enableScanResponse(true);
    advertising->setName("BikeMap");
    advertising->start();
}

// Press BOOT after power-on to test the screen without a phone
static bool demoStep(NavMessage& m) {
    static const char* const DEMO[] = {
        R"({"t":"straight","m":1200,"r":"Tirur - Malappuram - Manjeri Road","d":6600,"e":9})",
        R"({"t":"left","m":240,"r":"Malappuram Bypass Road NH966","d":4800,"e":7})",
        R"({"t":"roundabout","m":90,"r":"Calicut-Malappuram-Palakkad Highway NH966","d":3900,"e":5,"x":2})",
        R"({"t":"slight-right","m":60,"r":"","d":1800,"e":3})",
        R"({"t":"uturn","m":30,"r":"NH966","d":1500,"e":3})",
        R"({"t":"off-route","m":110,"r":"to the mapped route","d":1400,"e":3})",
        R"({"t":"arrive","m":0,"r":"Destination","d":0,"e":0})",
    };
    static size_t next = 0;
    if (next == sizeof DEMO / sizeof *DEMO) { next = 0; return false; }
    parseNav(DEMO[next], strlen(DEMO[next]), m);
    next++;
    return true;
}

void setup() {
    Serial.begin(115200);
    pinMode(PIN_BUTTON, INPUT_PULLUP);
    inbox = xQueueCreate(6, sizeof(Packet));
    alertBox = xQueueCreate(4, sizeof(Alert));
    display.init();
    canvas.setColorDepth(8); // 58 KB instead of 115 KB, leaves room for Bluetooth
    if (!canvas.createSprite(240, 240)) {
        display.drawString("Out of memory", 70, 110);
        Serial.println("Out of memory");
        while (true) delay(1000);
    }
    ancsBegin(alertBox);
    startBluetooth();
    Serial.printf("Ready. Free memory: %u\n", static_cast<unsigned>(ESP.getFreeHeap()));
}

void loop() {
    static NavMessage nav;
    static Packet packet;
    static bool hasNav = false, demo = false, changed = true, wasStale = false, wasConnected = false, wasPressed = false;
    static uint32_t updated = 0, demoAt = 0;

    static Alert shown;
    static uint32_t shownAt = 0;
    Alert incoming;
    bool isHello;
    auto take = [&](const Alert& a) {
        if (a.kind == AlertKind::End) {
            if (shown.kind != AlertKind::Call || shown.id != a.id) return;
            shown = {};
        } else {
            if (shown.kind == AlertKind::Call && a.kind != AlertKind::Call && a.kind != AlertKind::MissedCall) return; // a call comes first
            shown = a;
            shownAt = millis();
        }
        changed = true;
    };

    for (int wait = 20; xQueueReceive(inbox, &packet, pdMS_TO_TICKS(wait)) == pdTRUE; wait = 0) {
        if (parseAlert(packet.data, packet.length, incoming, isHello)) {
            if (isHello) ancsStart(connectionId);
            else take(incoming);
        } else if (parseNav(packet.data, packet.length, nav)) {
            hasNav = changed = true;
            demo = false;
            updated = millis();
        } else {
            Serial.println("Bad packet ignored");
        }
    }

    while (xQueueReceive(alertBox, &incoming, 0) == pdTRUE) take(incoming);
    if (shown.kind != AlertKind::None && millis() - shownAt > (shown.kind == AlertKind::Call ? CALL_MS : ALERT_MS)) { shown = {}; changed = true; }

    const bool pressed = digitalRead(PIN_BUTTON) == LOW;
    if (pressed && !wasPressed) { demo = true; demoAt = 0; }
    wasPressed = pressed;
    if (demo && (demoAt == 0 || millis() - demoAt > 2500)) {
        demoAt = millis();
        demo = hasNav = demoStep(nav);
        if (nav.turn == "straight" || nav.turn == "roundabout") { // also show a sample message and a call near a turn
            Alert sample;
            sample.kind = nav.turn == "straight" ? AlertKind::Message : AlertKind::Call;
            setText(sample, "Rashid", nav.turn == "straight" ? "WhatsApp" : "");
            if (demo) take(sample);
        } else shown = {};
        updated = millis();
        changed = true;
    }

    const bool connected = phoneConnected;
    if (connected != wasConnected) {
        wasConnected = connected;
        changed = true;
        if (!connected) shown = {}; // we can no longer hear that a call has ended
    }

    // The app goes quiet when the trip is stopped. Never leave an old turn on the screen.
    const uint32_t age = millis() - updated;
    const bool stale = hasNav && (age > STALE_MS || (!connected && !demo));
    if (stale != wasStale) { wasStale = stale; changed = true; }
    if (hasNav && age > FORGET_MS) { hasNav = false; changed = true; }

    if (!changed) return;
    changed = false;
    const bool alert = shown.kind != AlertKind::None;
    const bool closeTurn = hasNav && !stale && nav.metres < CLOSE_TURN_METRES && nav.turn != "arrive";
    if (alert && !closeTurn) drawAlert(canvas, shown, hasNav && !stale ? &nav : nullptr);
    else if (hasNav) drawNav(canvas, nav, stale, alert ? &shown : nullptr);
    else if (connected) drawStatus(canvas, "Connected", "Press Start in the app", "");
    else drawStatus(canvas, "BikeMap", "Open the app and tap", "Connect bike");
    canvas.pushSprite(0, 0);
}
