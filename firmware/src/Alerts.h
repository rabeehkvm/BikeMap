#pragma once
#include "NavMessage.h"
#include <cstdint>
#include <cstdio>
#include <cstring>

// Calls, messages and reminders. Only who and which app: the text of a message is never fetched,
// so it cannot distract the rider or be read by others.
enum class AlertKind : uint8_t { None, Call, MissedCall, Message, Reminder, End };

struct Alert { // plain data, so it can travel through a FreeRTOS queue
    AlertKind kind = AlertKind::None;
    uint32_t id = 0; // iPhone notification number, 0 from Android
    char name[48] = "";
    char app[20] = "";
};

inline void setText(Alert& a, const std::string& name, const std::string& app) {
    snprintf(a.name, sizeof a.name, "%s", englishWords(name.c_str()).c_str());
    snprintf(a.app, sizeof a.app, "%s", englishWords(app.c_str()).c_str());
}

// ---- Android: the phone app sends {"k":"msg","n":"Rashid","a":"WhatsApp"} ----
// "isHello" is set for {"k":"ios"}, which asks the display to read the iPhone's own notifications.
inline bool parseAlert(const char* data, size_t length, Alert& out, bool& isHello) {
    JsonDocument doc;
    isHello = false;
    if (deserializeJson(doc, data, length) || !doc["k"].is<const char*>()) return false;
    const std::string kind = doc["k"].as<const char*>();
    out = {};
    if (kind == "ios") { isHello = true; return true; }
    if (kind == "call") out.kind = AlertKind::Call;
    else if (kind == "missed") out.kind = AlertKind::MissedCall;
    else if (kind == "msg") out.kind = AlertKind::Message;
    else if (kind == "remind") out.kind = AlertKind::Reminder;
    else if (kind == "end") out.kind = AlertKind::End;
    else return false;
    setText(out, doc["n"] | "", doc["a"] | "");
    return true;
}

// ---- iPhone: Apple Notification Center Service (ANCS) ----
namespace ancs {
constexpr const char* SERVICE = "7905F431-B5CE-4E99-A40F-4B1E122D00D0";
constexpr const char* NOTIFICATION_SOURCE = "9FBF120D-6301-42D9-8C58-25E699A21DBD";
constexpr const char* CONTROL_POINT = "69D1D8F3-45E1-49A8-9821-9BBDFDAAD9D9";
constexpr const char* DATA_SOURCE = "22EAC6E9-24D6-4BB5-BE44-B36ACE7C7BFB";

inline uint32_t readId(const uint8_t* p) { return p[0] | p[1] << 8 | p[2] << 16 | static_cast<uint32_t>(p[3]) << 24; }

// Notification Source packet: event, flags, category, count, id (4 bytes, low byte first)
// Returns End for a removed notification and None for anything we do not show.
inline AlertKind readEvent(const uint8_t* p, size_t length, uint32_t& id) {
    if (length < 8) return AlertKind::None;
    id = readId(p + 4);
    if (p[0] == 2) return AlertKind::End;
    if (p[0] != 0 || (p[1] & 4)) return AlertKind::None; // only new ones, not those from before connecting
    switch (p[2]) {
        case 1: return AlertKind::Call;
        case 2: case 3: return AlertKind::MissedCall; // missed call, voicemail
        case 4: case 6: return AlertKind::Message;    // social, email
        case 5: return AlertKind::Reminder;
        default: return AlertKind::None;
    }
}

// Asks for the app id (attribute 0) and the title (attribute 1, up to 47 bytes)
constexpr size_t REQUEST_SIZE = 9;
inline void makeRequest(uint32_t id, uint8_t (&out)[REQUEST_SIZE]) {
    const uint8_t r[REQUEST_SIZE] = {0, uint8_t(id), uint8_t(id >> 8), uint8_t(id >> 16), uint8_t(id >> 24), 0, 1, 47, 0};
    memcpy(out, r, REQUEST_SIZE);
}

inline std::string appName(const std::string& id) {
    static const char* const KNOWN[][2] = {
        {"net.whatsapp.WhatsApp", "WhatsApp"}, {"net.whatsapp.WhatsAppSMB", "WhatsApp"}, {"com.apple.MobileSMS", "Messages"},
        {"com.apple.mobilephone", "Phone"}, {"com.apple.mobilemail", "Mail"}, {"com.google.Gmail", "Gmail"},
        {"com.apple.mobilecal", "Calendar"}, {"com.apple.reminders", "Reminders"}, {"ph.telegra.Telegraph", "Telegram"},
        {"com.burbn.instagram", "Instagram"}, {"com.facebook.Messenger", "Messenger"},
    };
    for (auto& k : KNOWN) if (id == k[0]) return k[1];
    const auto dot = id.rfind('.');
    return dot == std::string::npos ? id : id.substr(dot + 1);
}

// The answer can arrive in several pieces
class Reply {
    uint8_t buffer[256];
    size_t used = 0;

public:
    void clear() { used = 0; }

    // True when the whole answer for this id has arrived
    bool add(const uint8_t* p, size_t length, uint32_t id, Alert& out) {
        if (used + length > sizeof buffer) { clear(); return false; }
        memcpy(buffer + used, p, length);
        used += length;
        if (used < 5) return false;
        if (buffer[0] != 0 || readId(buffer + 1) != id) { clear(); return false; }
        std::string text[2];
        size_t at = 5;
        for (int i = 0; i < 2; i++) {
            if (at + 3 > used) return false;
            const uint8_t attribute = buffer[at];
            const size_t size = buffer[at + 1] | buffer[at + 2] << 8;
            at += 3;
            if (at + size > used) return false;
            if (attribute < 2) text[attribute].assign(reinterpret_cast<char*>(buffer + at), size);
            at += size;
        }
        clear();
        setText(out, text[1], appName(text[0]));
        return true;
    }
};
} // namespace ancs
