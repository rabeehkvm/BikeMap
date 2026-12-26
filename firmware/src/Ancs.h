#pragma once
#include <Arduino.h>

// Reads calls and messages directly from an iPhone. Alerts are put into the given queue.
void ancsBegin(QueueHandle_t alerts);
void ancsStart(uint16_t connection); // call when the iPhone app has said hello
void ancsStop();                     // call when the phone disconnects
