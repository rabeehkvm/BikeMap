#pragma once
#include <ArduinoJson.h>
#include <string>

// One update from the phone app:
// {"t":"left","m":350,"r":"Malappuram Bypass Road NH966","d":5200,"e":9,"x":2,"b":126}
struct NavMessage {
    std::string turn, road;
    int metres = 0, remaining = 0, minutes = 0, exit = 0;
};

// The font has English letters only. Malayalam needs letter shaping that this chip
// cannot do cheaply, so words with other letters are dropped ("NH966" stays).
inline std::string englishWords(const char* text) {
    std::string out, word;
    bool good = true;
    auto finish = [&] {
        if (good && !word.empty()) out += (out.empty() ? "" : " ") + word;
        word.clear();
        good = true;
    };
    for (auto p = reinterpret_cast<const unsigned char*>(text); *p; p++) {
        if (*p == ' ') finish();
        else if (*p > 0x7E) good = false;
        else if (*p > 0x20) word += static_cast<char>(*p);
    }
    finish();
    return out;
}

inline bool parseNav(const char* data, size_t length, NavMessage& out) {
    JsonDocument doc;
    if (deserializeJson(doc, data, length) || !doc["t"].is<const char*>()) return false;
    out.turn = doc["t"].as<const char*>();
    out.road = englishWords(doc["r"] | "");
    out.metres = doc["m"] | 0;
    out.remaining = doc["d"] | 0;
    out.minutes = doc["e"] | 0;
    out.exit = doc["x"] | 0;
    return true;
}
