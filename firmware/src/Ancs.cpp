#include "Ancs.h"
#include "Alerts.h"
#include <NimBLEDevice.h>

namespace {
struct Piece { bool isData; uint16_t length; uint8_t bytes[244]; };

QueueHandle_t alerts, pieces;
TaskHandle_t task;
volatile bool running = false;
volatile uint32_t session = 0; // changes on every start and stop, so an old loop ends even after a quick reconnect

// Runs in the Bluetooth task, so it only copies
void receive(bool isData, const uint8_t* p, size_t length) {
    static Piece piece; // one Bluetooth task, so this is safe
    if (length > sizeof piece.bytes) return;
    piece.isData = isData;
    piece.length = length;
    memcpy(piece.bytes, p, length);
    xQueueSend(pieces, &piece, 0);
}

void listen(uint16_t connection, uint32_t mine) {
    auto client = NimBLEDevice::getServer()->getClient(connection);
    if (!client || !client->secureConnection()) { // the iPhone shows its Pair question here
        Serial.println("iPhone pairing failed");
        return;
    }
    auto service = client->getService(ancs::SERVICE);
    if (!service) { Serial.println("iPhone notifications not allowed"); return; }
    auto source = service->getCharacteristic(ancs::NOTIFICATION_SOURCE);
    auto control = service->getCharacteristic(ancs::CONTROL_POINT);
    auto data = service->getCharacteristic(ancs::DATA_SOURCE);
    if (!source || !control || !data) return;
    if (!data->subscribe(true, [](NimBLERemoteCharacteristic*, uint8_t* p, size_t n, bool) { receive(true, p, n); }) ||
        !source->subscribe(true, [](NimBLERemoteCharacteristic*, uint8_t* p, size_t n, bool) { receive(false, p, n); })) {
        Serial.println("iPhone notifications not allowed");
        return;
    }
    Serial.println("Reading iPhone notifications");

    struct Wanted { AlertKind kind; uint32_t id; };
    Wanted waiting[8];
    int count = 0;
    bool asked = false;
    uint32_t askedAt = 0;
    static Piece piece;
    ancs::Reply reply;
    auto next = [&] {
        for (int i = 1; i < count; i++) waiting[i - 1] = waiting[i];
        count--;
        asked = false;
        reply.clear();
    };

    while (session == mine) {
        if (xQueueReceive(pieces, &piece, pdMS_TO_TICKS(100)) == pdTRUE) {
            if (piece.isData) {
                Alert a;
                if (asked && reply.add(piece.bytes, piece.length, waiting[0].id, a)) {
                    a.kind = waiting[0].kind;
                    a.id = waiting[0].id;
                    xQueueSend(alerts, &a, 0);
                    next();
                }
            } else {
                uint32_t id;
                const auto kind = ancs::readEvent(piece.bytes, piece.length, id);
                if (kind == AlertKind::End) {
                    Alert a;
                    a.kind = kind;
                    a.id = id;
                    xQueueSend(alerts, &a, 0);
                } else if (kind != AlertKind::None && count < 8) {
                    waiting[count++] = {kind, id};
                }
            }
        }
        if (asked && millis() - askedAt > 3000) next(); // it was cleared on the phone before we asked
        if (count > 0 && !asked) {
            uint8_t request[ancs::REQUEST_SIZE];
            ancs::makeRequest(waiting[0].id, request);
            asked = true;
            askedAt = millis();
            if (!control->writeValue(request, sizeof request, true)) next();
        }
    }
}

void run(void*) {
    while (true) {
        uint32_t connection;
        xTaskNotifyWait(0, UINT32_MAX, &connection, portMAX_DELAY);
        xQueueReset(pieces);
        if (running) listen(connection, session);
    }
}
} // namespace

void ancsBegin(QueueHandle_t queue) {
    alerts = queue;
    pieces = xQueueCreate(6, sizeof(Piece));
    xTaskCreate(run, "iphone", 6144, nullptr, 1, &task);
}

void ancsStart(uint16_t connection) {
    if (running) return;
    running = true;
    session = session + 1;
    xTaskNotify(task, connection, eSetValueWithOverwrite);
}

void ancsStop() {
    running = false;
    session = session + 1;
}
